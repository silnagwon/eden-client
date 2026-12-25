using MemoryPack;

// 서버 DTO와 필드 순서와 자료형을 동일하게 유지합니다.
namespace Eden.Network.Protocol
{
    [MemoryPackable]
    public sealed partial class HeartbeatResponse : IServerPacket { }

    [MemoryPackable]
    public sealed partial class ResumeSessionResponse : IServerPacket
    {
        public Result result;
        public uint playerId;
        public uint roomId;
        public byte[] ticket;
    }

    [MemoryPackable]
    public sealed partial class CreateRoomResponse : IServerPacket
    {
        public Result result;
        public uint roomId;
    }

    [MemoryPackable]
    public sealed partial class CustomizeCharacterResponse : IServerPacket
    {
        public Result result;
    }

    [MemoryPackable]
    public sealed partial class ExitRoomResponse : IServerPacket
    {
        public Result result;
    }

    [MemoryPackable]
    public sealed partial class GetAllRoomResponse : IServerPacket
    {
        public RoomSummary[] rooms;
        public bool isLast;
    }

    [MemoryPackable]
    public sealed partial class RoomSummary
    {
        public uint roomId;
        public string roomName;
        public string ownerNickname;
        public uint memberCount;
        public uint maxPlayers;
        public bool hasPassword;
        public bool isPlaying;
    }

    [MemoryPackable]
    public sealed partial class JoinRoomResponse : IServerPacket
    {
        public Result result;
        public uint roomId;
    }

    [MemoryPackable]
    public sealed partial class KickResponse : IServerPacket
    {
        public Result result;
    }

    [MemoryPackable]
    public sealed partial class ReadyResponse : IServerPacket
    {
        public Result result;
    }

    [MemoryPackable]
    public sealed partial class RemoveRoomResponse : IServerPacket
    {
        public Result result;
    }

    [MemoryPackable]
    public sealed partial class SetNicknameResponse : IServerPacket
    {
        public Result result;
        public uint playerId;
    }

    [MemoryPackable]
    public sealed partial class StartGameResponse : IServerPacket
    {
        public Result result;
    }

    // 변경분이 아닌 현재 상태 전체입니다. 기존 게임 상태를 이 값으로 교체합니다.
    [MemoryPackable]
    public sealed partial class SynchronizeStateResponse : IServerPacket
    {
        public Result result;
        public SyncGameState game; // 게임 중이 아니면 null
    }

    [MemoryPackable]
    public sealed partial class SyncGameState // 서버의 GameState. Eden.Game.GameState와 구분합니다.
    {
        public uint round;
        public uint cycle;
        public SyncGamePhase phase;
        public uint secondsLeft; // 아침이면 현재 턴, 밤이면 밤의 남은 시간
        public uint turnPlayerId; // 아침이 아니면 0
        public uint[] turnOrder;
        public PendingAttackState pendingAttack; // 방어를 기다리는 공격이 없으면 null
        public PlayerHp[] hps;
        public PlayerScore[] scores;
        public MyState me; // 참가자가 아니면 null
    }

    [MemoryPackable]
    public sealed partial class PendingAttackState
    {
        public uint attackerId;
        public uint targetPlayerId;
        public uint secondsLeft;
    }

    [MemoryPackable]
    public sealed partial class MyState
    {
        public PlayerJob job;
        public uint[] mafiaPlayerIds;
        public HandCard[] cards;
        public uint discardCount; // 버리기를 요구받은 상태가 아니면 0
        public bool nightSubmitted;
        public QuestType questType;
        public uint questTargetPlayerId; // 대상이 없으면 0
        public bool questCompleted;
        public uint questBonusScore;
    }
}
