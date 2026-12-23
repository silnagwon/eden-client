using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Eden.Network;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Game
{
    /// <summary>ServerNetwork에서만 등록한다. 씬의 표시 계층은 State를 먼저 읽고 이후 변경을 구독한다.</summary>
    [DefaultExecutionOrder(-900)]
    [DisallowMultipleComponent, RequireComponent(typeof(GamePacketHandler))]
    public sealed class GameFlowController : MonoBehaviour, IGamePacketReceiver
    {
        public static GameFlowController Instance { get; private set; }
        public GameState State { get; private set; } = new();
        public event Action<GameChange, GameState> StateChanged;

        private GamePacketHandler _handler;
        private PlayerCardAction _cards;
        private ulong _nextRequest;
        private readonly Queue<(GameChange Changes, GameState Snapshot)> _events = new();
        private bool _publishing;

        private void Awake()
        {
            _handler = GetComponent<GamePacketHandler>();
            if (_handler != GamePacketHandler.Instance) return; // ServerScene 재진입으로 제거될 루트
            Instance = this;
            _handler.Network.SessionReset += ResetSession;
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
            Instance = null;
            StateChanged = null;
        }

        public double RemainingSeconds => State.RemainingSeconds(Time.realtimeSinceStartupAsDouble);

        private void LateUpdate()
        {
            if (Instance != this || !State.StartedAt.HasValue) return;
            uint seconds = (uint)Math.Ceiling(RemainingSeconds);
            if (seconds == State.SecondsLeft) return;
            // 표시 시간이 끝나면 입력만 막는다. 다음 턴과 페이즈는 서버가 통지한다.
            Publish(State.Copy(), GameChange.Timer);
        }

        // 일반 행동과 초과분 버리기의 공통 입력 조건만 확인한다. 카드·직업별 권한은 별도 판정한다.
        private bool InputAvailable => isActiveAndEnabled && _handler.Network.IsConnected &&
            State.IsLocalParticipant && !State.IsRequestPending && RemainingSeconds > 0;
        public bool CanAct => InputAvailable && !State.IsEndingTurn && State.DiscardRequired == 0 &&
            (State.IsMyTurn || State.Phase == GamePhase.Night);
        public bool CanDiscard => InputAvailable && State.IsMyTurn && State.DiscardRequired > 0;
        private bool CanBeginRequest(bool discard) =>
            (discard ? CanDiscard : CanAct) && (_cards == null || !_cards.IsBusy);
        public bool CanEndTurn => State.IsMyTurn && CanBeginRequest(false);
        public bool CanSubmitNight => State.Phase == GamePhase.Night && CanBeginRequest(false);

        internal void BindCardAction(PlayerCardAction action)
        {
            if (ReferenceEquals(_cards, action)) return;
            if (_cards != null)
            {
                _cards.Ready -= RefreshCardWindow;
                _cards.CloseWindow();
            }
            _cards = action;
            if (_cards == null) return;
            _cards.Ready += RefreshCardWindow;
            RefreshCardWindow();
        }

        private bool MorningInputAllowed() => State.IsMyTurn && CanAct;

        private void RefreshCardWindow()
        {
            if (_cards == null) return;
            if (!_cards.IsReady || !MorningInputAllowed() || State.Hand.Count == 0)
            {
                _cards.CloseWindow();
                return;
            }
            _cards.OpenWindow(State.Hand.Select(card => card.CardInstanceId).ToArray(),
                _ => State.PlayerIds, isAllowed: MorningInputAllowed);
        }

        // 메인 스레드에서 사용한다. 번호는 늦은 완료가 새 요청을 해제하지 않도록 하는 로컬 식별자다.
        public bool TryBeginRequest(out ulong ticket, bool discard = false) =>
            TryReserveRequest(out ticket, discard: discard);

        /// <summary>밤 카드 선택을 마친 뒤 전송 직전에 호출한다. 전송을 취소하거나 실패한 경우에만 FinishRequest로 해제한다.</summary>
        public bool TryBeginNightCardSubmission(out ulong ticket) =>
            TryReserveRequest(out ticket, night: NightSubmission.CardsPending);

        private bool TryReserveRequest(out ulong ticket, bool discard = false, bool endTurn = false,
            NightSubmission night = NightSubmission.None)
        {
            _handler.RequireMainThread();
            ticket = 0;
            if (night != NightSubmission.None)
            {
                if (!CanSubmitNight) return false;
            }
            else if (endTurn ? !CanEndTurn : !CanBeginRequest(discard)) return false;

            var next = State.Copy();
            ticket = ++_nextRequest;
            next.PendingRequest = ticket;
            if (endTurn) next.IsEndingTurn = true;
            next.NightSubmission = night;
            Publish(next, GameChange.Action);
            return State.PendingRequest == ticket;
        }

        /// <summary>true는 전송 완료다. 턴 변경 또는 버리기 요구가 도착할 때까지 중복 전송을 막는다.</summary>
        public Task<bool> TryEndTurnAsync() => TrySendPhaseRequestAsync(endTurn: true);

        /// <summary>true는 미사용 요청의 TCP 쓰기 완료다. 다음 서버 전환 전까지는 제출 대기 상태를 유지한다.</summary>
        public Task<bool> TryUseNoCardNightAsync() => TrySendPhaseRequestAsync(endTurn: false);

        private async Task<bool> TrySendPhaseRequestAsync(bool endTurn)
        {
            var night = endTurn ? NightSubmission.None : NightSubmission.NoCardPending;
            if (!TryReserveRequest(out var ticket, endTurn: endTurn, night: night)) return false;
            try
            {
                // 요청 대기 이벤트 도중 비활성화되거나 제한 시간이 만료되면 전송하지 않는다.
                if (!isActiveAndEnabled || !_handler.Network.IsConnected || RemainingSeconds <= 0)
                {
                    CancelRequest(ticket);
                    return false;
                }
                IRequest request = endTurn ? new EndTurnRequest() : new UseNoCardNightRequest();
                await _handler.Network.SendAsync(request);
                return true;
            }
            catch
            {
                CancelRequest(ticket);
                throw;
            }
        }

        private void CancelRequest(ulong ticket)
        {
            if (State.PendingRequest != ticket) return;
            var next = State.Copy();
            next.PendingRequest = null;
            next.NightSubmission = NightSubmission.None;
            if (next.DiscardRequired == 0) next.IsEndingTurn = false;
            Publish(next, GameChange.Action);
        }

        public void FinishRequest(ulong ticket)
        {
            _handler.RequireMainThread();
            // 컨트롤러가 직접 보낸 요청은 외부에서 해제하지 않는다.
            if (State.NightSubmission == NightSubmission.NoCardPending ||
                (State.IsEndingTurn && State.DiscardRequired == 0)) return;
            CancelRequest(ticket);
        }

        private void ResetSession() => Publish(new GameState(), GameChange.Session);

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
            next.Hand = Array.AsReadOnly(p.cards.Select(c => (c.cardInstanceId, c.cardId)).ToArray());
            if (next.DiscardRequired > 0 && next.Hand.Count < State.Hand.Count)
            {
                uint removed = (uint)(State.Hand.Count - next.Hand.Count);
                next.DiscardRequired -= Math.Min(removed, next.DiscardRequired);
                next.PendingRequest = null;
            }
            Publish(next, GameChange.None);
        }

        void IGamePacketReceiver.Receive(DiscardRequiredNotification p)
        {
            if (!State.IsMyTurn || !State.IsLocalParticipant || p.count == 0 || State.DiscardRequired == p.count) return;
            var next = State.Copy();
            next.IsEndingTurn = true;
            next.DiscardRequired = p.count;
            next.PendingRequest = null;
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
            next.Members = Array.AsReadOnly(State.Members.Where(m => m.PlayerId != p.playerId).ToArray());
            next.TurnOrder = Without(State.TurnOrder, p.playerId);
            next.MafiaPlayerIds = Without(State.MafiaPlayerIds, p.playerId);
            if (State.TurnPlayerId == p.playerId) next.ClearTurn();
            if (State.LocalPlayerId == p.playerId)
            {
                next.PendingRequest = null;
                next.NightSubmission = NightSubmission.None;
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

        private void Publish(GameState next, GameChange changes)
        {
            var old = State;
            next.SecondsLeft = (uint)Math.Ceiling(next.RemainingSeconds(Time.realtimeSinceStartupAsDouble));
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
            if (!ReferenceEquals(old.Scores, next.Scores) && !old.Scores.SequenceEqual(next.Scores))
                changes |= GameChange.Scores;
            if (old.PendingRequest != next.PendingRequest || old.DiscardRequired != next.DiscardRequired ||
                (changes & (GameChange.Turn | GameChange.Phase | GameChange.Cycle | GameChange.Participants)) != 0)
                changes |= GameChange.Action;

            State = next;
            if ((changes & GameChange.GameEnded) != 0)
                BindCardAction(null); // 종료 이벤트 전 선택 취소 및 Ready 구독 해제
            else if ((changes & (GameChange.Turn | GameChange.Hand | GameChange.Phase | GameChange.Session)) != 0 ||
                old.PendingRequest != next.PendingRequest || old.IsEndingTurn != next.IsEndingTurn ||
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
