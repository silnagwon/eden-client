using System;
using System.Collections.Generic;
using System.Linq;
using Eden.Network;
using Eden.Network.Protocol;

namespace Eden.Game
{
    public sealed partial class GameFlowController
    {
        // ef5425d의 서버 방어 대기 시간. 안내 패킷에는 마감 시각이 없어 입력 제한에만 사용한다.
        private const double GuardReactionSeconds = 3;
        private const double MorningResultTimeout = 3;
        private (ulong Ticket, bool RoomConfirmed, bool Finished)? _morningSync;
        private readonly HashSet<(uint TargetId, uint Hp)> _morningHealSnapshots = new();

        private static uint GuardSecondsAt(GameState state, double now) => state.GuardResponseDeadline is double deadline
            ? (uint)Math.Ceiling(Math.Max(0, deadline - now)) : 0;

        void IGamePacketReceiver.Receive(RoundStartedNotification packet)
        {
            if (packet.round <= State.Round || !TryReadHealth(packet.hps, out var health)) return;
            var next = ForRound(packet.round);
            if (next == null) return;
            next.Health = health;
            Publish(next, GameChange.None);
        }

        private static void TryCompleteMorningUse(GameState next)
        {
            if (!next.HasCurrentMorningUse || next.PendingMorningUse is not { HandConfirmed: true, UseConfirmed: true } use ||
                next.IsHandSnapshotRejected || (use.CardId == CardId.AttackCard && !use.AttackResolved)) return;

            next.PendingMorningUse = null;
            next.PendingRequest = null;
        }

        private void CheckMorningUseTimeout(double now)
        {
            if (_morningSync.HasValue || State.PendingMorningUse is not { } use ||
                !State.HasCurrentMorningUse || !_handler.Network.IsConnected || IsReconnecting) return;

            // 공격이 승인되면 방어 시간을 먼저 보장하고 결과 전송 지연을 기다린다.
            double deadline = State.TurnPausedAt is double paused && use.CardId == CardId.AttackCard
                ? paused + GuardReactionSeconds + MorningResultTimeout : use.RequestedAt + MorningResultTimeout;
            if (now < deadline) return;
            _morningSync = (use.Ticket, false, false);
            _ = RequestMorningSnapshotAsync(use.Ticket);
        }

        private async System.Threading.Tasks.Task RequestMorningSnapshotAsync(ulong ticket)
        {
            var result = await _requestSender.SendAsync(new SynchronizeStateRequest());
            if (result.Status != CardSendStatus.Sent && _morningSync?.Ticket == ticket)
                _morningSync = (ticket, false, true);
        }

        private void RestoreTurnClock(GameState next, SyncGameState game)
        {
            next.TimeLimitSeconds = game.secondsLeft;
            next.StartedAt = _handler.PacketReceivedAt;
            next.PendingAttackTargetId = game.pendingAttack?.targetPlayerId;
            next.TurnPausedAt = game.pendingAttack != null ? next.StartedAt : null;
            next.GuardResponseDeadline = game.pendingAttack is { } attack && attack.targetPlayerId == next.LocalPlayerId
                ? _handler.PacketReceivedAt + attack.secondsLeft : null;
        }

        void IGamePacketReceiver.Receive(SynchronizeStateResponse packet)
        {
            // 일반 연결의 조회는 서버가 먼저 보낸 같은 방 정보와 현재 티켓에만 적용한다.
            if (_morningSync is not { Finished: false } sync || !State.HasCurrentMorningUse ||
                State.PendingMorningUse is not { } use || sync.Ticket != use.Ticket) return;
            _morningSync = (sync.Ticket, false, true);
            var game = packet.game;
            if (!sync.RoomConfirmed || packet.result != Result.Ok || game == null ||
                game.phase != SyncGamePhase.Morning || game.round != use.Round || game.cycle != use.Cycle ||
                game.turnPlayerId != use.TurnPlayerId || game.me == null || game.me.discardCount != 0 ||
                game.hps?.Length != State.PlayerIds.Count || !TryReadHealth(game.hps, out var health) ||
                !TryReadHand(new HandUpdatedNotification { cards = game.me.cards }, out var hand, out _)) return;

            bool retained = hand.Any(c => c.Item1 == use.CardInstanceId);
            if (retained && (use.HandConfirmed || use.UseConfirmed || use.AttackResolved)) return;
            if (game.pendingAttack is { } attack && (retained || use.CardId != CardId.AttackCard ||
                use.AttackResolved || attack.attackerId != use.TurnPlayerId || attack.targetPlayerId != use.TargetPlayerId ||
                !State.PlayerIds.Contains(attack.targetPlayerId))) return;

            // 같은 턴의 손패·HP·시계만 복구한다. 기존 조사 기록과 연출은 재생하지 않는다.
            var next = State.Copy();
            if (use.CardId == CardId.AttackCard && !retained)
            {
                next.HasAttackedThisTurn = true;
                if (game.pendingAttack == null) ForgetHealsAfterDamage(use.TargetPlayerId, health);
            }
            next.Health = health;
            next.Hand = Array.AsReadOnly(hand);
            next.IsHandSnapshotRejected = false;
            RestoreTurnClock(next, game);
            if (game.pendingAttack != null)
            {
                use.HandConfirmed = use.UseConfirmed = true;
                next.PendingMorningUse = use;
            }
            else
            {
                // 카드가 남아 있으면 미사용, 없으면 처리 완료. 두 경우 모두 자동 제출하지 않는다.
                next.PendingMorningUse = null;
                next.PendingRequest = null;
            }
            Publish(next, GameChange.Action | GameChange.Timer, handReceived: true);
        }

