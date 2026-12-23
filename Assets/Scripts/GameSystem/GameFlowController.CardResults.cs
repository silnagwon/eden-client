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

        void IGamePacketReceiver.Receive(MorningCardUsedNotification packet)
        {
            // 보급은 대상이 없어 번호가 0으로 온다.
            if (State.Phase != GamePhase.Morning || State.TurnPlayerId != packet.playerId || State.MorningAttack.HasValue ||
                (packet.cardId != CardId.DistributionCard && !State.PlayerIds.Contains(packet.targetPlayerId))) return;

            CardUsed?.Invoke(packet.playerId, packet.cardId,
                packet.cardId == CardId.DistributionCard ? null : packet.targetPlayerId);

            if (packet.cardId == CardId.AttackCard)
            {
                if (State.PendingAttackTargetId.HasValue) return;
                var next = State.Copy();
                next.PendingAttackTargetId = packet.targetPlayerId;
                next.TurnPausedAt = _handler.PacketReceivedAt;
                Publish(next, GameChange.Action | GameChange.Timer);
            }
            else if (packet.cardId == CardId.HealCard && packet.targetHp <= int.MaxValue &&
                     _morningHealSnapshots.Add((packet.targetPlayerId, packet.targetHp)))
            {
                var next = State.Copy();
                SetHealth(next, packet.targetPlayerId, packet.targetHp);
                Publish(next, GameChange.None);
            }
        }

        void IGamePacketReceiver.Receive(AttackGuardGuideNotification packet)
        {
            if (!State.IsLocalParticipant || State.Phase != GamePhase.Morning || !State.TurnPlayerId.HasValue ||
                State.IsMyTurn || State.GuardResponseDeadline.HasValue || State.MorningAttack.HasValue ||
                (State.PendingAttackTargetId is uint target && target != State.LocalPlayerId)) return;

            var next = State.Copy();
            next.GuardResponseDeadline = _handler.PacketReceivedAt + GuardReactionSeconds;
            Publish(next, GameChange.Action);
        }

        void IGamePacketReceiver.Receive(MorningAttackResultNotification packet)
        {
            if (State.Phase != GamePhase.Morning || State.TurnPlayerId != packet.attackerId ||
                State.MorningAttack.HasValue || packet.targetHp > int.MaxValue ||
                !State.PlayerIds.Contains(packet.targetPlayerId) ||
                (State.PendingAttackTargetId is uint target && target != packet.targetPlayerId)) return;

            var next = State.Copy();
            next.MorningAttack = (packet.attackerId, packet.targetPlayerId, packet.blocked, packet.targetHp);
            SetHealth(next, packet.targetPlayerId, packet.targetHp);
            CloseMorningAttack(next, _handler.PacketReceivedAt);
            Publish(next, GameChange.MorningAttackResult | GameChange.Action);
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
