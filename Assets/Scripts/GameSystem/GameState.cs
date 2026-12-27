using System;
using System.Collections.Generic;
using System.Linq;
using Eden.Network.Protocol;

namespace Eden.Game
{
    // 클라이언트 표시용 단계. 서버의 패킷 ID나 직렬화 값으로 사용하지 않는다.
    public enum GamePhase { Waiting, Preparing, Morning, Night, RoundResult, Ended }

    // 개인별 승인 응답이 없으므로 전송 완료를 제출 성공으로 표시하지 않는다.
    public enum NightSubmission { None, CardsPending, NoCardPending, Submitted }

    [Flags]
    public enum GameChange
    {
        None = 0,
        Session = 1 << 0,
        Participants = 1 << 1,
        GameStarted = 1 << 2,
        Round = 1 << 3,
        Phase = 1 << 4,
        Turn = 1 << 5,
        Job = 1 << 6,
        Quest = 1 << 7,
        Hand = 1 << 8,
        Action = 1 << 9,
        Scores = 1 << 10,
        RoundResult = 1 << 11,
        GameEnded = 1 << 12,
        PlayerEliminated = 1 << 13,
        Cycle = 1 << 14,
        MorningStarted = 1 << 15,
        MorningEnded = 1 << 16,
        Timer = 1 << 17,
        NightStarted = 1 << 18,
        NightEnded = 1 << 19,
        NightSubmissionChanged = 1 << 20,
        QuestCompleted = 1 << 21,
        ReturnedToRoom = 1 << 22,
        Disconnected = 1 << 23,
        Health = 1 << 24,
        MorningAttackResult = 1 << 25,
        GuardResponse = 1 << 26,
        NightCardResult = 1 << 27,
        PoliceResult = 1 << 28,
        Restored = 1 << 29,
    }

    /// <summary>대기실 명단이나 다음 게임에 영향을 받지 않는 종료 시점의 공개 결과.</summary>
    public sealed class GameResult
    {
        public uint RoomId { get; }
        public uint? LocalPlayerId { get; }
        public uint Round { get; }
        public IReadOnlyList<uint> WinnerIds { get; }
        public IReadOnlyList<(uint PlayerId, uint Score)> Scores { get; }
        public IReadOnlyList<RoundResult> RoundResults { get; }
        public IReadOnlyList<(uint PlayerId, string Nickname, uint ColorId, uint FaceId, uint HatId, bool IsReady)> Members { get; }
        public bool IsInterrupted => WinnerIds.Count == 0;
        public bool IsSharedWin => WinnerIds.Count > 1;

        internal GameResult(GameState ended)
        {
            RoomId = ended.RoomId.Value;
            LocalPlayerId = ended.LocalPlayerId;
            Round = ended.Round;
            WinnerIds = ended.WinnerIds;
            Scores = ended.Scores;
            RoundResults = ended.RoundResults;
            Members = ended.Members;
        }

        public bool TryGetScore(uint playerId, out uint score) =>
            GameState.TryFindPlayerValue(Scores, playerId, out score);
    }

    /// <summary>정산 시 서버가 공개한 정보만 보관한다. 점수는 해당 라운드까지의 누적값이다.</summary>
    public readonly struct RoundResult
    {
        public uint Round { get; }
        public Team WinnerTeam { get; }
        public IReadOnlyList<(uint PlayerId, QuestType Type, uint BonusScore)> Quests { get; }
        public IReadOnlyList<(uint PlayerId, uint Score)> Scores { get; }

        internal RoundResult(uint round, Team winnerTeam,
            IReadOnlyList<(uint PlayerId, QuestType Type, uint BonusScore)> quests,
            IReadOnlyList<(uint PlayerId, uint Score)> scores)
        {
            Round = round;
            WinnerTeam = winnerTeam;
            Quests = quests;
            Scores = scores;
        }

        public bool TryGetScore(uint playerId, out uint score) =>
            GameState.TryFindPlayerValue(Scores, playerId, out score);

        public bool TryGetQuest(uint playerId, out (QuestType Type, uint BonusScore) quest)
        {
            foreach (var entry in Quests)
                if (entry.PlayerId == playerId)
                {
                    quest = (entry.Type, entry.BonusScore);
                    return true;
                }
            quest = default;
            return false;
        }
    }

    public sealed class NightCardResult
    {
        public uint Round { get; }
        public uint Cycle { get; }
        public IReadOnlyList<(NightEffectType Type, uint TargetPlayerId, uint Amount)> Effects { get; }
        public IReadOnlyList<uint> FaintedPlayerIds { get; }