        private static void ResolveMorningUseAttack(GameState next, uint target)
        {
            if (!next.HasCurrentMorningUse || next.PendingMorningUse is not { CardId: CardId.AttackCard } use ||
                use.TargetPlayerId != target) return;
            use.AttackResolved = true;
            next.PendingMorningUse = use;
            TryCompleteMorningUse(next);
        }

        void IGamePacketReceiver.Receive(MorningCardUsedNotification packet)
        {
            // 보급은 대상이 없어 번호가 0으로 온다.
            if (State.Phase != GamePhase.Morning || State.TurnPlayerId != packet.playerId ||
                packet.targetHp > int.MaxValue ||
                (packet.cardId == CardId.DistributionCard ? packet.targetPlayerId != 0 :
                    !State.PlayerIds.Contains(packet.targetPlayerId))) return;

            var next = State.Copy();
            if (next.PendingMorningUse is { } use)
            {
                if (!next.HasCurrentMorningUse || use.UseConfirmed || use.CardId != packet.cardId ||
                    use.TargetPlayerId != packet.targetPlayerId) return;
                use.UseConfirmed = true;
                next.PendingMorningUse = use;
            }
            // 내 요청을 이미 정리한 뒤 도착한 사용 알림으로 연출이나 방어 대기를 반복하지 않는다.
            else if (State.IsMyTurn) return;

            var changes = GameChange.None;
            if (packet.cardId == CardId.AttackCard)
            {
                if (State.HasAttackedThisTurn && next.PendingMorningUse is not { AttackResolved: true }) return;
                next.HasAttackedThisTurn = true;
                // 최종 결과가 먼저 온 경우 이미 끝난 방어 대기를 다시 열지 않는다.
                if (next.PendingMorningUse is not { AttackResolved: true })
                {
                    if (State.PendingAttackTargetId.HasValue) return;
                    next.PendingAttackTargetId = packet.targetPlayerId;
                    next.TurnPausedAt = _handler.PacketReceivedAt;
                    changes = GameChange.Action | GameChange.Timer;
                }
            }
            else if (packet.cardId == CardId.HealCard)
            {
                if (!_morningHealSnapshots.Add((packet.targetPlayerId, packet.targetHp)) && !State.HasCurrentMorningUse)
                    return;
                SetHealth(next, packet.targetPlayerId, packet.targetHp);
            }

            TryCompleteMorningUse(next);
            Publish(next, changes);
            CardUsed?.Invoke(packet.playerId, packet.cardId,
                packet.cardId == CardId.DistributionCard ? null : packet.targetPlayerId);
        }

        void IGamePacketReceiver.Receive(AttackGuardGuideNotification packet)
        {
            if (!State.IsLocalParticipant || State.Phase != GamePhase.Morning || !State.TurnPlayerId.HasValue ||
                State.IsMyTurn || State.GuardResponseDeadline.HasValue || State.MorningAttack.HasValue ||
                (State.HasAttackedThisTurn && !State.PendingAttackTargetId.HasValue) ||
                (State.PendingAttackTargetId is uint target && target != State.LocalPlayerId)) return;

            var next = State.Copy();
            next.GuardResponseDeadline = _handler.PacketReceivedAt + GuardReactionSeconds;
            Publish(next, GameChange.Action);
        }

