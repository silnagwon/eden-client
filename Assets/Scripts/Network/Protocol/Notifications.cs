using MemoryPack;

// 서버 DTO와 필드 순서와 자료형을 동일하게 유지합니다.
namespace Eden.Network.Protocol
{
    [MemoryPackable]
    public sealed partial class ChatNotification : IServerPacket
    {
        public ChatChannel channel;
        public uint playerId;
        public string nickname;
        public string message;
    }

    [MemoryPackable]
    public sealed partial class DiscardRequiredNotification : IServerPacket
    {
        public uint count;
    }

    [MemoryPackable]
    public sealed partial class GameEndedNotification : IServerPacket
    {
        public uint roomId;
        public uint[] winnerIds;
        public PlayerScore[] scores;
    }

    [MemoryPackable]
    public sealed partial class GameStartedNotification : IServerPacket
    {
        public uint roomId;
        public uint[] playerIds;
    }

    [MemoryPackable]
    public sealed partial class HandUpdatedNotification : IServerPacket
    {
        public HandCard[] cards;
    }

    [MemoryPackable]
    public sealed partial class HandCard
    {
        public uint cardInstanceId;
        public CardId cardId;
    }

    [MemoryPackable]
    public sealed partial class JobAssignedNotification : IServerPacket
    {
        public uint round;
        public PlayerJob job;
        public uint[] mafiaPlayerIds;
    }

    [MemoryPackable]
    public sealed partial class KickedNotification : IServerPacket
    {
        public uint roomId;
    }

    [MemoryPackable]
    public sealed partial class MorningStartedNotification : IServerPacket
    {
        public uint round;
        public uint cycle;
        public uint[] turnOrder;
    }

    [MemoryPackable]
    public sealed partial class NightStartedNotification : IServerPacket
    {
        public uint round;
        public uint cycle;
        public uint timeLimitSeconds;
    }

    [MemoryPackable]
    public sealed partial class PlayerEliminatedNotification : IServerPacket
    {
        public uint playerId;
        public EliminateReason reason;
    }

    [MemoryPackable]
    public sealed partial class QuestAssignedNotification : IServerPacket
    {
        public QuestType questType;
        public uint targetPlayerId;
    }

    [MemoryPackable]
    public sealed partial class QuestCompletedNotification : IServerPacket
    {
        public QuestType questType;
        public uint bonusScore;
    }

    [MemoryPackable]
    public sealed partial class RoomRemovedNotification : IServerPacket
    {
        public uint roomId;
    }

    [MemoryPackable]
    public sealed partial class RoomStateNotification : IServerPacket
    {
        public uint roomId;
        public string roomName;
        public uint ownerId;
        public uint maxPlayers;
        public SpecialRole specialRole;
        public bool hasPassword;
        public bool isPlaying;
        public RoomMemberInfo[] members;
    }

    [MemoryPackable]
    public sealed partial class RoomMemberInfo
    {
        public uint playerId;
        public string nickname;
        public uint colorId; // 목도리 색. 0은 미설정
        public uint faceId; // 0은 미설정
        public bool isReady;
        public uint hatId; // 0은 모자 없음
    }

    [MemoryPackable]
    public sealed partial class RoundResultNotification : IServerPacket
    {
        public Team winnerTeam;
        public QuestResult[] quests;
        public PlayerScore[] scores;
    }

    [MemoryPackable]
    public sealed partial class QuestResult
    {
        public uint playerId;
        public QuestType questType;
        public uint bonusScore;
    }

    [MemoryPackable]
    public sealed partial class PlayerScore
    {
        public uint playerId;
        public uint score;
    }

    [MemoryPackable]
    public sealed partial class TurnStartedNotification : IServerPacket
    {
        public uint playerId;
        public uint timeLimitSeconds;
    }

    // 공격 대상에게 방어할 수 있음을 알립니다.
    [MemoryPackable]
    public sealed partial class AttackGuardGuideNotification : IServerPacket { }

    [MemoryPackable]
    public sealed partial class MorningCardUsedNotification : IServerPacket
    {
        public uint playerId;
        public CardId cardId;
        public uint targetPlayerId; // 대상이 없는 카드는 0
        public uint targetHp; // 대상이 없는 카드는 0
    }

    [MemoryPackable]
    public sealed partial class MorningAttackResultNotification : IServerPacket
    {
        public uint attackerId;
        public uint targetPlayerId;
        public bool blocked;
        public uint targetHp; // 0이면 기절
    }

    [MemoryPackable]
    public sealed partial class NightResultNotification : IServerPacket
    {
        public uint round;
        public uint cycle;
        public NightEffect[] effects;
        public uint[] faintedPlayerIds;
        public PlayerHp[] hps;
    }

    [MemoryPackable]
    public sealed partial class NightEffect
    {
        public NightEffectType type;
        public uint targetPlayerId;
        public uint amount; // 공격과 회복 외에는 0
    }

    [MemoryPackable]
    public sealed partial class PlayerHp
    {
        public uint playerId;
        public uint hp; // 0이면 기절
    }

    [MemoryPackable]
    public sealed partial class PoliceResultNotification : IServerPacket
    {
        public uint targetPlayerId;
        public bool isMafia;
    }

    [MemoryPackable]
    public sealed partial class RoundStartedNotification : IServerPacket
    {
        public uint round;
        public PlayerHp[] hps;
    }
}