        internal NightCardResult(NightResultNotification packet)
        {
            Round = packet.round;
            Cycle = packet.cycle;
            Effects = Array.AsReadOnly(packet.effects.Select(effect => (effect.type, effect.targetPlayerId, effect.amount)).ToArray());
            FaintedPlayerIds = Array.AsReadOnly(packet.faintedPlayerIds.ToArray());
        }
    }

    /// <summary>한 시점의 서버 데이터. 이전 상태와 공유하는 목록은 읽기 전용이며 DTO나 Unity 객체를 보관하지 않는다.</summary>
    public sealed class GameState
    {
        public uint? RoomId { get; internal set; }
        public string RoomName { get; internal set; }
        public uint? RoomOwnerId { get; internal set; }
        public uint? LocalPlayerId { get; internal set; }
        public IReadOnlyList<uint> PlayerIds { get; internal set; } = Array.Empty<uint>();
        // 퇴장·접속 종료 기록만 포함한다. HP와 기절 여부는 이 목록에서 유추하지 않는다.
        public IReadOnlyList<(uint PlayerId, EliminateReason Reason)> Eliminations
            { get; internal set; } = Array.Empty<(uint, EliminateReason)>();
        public IReadOnlyList<(uint PlayerId, string Nickname, uint ColorId, uint FaceId, uint HatId, bool IsReady)> Members
            { get; internal set; } = Array.Empty<(uint, string, uint, uint, uint, bool)>();

        public GamePhase Phase { get; internal set; }
        // 0은 서버에서 해당 번호를 받기 전이다. 정산 중에는 끝난 라운드 번호를 유지한다.
        public uint Round { get; internal set; }
        public uint Cycle { get; internal set; }
        public IReadOnlyList<uint> TurnOrder { get; internal set; } = Array.Empty<uint>();
        public uint? TurnPlayerId { get; internal set; }
        public uint TimeLimitSeconds { get; internal set; }
        public double? StartedAt { get; internal set; }
        internal double? TurnPausedAt { get; set; }
        public uint SecondsLeft { get; internal set; }

        // 서버가 절대 마감 시각을 보내지 않으므로 수신 시각 기준으로 표시만 한다.
        public double RemainingSeconds(double now) => StartedAt.HasValue
            ? Math.Max(0, TimeLimitSeconds - Math.Max(0, Math.Min(now, TurnPausedAt ?? now) - StartedAt.Value)) : 0;

        public IReadOnlyList<(uint PlayerId, uint Hp)> Health { get; internal set; } = Array.Empty<(uint, uint)>();
        public bool TryGetHp(uint playerId, out uint hp) => TryFindPlayerValue(Health, playerId, out hp);
        public bool IsFainted(uint playerId) => TryGetHp(playerId, out uint hp) && hp == 0;
        public (uint AttackerId, uint TargetPlayerId, bool Blocked, uint TargetHp)? MorningAttack { get; internal set; }
        public bool HasAttackedThisTurn { get; internal set; }
        internal bool AttackHistoryUnknown { get; set; }
        internal bool CanUseMorningCard(CardId card) =>
            card != CardId.AttackCard || (!HasAttackedThisTurn && !AttackHistoryUnknown);
        internal uint? PendingAttackTargetId { get; set; }
        internal bool AwaitingMorningAttack => PendingAttackTargetId.HasValue || GuardResponseDeadline.HasValue;
        public double? GuardResponseDeadline { get; internal set; }
        public uint GuardSecondsLeft { get; internal set; }
        internal ulong? PendingGuardRequest { get; set; }
        public NightCardResult LastNightCards { get; internal set; }
        /// <summary>본인이 경찰일 때 이번 라운드에 조사한 결과입니다. 직업은 라운드마다 바뀌므로 라운드가 끝나면 비웁니다.</summary>
        public IReadOnlyList<(uint PlayerId, bool IsMafia)> PoliceResults { get; internal set; } = Array.Empty<(uint, bool)>();
        internal bool IsCurrentNightResolved => LastNightCards?.Round == Round && LastNightCards?.Cycle == Cycle;