        void IGamePacketReceiver.Receive(MorningAttackResultNotification packet)
        {
            if (State.Phase != GamePhase.Morning || State.TurnPlayerId != packet.attackerId ||
                State.MorningAttack.HasValue || packet.targetHp > int.MaxValue ||
                (State.HasAttackedThisTurn && !State.PendingAttackTargetId.HasValue) ||
                (State.IsMyTurn && !State.PendingMorningUse.HasValue && !State.PendingAttackTargetId.HasValue) ||
                !State.PlayerIds.Contains(packet.targetPlayerId) ||
                (State.PendingMorningUse is { } use && (!State.HasCurrentMorningUse ||
                    use.CardId != CardId.AttackCard || use.TargetPlayerId != packet.targetPlayerId)) ||
                (State.PendingAttackTargetId is uint target && target != packet.targetPlayerId)) return;

            var next = State.Copy();
            next.HasAttackedThisTurn = true;
            next.MorningAttack = (packet.attackerId, packet.targetPlayerId, packet.blocked, packet.targetHp);
            SetHealth(next, packet.targetPlayerId, packet.targetHp);
            if (!packet.blocked) ForgetHealsAfterDamage(packet.targetPlayerId, next.Health);
            CloseMorningAttack(next, _handler.PacketReceivedAt);
            ResolveMorningUseAttack(next, packet.targetPlayerId);
            Publish(next, GameChange.MorningAttackResult | GameChange.Action);
        }

        // 피해로 내려간 HP보다 높은 회복 결과는 같은 턴에도 다시 도달할 수 있다.
        private void ForgetHealsAfterDamage(uint target, IReadOnlyList<(uint PlayerId, uint Hp)> health)
        {
            if (State.TryGetHp(target, out uint before) &&
                GameState.TryFindPlayerValue(health, target, out uint after) && after < before)
                _morningHealSnapshots.RemoveWhere(entry => entry.TargetId == target && entry.Hp > after);
        }

        private static void CloseMorningAttack(GameState state, double receivedAt)
        {
            if (state.TurnPausedAt is double pausedAt && state.StartedAt is double startedAt)
                state.StartedAt = startedAt + Math.Max(0, receivedAt - pausedAt);
            state.TurnPausedAt = null;
            state.PendingAttackTargetId = null;
            state.GuardResponseDeadline = null;
            if (state.PendingGuardRequest is ulong guard && state.PendingRequest == guard)
                state.PendingRequest = null;
            state.PendingGuardRequest = null;
        }

        void IGamePacketReceiver.Receive(NightResultNotification packet)
        {
            if (State.Phase != GamePhase.Night || State.Round != packet.round || State.Cycle != packet.cycle ||
                State.IsCurrentNightResolved || packet.effects == null || packet.faintedPlayerIds == null ||
                Array.Exists(packet.effects, effect => effect == null) || !TryReadHealth(packet.hps, out var health)) return;

            var next = State.Copy();
            next.Health = health;
            next.LastNightCards = new NightCardResult(packet);
            Publish(next, GameChange.NightCardResult | GameChange.Action);
        }

        private static void SetHealth(GameState state, uint playerId, uint hp)
        {
            if (state.TryGetHp(playerId, out var previous) && previous == hp) return;
            state.Health = Array.AsReadOnly(state.Health.Where(entry => entry.PlayerId != playerId)
                .Append((PlayerId: playerId, Hp: hp)).OrderBy(entry => entry.PlayerId).ToArray());
        }

        private bool TryReadHealth(PlayerHp[] entries, out IReadOnlyList<(uint PlayerId, uint Hp)> health)
        {
            health = null;
            if (entries == null) return false;
            var byId = new Dictionary<uint, uint>(entries.Length);
            foreach (var entry in entries)
            {
                if (entry == null || entry.hp > int.MaxValue) return false;
                if (State.PlayerIds.Contains(entry.playerId) && !byId.TryAdd(entry.playerId, entry.hp)) return false;
            }
            // 라운드와 밤 결과는 전체 HP 스냅샷이다. 누락된 플레이어의 기절 상태를 해제하지 않는다.
            if (byId.Count != State.PlayerIds.Count) return false;
            health = Array.AsReadOnly(byId.OrderBy(entry => entry.Key).Select(entry => (entry.Key, entry.Value)).ToArray());
            return true;
        }
    }
}
