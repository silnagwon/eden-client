using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Game
{
    /// <summary>ServerNetwork에서만 등록한다. 씬의 표시 계층은 State를 먼저 읽고 이후 변경을 구독한다.</summary>
    [DefaultExecutionOrder(-900)]
    [DisallowMultipleComponent, RequireComponent(typeof(GamePacketHandler))]
    public sealed partial class GameFlowController : MonoBehaviour, IGamePacketReceiver
    {
        public static GameFlowController Instance { get; private set; }
        public GameState State { get; private set; } = new();
        public event Action<GameChange, GameState> StateChanged;
        internal event Action<GameState, bool> HandSnapshotChanged;
        /// <summary>아침에 공개된 카드 사용입니다. 상태에 남지 않는 연출용 알림이며 대상이 없으면 null입니다.</summary>
        public event Action<uint, CardId, uint?> CardUsed;
        internal PlayerCardAction Cards => _cards;

        private GamePacketHandler _handler;
        private PlayerStateSync _playerSync;
        private PlayerCardAction _cards;
        private ICardRequestSender _requestSender;
        private ulong _nextRequest;
        private readonly Queue<(GameChange Changes, GameState Snapshot)> _events = new();
        private bool _publishing;
        private bool _investigating;

        private void Awake()
        {
            _handler = GetComponent<GamePacketHandler>();
            if (_handler != GamePacketHandler.Instance) return; // ServerScene 재진입으로 제거될 루트
            Instance = this;
            _playerSync = GetComponent<PlayerStateSync>();
            _requestSender = new CardRequestSender(_handler.Network);
            _handler.Network.SessionReset += ResetSession;
            _handler.Network.Interrupted += LockInput;
        }

        private void OnEnable()
        {
            if (Instance != this) return;
            _handler.Attach(this);
            RefreshCardWindow();
        }

        private void OnDisable()
        {
            if (Instance != this) return;
            if (_handler != null) _handler.Detach(this);
            if (_cards != null) _cards.CloseWindow();
        }

        private void OnDestroy()
        {
            if (Instance != this) return;
            BindCardAction(null);
            _handler.Network.SessionReset -= ResetSession;
            _handler.Network.Interrupted -= LockInput;
            Instance = null;
            StateChanged = null;
            HandSnapshotChanged = null;
            CardUsed = null;
        }

        public bool IsReconnecting => _handler.Network.IsReconnecting;

        private void LockInput(Exception _)
        {
            _investigating = false;
            if (_cards != null) _cards.CloseWindow();
            if (State.PendingMorningUse is { } use) CancelRequest(use.Ticket, interrupted: true);
        }

        public double RemainingSeconds => State.RemainingSeconds(Time.realtimeSinceStartupAsDouble);

        private void LateUpdate()
        {
            if (Instance != this) return;
            double now = Time.realtimeSinceStartupAsDouble;
            CheckMorningUseTimeout(now);
            if ((uint)Math.Ceiling(State.RemainingSeconds(now)) == State.SecondsLeft &&
                GuardSecondsAt(State, now) == State.GuardSecondsLeft) return;
            // 표시 시간이 끝나면 입력만 막는다. 다음 턴과 페이즈는 서버가 통지한다.
            Publish(State.Copy(), GameChange.Timer);
        }

        // 일반 행동과 초과분 버리기의 공통 입력 조건만 확인한다. 카드·직업별 권한은 별도 판정한다.
        private bool CanWriteInGame => isActiveAndEnabled && _handler.Network.IsConnected && State.IsLocalParticipant &&
            !State.IsFainted(State.LocalPlayerId.Value);
        private bool InputAvailable => CanWriteInGame && !State.IsRequestPending && RemainingSeconds > 0;
        public bool CanAct => InputAvailable && !State.IsEndingTurn && State.DiscardRequired == 0 &&
            (State.IsMyTurn && !State.AwaitingMorningAttack ||
             State.Phase == GamePhase.Night && !State.IsCurrentNightResolved);
        private bool HandInputReady => !State.IsHandSnapshotRejected &&
            (_playerSync == null || _playerSync.HasCurrentHand(State));
        public bool CanDiscard => InputAvailable && HandInputReady && State.IsMyTurn && State.DiscardRequired > 0;
        private bool CanBeginRequest(bool discard) =>
            (discard ? CanDiscard : CanAct) && (_cards == null || !_cards.IsBusy);
        public bool CanEndTurn => State.IsMyTurn && CanBeginRequest(false);
        public bool CanSubmitNight => State.Phase == GamePhase.Night &&
            State.NightSubmission == NightSubmission.None && CanBeginRequest(false);

        internal void BindCardAction(PlayerCardAction action)
        {
            if (ReferenceEquals(_cards, action)) return;
            if (_cards != null)
            {
                _cards.Ready -= RefreshCardWindow;
                _cards.GuardDecided -= OnGuardDecided;
                _cards.CloseWindow();
            }
            _cards = action;
            if (_cards == null) return;
            _cards.Ready += RefreshCardWindow;
            _cards.GuardDecided += OnGuardDecided;
            RefreshCardWindow();
        }

        private bool CardInputAllowed(PlayerCardAction.SelectionMode mode) => mode switch
        {
            PlayerCardAction.SelectionMode.Discard => CanDiscard,
            PlayerCardAction.SelectionMode.Morning => HandInputReady && CanAct && State.IsMyTurn,
            PlayerCardAction.SelectionMode.Night or PlayerCardAction.SelectionMode.Investigate =>
                HandInputReady && CanAct && State.Phase == GamePhase.Night && State.NightSubmission == NightSubmission.None,
            PlayerCardAction.SelectionMode.MorningReaction => HandInputReady && CanRespondToGuard && !State.IsRequestPending,
            _ => false,
        };

        internal void RefreshCardWindow()
        {
            if (_cards == null) return;
            var mode = State.GuardResponseDeadline.HasValue ? PlayerCardAction.SelectionMode.MorningReaction :
                State.DiscardRequired > 0 ? PlayerCardAction.SelectionMode.Discard :
                State.Phase == GamePhase.Night ? (_investigating ? PlayerCardAction.SelectionMode.Investigate : PlayerCardAction.SelectionMode.Night) :
                PlayerCardAction.SelectionMode.Morning;
            if (!_cards.IsReady || !CardInputAllowed(mode) || State.Hand.Count == 0)
            {
                _cards.CloseWindow();
                return;
            }
            var ids = State.Hand.Where(card => mode switch
                {
                    PlayerCardAction.SelectionMode.Morning => State.CanUseMorningCard(card.CardId),
                    PlayerCardAction.SelectionMode.MorningReaction => card.CardId == CardId.DefenseCard,
                    _ => true
                })
                .Select(card => card.CardInstanceId).ToArray();
            if (ids.Length == 0)
            {
                _cards.CloseWindow();
                return;
            }
            uint limit = mode == PlayerCardAction.SelectionMode.Investigate ? 1 : State.DiscardRequired;
            if (_cards.IsOpenFor(mode))
                _cards.UpdateUsableCards(ids, limit);
            else
                _cards.OpenWindow(mode, ids, _ => State.PlayerIds, () => CardInputAllowed(mode), limit);
        }

        private static CardUseData[] ToCardUseData(CardSelectionResult[] cards) => cards.Select(card => new CardUseData
        {
            cardInstanceId = card.CardInstanceId,
            targetPlayerId = card.TargetPlayerId ?? 0,
        }).ToArray();

        /// <summary>밤 카드 요청을 구성하고 패스와 공유하는 제출 기회를 예약합니다.</summary>
        public bool TryPrepareNightCardSubmission(out UseCardNightRequest request, out ulong ticket)
        {
            _handler.RequireMainThread();
            request = null;
            ticket = 0;
            const PlayerCardAction.SelectionMode mode = PlayerCardAction.SelectionMode.Night;
            if (_cards == null || !CardInputAllowed(mode) || !_cards.TryGetSubmission(mode, out var cards) ||
                !TryBeginNightCardSubmission(out var reservation)) return false;

            if (!isActiveAndEnabled || !_handler.Network.IsConnected || RemainingSeconds <= 0)
            {
                CancelRequest(reservation);
                return false;
            }

            ticket = reservation;
            request = new UseCardNightRequest { cardDatas = ToCardUseData(cards) };
            return true;
        }

        // 메인 스레드에서 사용한다. 번호는 늦은 완료가 새 요청을 해제하지 않도록 하는 로컬 식별자다.
        public bool TryBeginRequest(out ulong ticket, bool discard = false) =>
            TryReserveRequest(out ticket, discard: discard);

        /// <summary>밤 카드 선택을 마친 뒤 전송 직전에 호출한다. 전송을 취소하거나 실패한 경우에만 FinishRequest로 해제한다.</summary>
        public bool TryBeginNightCardSubmission(out ulong ticket) =>
            TryReserveRequest(out ticket, night: NightSubmission.CardsPending);

        private bool TryReserveRequest(out ulong ticket, bool discard = false, bool endTurn = false,
            NightSubmission night = NightSubmission.None, bool guard = false, uint[] discardIds = null,
            CardSelectionResult morning = null)
        {
            _handler.RequireMainThread();
            ticket = 0;
            if (guard)
            {
                if (!CanRespondToGuard || State.IsRequestPending || (_cards != null && _cards.IsBusy)) return false;
            }
            else if (night != NightSubmission.None)
            {
                if (!CanSubmitNight) return false;
            }
            else if (endTurn ? !CanEndTurn : !CanBeginRequest(discard)) return false;

            var next = State.Copy();
            ticket = ++_nextRequest;
            next.PendingRequest = ticket;
            if (morning != null)
            {
                var held = next.Hand.FirstOrDefault(c => c.CardInstanceId == morning.CardInstanceId);
                if (!next.IsMyTurn || !next.CanUseMorningCard(held.CardId) ||
                    CardIdMapping.ToCardType(held.CardId) != morning.CardType) return false;
                next.PendingMorningUse = (ticket, next.Round, next.Cycle, next.TurnPlayerId.Value,
                    morning.CardInstanceId, held.CardId, morning.TargetPlayerId ?? 0,
                    false, false, false, Time.realtimeSinceStartupAsDouble);
            }
            if (guard) next.PendingGuardRequest = ticket;
            next.PendingDiscardIds = discardIds;
            if (endTurn) next.IsEndingTurn = true;
            next.NightSubmission = night;
            Publish(next, GameChange.Action);
            return State.PendingRequest == ticket;
        }

        /// <summary>true는 전송 완료다. 턴 변경 또는 버리기 요구가 도착할 때까지 중복 전송을 막는다.</summary>
        public Task<bool> TryEndTurnAsync(CancellationToken token = default) => TrySendPhaseRequestAsync(endTurn: true, token);

        /// <summary>true는 미사용 요청의 TCP 쓰기 완료다. 다음 서버 전환 전까지는 제출 대기 상태를 유지한다.</summary>
        public Task<bool> TryUseNoCardNightAsync(CancellationToken token = default) => TrySendPhaseRequestAsync(endTurn: false, token);

        public async Task<CardSendResult> TrySendMorningCardAsync(Card card, uint target, CancellationToken token = default)
        {
            _handler.RequireMainThread();
            if (token.IsCancellationRequested) return new CardSendResult(CardSendStatus.Canceled);
            if (_cards == null || !CardInputAllowed(PlayerCardAction.SelectionMode.Morning) ||
                !_cards.TryCreateMorningUse(card, target, out var use) ||
                !TryReserveRequest(out ulong ticket, morning: use))
                return new CardSendResult(CardSendStatus.InvalidRequest);

            if (_cards == null || !_cards.CanSendMorningUse(card, target))
            {
                CancelRequest(ticket);
                return new CardSendResult(CardSendStatus.InvalidRequest);
            }
            var request = new UseCardMorningRequest { cardDatas = ToCardUseData(new[] { use }) };
            return await SendReservedAsync(ticket, request, token);
        }

        public async Task<CardSendResult> TrySendNightCardsAsync(CancellationToken token = default)
        {
            if (token.IsCancellationRequested) return new CardSendResult(CardSendStatus.Canceled);
            if (!TryPrepareNightCardSubmission(out var request, out ulong ticket))
                return new CardSendResult(CardSendStatus.InvalidRequest);
            return await SendReservedAsync(ticket, request, token);
        }

        private bool CanRespondToGuard => CanWriteInGame && State.Phase == GamePhase.Morning &&
            State.TurnPlayerId.HasValue && !State.IsMyTurn && State.GuardResponseDeadline is double deadline &&
            Time.realtimeSinceStartupAsDouble < deadline;

        private async void OnGuardDecided(bool useDefense, uint? cardInstanceId)
        {
            var result = await TrySendMorningGuardAsync(useDefense, cardInstanceId);
            if (result.Error != null) Debug.LogException(result.Error, this);
        }

        /// <summary>방어 안내 UI에서 호출할 송신 경로입니다. 수락할 경우 본인 방어 카드 ID를 전달합니다.</summary>
        public async Task<CardSendResult> TrySendMorningGuardAsync(bool useDefense, uint? cardInstanceId, CancellationToken token = default)
        {
            _handler.RequireMainThread();
            if (token.IsCancellationRequested) return new CardSendResult(CardSendStatus.Canceled);
            var request = new GuardAttackMorningRequest { useDefense = useDefense, cardInstanceId = useDefense ? cardInstanceId : null };
            if (!ValidGuard(request) || !TryReserveRequest(out ulong ticket, guard: true))
                return new CardSendResult(CardSendStatus.InvalidRequest);
            return await SendReservedAsync(ticket, request, token);
        }

        public Task<CardSendResult> TrySendDiscardAsync(CancellationToken token = default)
        {
            _handler.RequireMainThread();
            if (token.IsCancellationRequested) return Task.FromResult(new CardSendResult(CardSendStatus.Canceled));
            if (_cards == null || !_cards.TryGetSubmission(PlayerCardAction.SelectionMode.Discard, out var selected))
                return Task.FromResult(new CardSendResult(CardSendStatus.InvalidRequest));
            return TrySendDiscardAsync(selected.Select(card => card.CardInstanceId).ToArray(), token);
        }

        public async Task<CardSendResult> TrySendDiscardAsync(IReadOnlyList<uint> cardInstanceIds, CancellationToken token = default)
        {
            _handler.RequireMainThread();
            if (token.IsCancellationRequested) return new CardSendResult(CardSendStatus.Canceled);
            uint[] ids = cardInstanceIds?.ToArray();
            if (!ValidDiscard(ids) || !TryReserveRequest(out ulong ticket, discard: true, discardIds: ids))
                return new CardSendResult(CardSendStatus.InvalidRequest);
            return await SendReservedAsync(ticket, new DiscardCardRequest { cardInstanceIds = ids }, token);
        }

        private async Task<bool> TrySendPhaseRequestAsync(bool endTurn, CancellationToken token)
        {
            var night = endTurn ? NightSubmission.None : NightSubmission.NoCardPending;
            if (token.IsCancellationRequested || !TryReserveRequest(out var ticket, endTurn: endTurn, night: night)) return false;
            IRequest request = endTurn ? new EndTurnRequest() : new UseNoCardNightRequest();
            return (await SendReservedAsync(ticket, request, token)).Status == CardSendStatus.Sent;
        }

        private async Task<CardSendResult> SendReservedAsync(ulong ticket, IRequest request, CancellationToken token)
        {
            // 요청 예약 알림의 구독자가 턴, 연결 또는 손패를 바꿀 수 있으므로 큐에 넣기 직전에 다시 확인한다.
            CardSendResult result;
            if (token.IsCancellationRequested)
                result = new CardSendResult(CardSendStatus.Canceled);
            else if (State.PendingRequest != ticket || !CanWriteInGame ||
                (request is not GuardAttackMorningRequest && RemainingSeconds <= 0) || !IsCurrentRequest(request))
                result = new CardSendResult(CardSendStatus.InvalidRequest);
            else
                result = await _requestSender.SendAsync(request, token);

            if (result.Status != CardSendStatus.Sent) CancelRequest(ticket);
            return result;
        }

        private bool IsCurrentRequest(IRequest request) => request switch
        {
            UseCardMorningRequest p => State.HasCurrentMorningUse && State.PendingMorningUse is { } use &&
                !State.IsEndingTurn && !State.AwaitingMorningAttack && State.DiscardRequired == 0 &&
                State.CanUseMorningCard(use.CardId) &&
                p.cardDatas.Length == 1 && p.cardDatas[0].cardInstanceId == use.CardInstanceId &&
                p.cardDatas[0].targetPlayerId == use.TargetPlayerId && StillOwnsCardUses(p.cardDatas),
            UseCardNightRequest p => State.Phase == GamePhase.Night && State.NightSubmission == NightSubmission.CardsPending && StillOwnsCardUses(p.cardDatas),
            GuardAttackMorningRequest p => CanRespondToGuard && ValidGuard(p),
            DiscardCardRequest p => State.IsMyTurn && ValidDiscard(p.cardInstanceIds),
            EndTurnRequest => State.IsMyTurn && State.IsEndingTurn && !State.AwaitingMorningAttack && State.DiscardRequired == 0,
            UsePoliceActiveRequest p => State.Phase == GamePhase.Night && State.Job == PlayerJob.POLICE &&
                State.NightSubmission == NightSubmission.CardsPending && CanInvestigate(p.targetPlayerId) &&
                HandInputReady && State.Hand.Any(card => card.CardInstanceId == p.discardCardInstanceId),
            UseNoCardNightRequest => State.Phase == GamePhase.Night && State.NightSubmission == NightSubmission.NoCardPending,
            _ => false,
        };

        private bool ValidGuard(GuardAttackMorningRequest request) => !request.useDefense ||
            (HandInputReady && request.cardInstanceId is uint id &&
                State.Hand.Any(card => card.CardInstanceId == id && card.CardId == CardId.DefenseCard));

        private bool ValidDiscard(uint[] ids) => HandInputReady && ids != null && ids.Length > 0 &&
            ids.Length <= State.DiscardRequired && ids.Distinct().Count() == ids.Length &&
            ids.All(id => State.Hand.Any(card => card.CardInstanceId == id));

        private bool StillOwnsCardUses(CardUseData[] cards) => HandInputReady && cards.All(use =>
            State.Hand.Any(card => card.CardInstanceId == use.cardInstanceId &&
                (card.CardId is CardId.DistributionCard or CardId.DefenseCard ||
                 State.PlayerIds.Contains(use.targetPlayerId) && !State.IsFainted(use.targetPlayerId))));

        private void CancelRequest(ulong ticket, bool interrupted = false)
        {
            if (State.PendingRequest != ticket) return;
            var next = State.Copy();
            if (interrupted && next.PendingMorningUse is { CardId: CardId.AttackCard } && !next.HasAttackedThisTurn)
                next.AttackHistoryUnknown = true;
            next.PendingRequest = null;
            next.PendingMorningUse = null;
            next.PendingGuardRequest = null;
            next.PendingDiscardIds = null;
            next.NightSubmission = NightSubmission.None;
            if (next.DiscardRequired == 0) next.IsEndingTurn = false;
            Publish(next, GameChange.Action);
        }

        public void FinishRequest(ulong ticket)
        {
            _handler.RequireMainThread();
            // 컨트롤러가 직접 보낸 요청은 외부에서 해제하지 않는다.
            if (State.PendingMorningUse.HasValue || State.NightSubmission == NightSubmission.NoCardPending ||
                (State.IsEndingTurn && State.DiscardRequired == 0)) return;
            CancelRequest(ticket);
        }

        private void ResetSession() => Publish(new GameState(), GameChange.Session);

        // 재접속 시 누락된 행동을 재생하지 않고, 서버가 확정한 상태를 한 번에 게시한다.
        void IGamePacketReceiver.Restore(uint playerId, RoomStateNotification room, SyncGameState game)
        {
            var next = new GameState { LocalPlayerId = playerId };
            var changes = GameChange.Restored | GameChange.Participants | GameChange.Action;
            if (room != null)
            {
                next.RoomId = room.roomId;
                next.RoomName = room.roomName;
                next.RoomOwnerId = room.ownerId;
                next.Members = Array.AsReadOnly(room.members.Select(m =>
                    (m.playerId, m.nickname, m.colorId, m.faceId, m.hatId, m.isReady)).ToArray());
                next.PlayerIds = Freeze(room.members.Select(m => m.playerId));
            }
            if (game != null)
            {
                if (!State.IsPlaying || State.RoomId != room.roomId) changes |= GameChange.GameStarted;
                next.Round = game.round;
                next.Cycle = game.cycle;
                next.Phase = game.phase switch
                {
                    SyncGamePhase.Morning => GamePhase.Morning,
                    SyncGamePhase.Night => GamePhase.Night,
                    _ => GamePhase.Preparing
                };
                next.Health = Array.AsReadOnly(game.hps.Select(h => (h.playerId, h.hp)).ToArray());
                next.PlayerIds = Freeze(game.hps.Select(h => h.playerId));
                next.Scores = ScoresOf(game.scores);
                next.TurnOrder = Freeze(game.turnOrder);
                if (next.Phase == GamePhase.Morning && game.turnPlayerId != 0)
                {
                    next.TurnPlayerId = game.turnPlayerId;
                    // 복귀 스냅샷에는 이미 끝난 공격이 없다. 같은 턴으로 확인되는 기록만 이어 쓴다.
                    bool sameTurn = State.RoomId == next.RoomId && State.LocalPlayerId == playerId &&
                        State.Round == next.Round && State.Cycle == next.Cycle && State.TurnPlayerId == next.TurnPlayerId;
                    next.HasAttackedThisTurn = game.pendingAttack != null || (sameTurn && State.HasAttackedThisTurn);
                    next.AttackHistoryUnknown = next.IsMyTurn && !next.HasAttackedThisTurn &&
                        (!sameTurn || State.AttackHistoryUnknown || State.PendingMorningUse is { CardId: CardId.AttackCard });
                }
                RestoreTurnClock(next, game);
                if (game.me is { } me)
                {
                    next.Job = me.job;
                    next.MafiaPlayerIds = Freeze(me.mafiaPlayerIds);
                    next.DiscardRequired = me.discardCount;
                    next.IsEndingTurn = me.discardCount > 0;
                    if (me.nightSubmitted) next.NightSubmission = NightSubmission.Submitted;
                    if (me.questType != QuestType.None) next.Quest = (me.questType, me.questTargetPlayerId);
                    if (me.questCompleted) next.CompletedQuest = (me.questType, me.questBonusScore);
                    if (TryReadHand(new HandUpdatedNotification { cards = me.cards }, out var hand, out _, false))
                    {
                        next.Hand = Array.AsReadOnly(hand);
                        next.HasHandSnapshot = true;
                    }
                    else next.IsHandSnapshotRejected = true;
                }
            }
            _morningHealSnapshots.Clear();
            Publish(next, changes, handReceived: true);
        }

        void IGamePacketReceiver.OnDisconnected()
        {
            // 연결 종료 자체는 승패를 의미하지 않는다. 수신이 끝난 결과만 새 세션 전까지 남긴다.
            Publish(new GameState { FinalResult = State.FinalResult },
                GameChange.Session | GameChange.Disconnected | GameChange.Action);
        }

        private void LeaveRoom() =>
            Publish(new GameState { LocalPlayerId = State.LocalPlayerId }, GameChange.Participants);

        void IGamePacketReceiver.Receive(SetNicknameResponse p)
        {
            if (State.LocalPlayerId == p.playerId) return;
            var next = State.Copy();
            next.LocalPlayerId = p.playerId;
            Publish(next, GameChange.Participants);
        }

        void IGamePacketReceiver.Receive(RoomStateNotification p)
        {
            if (_morningSync is { Finished: false } sync)
            {
                sync.RoomConfirmed = State.RoomId == p.roomId && p.isPlaying && p.members != null &&
                    !Array.Exists(p.members, m => m == null) && p.members.Any(m => m.playerId == State.LocalPlayerId);
                _morningSync = sync;
            }
            if (p.members == null || Array.Exists(p.members, m => m == null)) return;
            if (State.RoomId.HasValue && State.RoomId != p.roomId) return;
            // 서버는 GameEnded 후 같은 방의 준비 상태를 해제하고 방 정보를 다시 전송한다.
            if (State.FinalResult != null && p.isPlaying) return;
            bool returning = State.Phase == GamePhase.Ended && !p.isPlaying;
            var next = returning
                ? new GameState { LocalPlayerId = State.LocalPlayerId, FinalResult = State.FinalResult }
                : State.Copy();
            next.RoomId = p.roomId;
            next.RoomName = p.roomName;
            next.RoomOwnerId = p.ownerId;
            next.Members = Array.AsReadOnly(p.members.Select(m =>
                (m.playerId, m.nickname, m.colorId, m.faceId, m.hatId, m.isReady)).ToArray());
            if (next.Phase == GamePhase.Waiting)
                next.PlayerIds = Array.AsReadOnly(p.members.Select(m => m.playerId).ToArray());
            var changes = GameChange.Participants;
            if (returning) changes |= GameChange.ReturnedToRoom;
            Publish(next, changes);
        }

        void IGamePacketReceiver.Receive(ExitRoomResponse p) => LeaveRoom();
        void IGamePacketReceiver.Receive(RemoveRoomResponse p) => LeaveRoom();
        void IGamePacketReceiver.Receive(KickedNotification p) { if (State.RoomId == p.roomId) LeaveRoom(); }
        void IGamePacketReceiver.Receive(RoomRemovedNotification p) { if (State.RoomId == p.roomId) LeaveRoom(); }

        void IGamePacketReceiver.Receive(GameStartedNotification p)
        {
            // 종료 직후에는 같은 방의 대기실 복귀 알림을 먼저 기다린다.
            if (State.Phase != GamePhase.Waiting || (State.RoomId.HasValue && State.RoomId != p.roomId)) return;
            var next = new GameState
            {
                RoomId = p.roomId, LocalPlayerId = State.LocalPlayerId,
                RoomName = State.RoomName, RoomOwnerId = State.RoomOwnerId,
                PlayerIds = Freeze(p.playerIds.Distinct()), Phase = GamePhase.Preparing
            };
            if (State.RoomId == p.roomId) next.Members = State.Members;
            Publish(next, GameChange.GameStarted | GameChange.Participants);
        }

        private GameState ForRound(uint round)
        {
            if (!State.IsPlaying || round == 0 || round < State.Round) return null;
            if (round == State.Round && !State.IsRoundActive) return null;
            var next = State.Copy();
            if (round > State.Round) next.BeginRound(round);
            return next;
        }

        // 같은 사이클에서는 낮 → 밤만 전진이다. 중복·역순 알림으로 입력이나 시계를 재설정하지 않는다.
        private GameState ForCycle(uint round, uint cycle, GamePhase phase)
        {
            var next = ForRound(round);
            if (next == null || cycle == 0 || cycle < next.Cycle) return null;
            if (cycle == next.Cycle && !(next.Phase == GamePhase.Morning && phase == GamePhase.Night))
                return null;

            next.ClearTurn();
            next.Cycle = cycle;
            next.Phase = phase;
            return next;
        }

        void IGamePacketReceiver.Receive(JobAssignedNotification p)
        {
            var next = ForRound(p.round);
            if (next == null) return;
            next.Job = p.job;
            next.MafiaPlayerIds = p.job == PlayerJob.MAFIA
                ? Freeze(p.mafiaPlayerIds.Where(next.PlayerIds.Contains).Distinct())
                : Array.Empty<uint>();
            Publish(next, GameChange.None);
        }

        void IGamePacketReceiver.Receive(QuestAssignedNotification p)
        {
            if (!State.IsPlaying || State.Quest == (p.questType, p.targetPlayerId)) return;
            var next = State.Copy();
            next.Quest = (p.questType, p.targetPlayerId);
            next.CompletedQuest = null;
            Publish(next, GameChange.Quest);
        }

        void IGamePacketReceiver.Receive(QuestCompletedNotification p)
        {
            // 라운드 번호가 없는 개인 알림이다. 정산 이후나 다른 배정의 완료를 새 퀘스트에 적용하지 않는다.
            if (!State.IsRoundActive || State.Quest?.Type != p.questType || State.IsQuestCompleted) return;
            var next = State.Copy();
            next.CompletedQuest = (p.questType, p.bonusScore);
            Publish(next, GameChange.QuestCompleted); // 보너스는 표시용이며 누적 점수에는 이미 포함되어 온다.
        }

        void IGamePacketReceiver.Receive(HandUpdatedNotification p)
        {
            if (!State.IsPlaying) return;
            var next = State.Copy();
            if (!TryReadHand(p, out var hand, out var error))
            {
                next.IsHandSnapshotRejected = true;
                Debug.LogWarning($"손패 스냅샷을 적용할 수 없습니다. {error}", this);
                Publish(next, GameChange.None, handReceived: true);
                return;
            }

            next.IsHandSnapshotRejected = false;
            next.HasHandSnapshot = true;
            if (!State.Hand.SequenceEqual(hand)) next.Hand = Array.AsReadOnly(hand);
            if (next.HasCurrentMorningUse && next.PendingMorningUse is { } use)
            {
                use.HandConfirmed = !next.Hand.Any(c => c.CardInstanceId == use.CardInstanceId);
                next.PendingMorningUse = use;
                TryCompleteMorningUse(next);
            }
            if (next.DiscardRequired > 0 && next.Hand.Count < State.Hand.Count)
            {
                uint removed = (uint)(State.Hand.Count - next.Hand.Count);
                next.DiscardRequired -= Math.Min(removed, next.DiscardRequired);
                if (next.PendingDiscardIds == null ||
                    next.PendingDiscardIds.All(id => next.Hand.All(card => card.CardInstanceId != id)))
                {
                    next.PendingRequest = null;
                    next.PendingDiscardIds = null;
                }
            }
            Publish(next, GameChange.None, handReceived: true);
        }

        private bool TryReadHand(HandUpdatedNotification packet, out (uint, CardId)[] hand, out string error, bool comparePrevious = true)
        {
            hand = null;
            if (packet.cards == null || Array.Exists(packet.cards, card => card == null))
            {
                error = "카드 목록 또는 항목이 비어 있습니다.";
                return false;
            }

            var previous = State.Hand.ToDictionary(card => card.CardInstanceId, card => card.CardId);
            var ids = new HashSet<uint>();
            foreach (var card in packet.cards)
            {
                if (!ids.Add(card.cardInstanceId))
                    error = $"인스턴스 ID 중복 ({card.cardInstanceId})";
                else if (!CardIdMapping.ToCardType(card.cardId).HasValue)
                    error = $"지원하지 않는 카드 ID ({(short)card.cardId})";
                else if (comparePrevious && previous.TryGetValue(card.cardInstanceId, out var oldCardId) && oldCardId != card.cardId)
                    error = $"같은 인스턴스 ID의 카드 종류 불일치 ({card.cardInstanceId})";
                else
                    continue;
                return false;
            }

            error = null;
            hand = packet.cards.Select(card => (card.cardInstanceId, card.cardId)).ToArray();
            return true;
        }

        void IGamePacketReceiver.Receive(DiscardRequiredNotification p)
        {
            if (!State.IsMyTurn || !State.IsLocalParticipant || State.PendingMorningUse.HasValue ||
                State.AwaitingMorningAttack || p.count == 0 || State.DiscardRequired == p.count) return;
            var next = State.Copy();
            next.IsEndingTurn = true;
            next.DiscardRequired = p.count;
            next.PendingRequest = null;
            next.PendingMorningUse = null;
            next.PendingDiscardIds = null;
            Publish(next, GameChange.Action);
        }

        void IGamePacketReceiver.Receive(MorningStartedNotification p)
        {
            var next = ForCycle(p.round, p.cycle, GamePhase.Morning);
            if (next == null) return;
            next.TurnOrder = Freeze(p.turnOrder);
            Publish(next, GameChange.None);
        }

        void IGamePacketReceiver.Receive(TurnStartedNotification p)
        {
            if (State.Phase != GamePhase.Morning || State.TurnPlayerId == p.playerId) return;
            var next = State.Copy();
            next.ClearTurn();
            next.TurnPlayerId = p.playerId;
            next.TimeLimitSeconds = p.timeLimitSeconds;
            next.StartedAt = _handler.PacketReceivedAt;
            Publish(next, GameChange.Turn);
        }

        void IGamePacketReceiver.Receive(NightStartedNotification p)
        {
            var next = ForCycle(p.round, p.cycle, GamePhase.Night);
            if (next == null) return;
            next.TurnOrder = Array.Empty<uint>();
            next.TimeLimitSeconds = p.timeLimitSeconds;
            next.StartedAt = _handler.PacketReceivedAt;
            Publish(next, GameChange.None);
        }

        void IGamePacketReceiver.Receive(PlayerEliminatedNotification p)
        {
            if (!State.IsPlaying || !State.PlayerIds.Contains(p.playerId)) return;
            var next = State.Copy();
            next.Eliminations = Array.AsReadOnly(State.Eliminations.Append((p.playerId, p.reason)).ToArray());
            next.PlayerIds = Without(State.PlayerIds, p.playerId);
            next.Health = Array.AsReadOnly(State.Health.Where(hp => hp.PlayerId != p.playerId).ToArray());
            next.Members = Array.AsReadOnly(State.Members.Where(m => m.PlayerId != p.playerId).ToArray());
            next.TurnOrder = Without(State.TurnOrder, p.playerId);
            next.MafiaPlayerIds = Without(State.MafiaPlayerIds, p.playerId);
            if (State.TurnPlayerId == p.playerId) next.ClearTurn();
            else if (State.PendingAttackTargetId == p.playerId)
            {
                // 대상 퇴장 시 서버는 대기 중인 공격을 폐기하며 결과 패킷을 보내지 않는다.
                CloseMorningAttack(next, _handler.PacketReceivedAt);
                ResolveMorningUseAttack(next, p.playerId);
            }
            if (State.LocalPlayerId == p.playerId)
            {
                next.PendingRequest = null;
                next.PendingMorningUse = null;
                next.PendingDiscardIds = null;
                next.NightSubmission = NightSubmission.None;
                next.GuardResponseDeadline = null;
                next.PendingGuardRequest = null;
            }
            Publish(next, GameChange.Participants | GameChange.PlayerEliminated);
        }

        void IGamePacketReceiver.Receive(RoundResultNotification p)
        {
            // 결과에는 round 필드가 없다. 수신 순서상 현재 열린 라운드만 한 번 닫는다.
            if (!State.IsRoundActive) return;
            var next = State.Copy();
            next.ClearRoundData();
            next.Phase = GamePhase.RoundResult;
            next.Scores = ScoresOf(p.scores);
            next.RecordRoundResult(p.winnerTeam,
                Array.AsReadOnly(p.quests.Select(q => (q.playerId, q.questType, q.bonusScore)).ToArray()));
            Publish(next, GameChange.RoundResult);
        }

        void IGamePacketReceiver.Receive(GameEndedNotification p)
        {
            if (!State.IsPlaying || State.RoomId != p.roomId) return;
            var next = State.Copy();
            next.ClearRoundData();
            next.Phase = GamePhase.Ended;
            next.Scores = ScoresOf(p.scores);
            next.WinnerIds = Freeze(p.winnerIds);
            next.FinalResult = new GameResult(next);
            Publish(next, GameChange.GameEnded);
        }

        private static IReadOnlyList<uint> Freeze(IEnumerable<uint> ids) => Array.AsReadOnly(ids.ToArray());
        private static IReadOnlyList<uint> Without(IEnumerable<uint> ids, uint id) => Freeze(ids.Where(i => i != id));
        private static IReadOnlyList<(uint, uint)> ScoresOf(PlayerScore[] scores)
        {
            // 정산과 종료 모두 서버가 보낸 전체 누적값이다. 순서만 바뀐 패킷은 점수 변경이 아니다.
            var byId = new Dictionary<uint, uint>(scores.Length);
            foreach (var entry in scores) byId[entry.playerId] = entry.score;
            return Array.AsReadOnly(byId.OrderBy(pair => pair.Key).Select(pair => (pair.Key, pair.Value)).ToArray());
        }

        private void Publish(GameState next, GameChange changes, bool handReceived = false)
        {
            var old = State;
            if (_morningSync?.Ticket != next.PendingMorningUse?.Ticket) _morningSync = null;
            double now = Time.realtimeSinceStartupAsDouble;
            next.SecondsLeft = (uint)Math.Ceiling(next.RemainingSeconds(now));
            next.GuardSecondsLeft = GuardSecondsAt(next, now);
            if (old.GuardResponseDeadline != next.GuardResponseDeadline || old.GuardSecondsLeft != next.GuardSecondsLeft)
                changes |= GameChange.GuardResponse;
            if (old.SecondsLeft != next.SecondsLeft || old.StartedAt != next.StartedAt ||
                (changes & GameChange.Turn) != 0)
                changes |= GameChange.Timer;
            if (old.SecondsLeft > 0 && next.SecondsLeft == 0) changes |= GameChange.Action;
            bool sameCycle = old.Round == next.Round && old.Cycle == next.Cycle;
            if (old.Phase == GamePhase.Morning && (!sameCycle || next.Phase != GamePhase.Morning))
                changes |= GameChange.MorningEnded;
            if (next.Phase == GamePhase.Morning && (!sameCycle || old.Phase != GamePhase.Morning))
                changes |= GameChange.MorningStarted;
            if (old.Phase == GamePhase.Night && (!sameCycle || next.Phase != GamePhase.Night))
                changes |= GameChange.NightEnded;
            if (next.Phase == GamePhase.Night && (!sameCycle || old.Phase != GamePhase.Night))
                changes |= GameChange.NightStarted;
            if (old.NightSubmission != next.NightSubmission) changes |= GameChange.NightSubmissionChanged;
            if (old.Phase != next.Phase) changes |= GameChange.Phase;
            if (old.Round != next.Round && next.Round != 0) changes |= GameChange.Round;
            if (next.Cycle != 0 && (old.Round != next.Round || old.Cycle != next.Cycle))
                changes |= GameChange.Cycle;
            if (old.TurnPlayerId != next.TurnPlayerId) changes |= GameChange.Turn;
            if (old.Job != next.Job || !old.MafiaPlayerIds.SequenceEqual(next.MafiaPlayerIds)) changes |= GameChange.Job;
            if (old.Quest != next.Quest || old.CompletedQuest != next.CompletedQuest) changes |= GameChange.Quest;
            if (!old.Hand.SequenceEqual(next.Hand)) changes |= GameChange.Hand;
            if (!ReferenceEquals(old.Health, next.Health) && !old.Health.SequenceEqual(next.Health))
                changes |= GameChange.Health;
            if (!ReferenceEquals(old.Scores, next.Scores) && !old.Scores.SequenceEqual(next.Scores))
                changes |= GameChange.Scores;
            if (old.PendingRequest != next.PendingRequest || old.DiscardRequired != next.DiscardRequired ||
                (changes & (GameChange.Turn | GameChange.Phase | GameChange.Cycle | GameChange.Participants)) != 0)
                changes |= GameChange.Action;

            bool handInputWasReady = HandInputReady;
            State = next;
            if (handReceived || (changes & GameChange.Hand) != 0 || old.IsHandSnapshotRejected != next.IsHandSnapshotRejected ||
                old.HasHandSnapshot != next.HasHandSnapshot)
                HandSnapshotChanged?.Invoke(next, (changes & GameChange.Restored) != 0);
            bool handInputChanged = handInputWasReady != HandInputReady;
            if (handInputChanged) changes |= GameChange.Action;
            const GameChange windowChanged = GameChange.Turn | GameChange.Phase | GameChange.Cycle | GameChange.Session;
            if ((changes & windowChanged) != 0)
            {
                _investigating = false;
                _morningHealSnapshots.Clear();
                if (_cards != null) _cards.CloseWindow();
            }
            if ((changes & GameChange.GameEnded) != 0)
                BindCardAction(null); // 종료 이벤트 전 선택 취소 및 Ready 구독 해제
            else if ((changes & (windowChanged | GameChange.Hand | GameChange.Participants | GameChange.Health |
                GameChange.GuardResponse | GameChange.MorningAttackResult | GameChange.NightCardResult)) != 0 ||
                handInputChanged || old.PendingRequest != next.PendingRequest || old.IsEndingTurn != next.IsEndingTurn ||
                old.AwaitingMorningAttack != next.AwaitingMorningAttack ||
                old.HasAttackedThisTurn != next.HasAttackedThisTurn || old.AttackHistoryUnknown != next.AttackHistoryUnknown ||
                old.DiscardRequired != next.DiscardRequired ||
                (old.SecondsLeft > 0 && next.SecondsLeft == 0))
                RefreshCardWindow();
            if (StateChanged == null || changes == GameChange.None) return;

            // 구독 중 요청을 시작하거나 끝내더라도 다른 구독자가 이전 상태를 먼저 받도록 한다.
            _events.Enqueue((changes, next));
            if (_publishing) return;
            _publishing = true;
            try
            {
                while (_events.TryDequeue(out var item))
                {
                    var listeners = StateChanged;
                    if (listeners == null) continue;
                    foreach (Action<GameChange, GameState> listener in listeners.GetInvocationList())
                    {
                        try { listener(item.Changes, item.Snapshot); }
                        catch (Exception error) { Debug.LogException(error, this); }
                    }
                }
            }
            finally
            {
                _publishing = false;
            }
        }
    }
}