        public PlayerJob? Job { get; internal set; }
        public IReadOnlyList<uint> MafiaPlayerIds { get; internal set; } = Array.Empty<uint>();
        public (QuestType Type, uint TargetPlayerId)? Quest { get; internal set; }
        public (QuestType Type, uint BonusScore)? CompletedQuest { get; internal set; }
        public bool IsQuestCompleted => CompletedQuest.HasValue;
        public IReadOnlyList<(uint CardInstanceId, CardId CardId)> Hand
            { get; internal set; } = Array.Empty<(uint, CardId)>();
        // 서버가 확정한 빈 손패와 아직 손패를 받지 않은 상태를 구분한다.
        internal bool HasHandSnapshot { get; set; }
        internal bool IsHandSnapshotRejected { get; set; }
        public uint DiscardRequired { get; internal set; }
        // 버리기를 마친 뒤에도 서버가 턴을 넘길 때까지 일반 행동은 잠근다.
        public bool IsEndingTurn { get; internal set; }
        public NightSubmission NightSubmission { get; internal set; }
        internal ulong? PendingRequest { get; set; }
        // 서버 알림에 요청 번호가 없으므로 손패와 사용 결과를 같은 로컬 티켓에 대조한다.
        public (ulong Ticket, uint Round, uint Cycle, uint TurnPlayerId,
            uint CardInstanceId, CardId CardId, uint TargetPlayerId,
            bool HandConfirmed, bool UseConfirmed, bool AttackResolved, double RequestedAt)?
            PendingMorningUse { get; internal set; }
        internal bool HasCurrentMorningUse => PendingMorningUse is { } use && PendingRequest == use.Ticket &&
            IsMyTurn && TurnPlayerId == use.TurnPlayerId && Round == use.Round && Cycle == use.Cycle;
        internal IReadOnlyList<uint> PendingDiscardIds { get; set; }
        public bool IsRequestPending => PendingRequest.HasValue;

        public IReadOnlyList<(uint PlayerId, uint Score)> Scores
            { get; internal set; } = Array.Empty<(uint, uint)>();
        public IReadOnlyList<RoundResult> RoundResults { get; private set; } = Array.Empty<RoundResult>();
        public RoundResult? LastRoundResult => RoundResults.Count == 0 ? null : RoundResults[^1];
        public IReadOnlyList<uint> WinnerIds { get; internal set; } = Array.Empty<uint>();
        public GameResult FinalResult { get; internal set; }

        /// <summary>서버가 아직 알려주지 않은 점수와 확정된 0점을 구분한다.</summary>
        public bool TryGetScore(uint playerId, out uint score) => TryFindPlayerValue(Scores, playerId, out score);

        internal static bool TryFindPlayerValue(IReadOnlyList<(uint PlayerId, uint Value)> entries,
            uint playerId, out uint value)
        {
            foreach (var entry in entries)
                if (entry.PlayerId == playerId)
                {
                    value = entry.Value;
                    return true;
                }
            value = default;
            return false;
        }

        public bool IsPlaying => Phase != GamePhase.Waiting && Phase != GamePhase.Ended;
        public bool IsRoundActive => IsPlaying && Round != 0 && Phase != GamePhase.RoundResult;
        public bool IsLocalParticipant => LocalPlayerId.HasValue && PlayerIds.Contains(LocalPlayerId.Value);
        public bool IsMyTurn => Phase == GamePhase.Morning && LocalPlayerId.HasValue && TurnPlayerId == LocalPlayerId;

        internal GameState Copy() => (GameState)MemberwiseClone();

        internal void RecordRoundResult(Team winnerTeam,
            IReadOnlyList<(uint PlayerId, QuestType Type, uint BonusScore)> quests)
        {
            // 직전 이벤트가 전달한 목록과 점수는 다음 정산에서도 바뀌지 않는다.
            var result = new RoundResult(Round, winnerTeam, quests, Scores);
            RoundResults = Array.AsReadOnly(RoundResults.Append(result).ToArray());
        }

        internal void BeginRound(uint round)
        {
            // 최초 시작과 정산 직후에는 번호보다 먼저 받은 새 손패·퀘스트를 유지한다.
            // 정산 없이 더 높은 번호가 온 경우에만 이전 라운드의 배정도 정리한다.
            if (IsRoundActive) ClearRoundData();
            else ClearTurn();
            Health = Array.Empty<(uint, uint)>();
            LastNightCards = null;
            Round = round;
            Cycle = 0;
            Phase = GamePhase.Preparing;
        }

        internal void ClearTurn()
        {
            TurnPlayerId = null;
            StartedAt = null;
            TurnPausedAt = null;
            TimeLimitSeconds = 0;
            SecondsLeft = 0;
            MorningAttack = null;
            HasAttackedThisTurn = false;
            AttackHistoryUnknown = false;
            PendingAttackTargetId = null;
            GuardResponseDeadline = null;
            GuardSecondsLeft = 0;
            PendingGuardRequest = null;
            IsEndingTurn = false;
            NightSubmission = NightSubmission.None;
            PendingRequest = null;
            PendingMorningUse = null;
            PendingDiscardIds = null;
            DiscardRequired = 0;
        }

        internal void ClearRoundData()
        {
            ClearTurn();
            TurnOrder = Array.Empty<uint>();
            Job = null;
            MafiaPlayerIds = Array.Empty<uint>();
            Quest = null;
            CompletedQuest = null;
            PoliceResults = Array.Empty<(uint, bool)>();
            Hand = Array.Empty<(uint, CardId)>();
            HasHandSnapshot = false;
            IsHandSnapshotRejected = false;
        }
    }
}
