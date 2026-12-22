using MemoryPack;

// 서버 DTO와 필드 순서와 자료형을 동일하게 유지합니다.
namespace Eden.Network.Protocol
{
    [MemoryPackable]
    public sealed partial class HeartbeatResponse : IServerPacket { }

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
}
