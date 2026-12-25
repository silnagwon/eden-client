using MemoryPack;

// 서버 DTO와 필드 순서와 자료형을 동일하게 유지합니다.
namespace Eden.Network.Protocol
{
    [MemoryPackable]
    public sealed partial class HeartbeatRequest : IRequest { }

    // 최초 접속 시 null, 복귀 시 서버가 발급한 메모리 전용 티켓.
    [MemoryPackable]
    public sealed partial class ResumeSessionRequest : IRequest
    {
        public byte[] ticket;
    }

    [MemoryPackable]
    public sealed partial class ChatRequest : IRequest
    {
        public string message;
    }

    [MemoryPackable]
    public sealed partial class CreateRoomRequest : IRequest
    {
        public string roomName;
        public uint maxPlayers;
        public SpecialRole specialRole;
        public string password;
    }

    [MemoryPackable]
    public sealed partial class SpecialRole
    {
        public uint mafiaCount;
        public uint policeCount;
        public uint doctorCount;
    }

    [MemoryPackable]
    public sealed partial class CustomizeCharacterRoomRequest : IRequest
    {
        public uint colorId; // 목도리 색 1~12
        public uint faceId; // 1~12
        public uint hatId; // 1~12, 0은 모자 없음
    }

    [MemoryPackable]
    public sealed partial class DiscardCardRequest : IRequest
    {
        public uint[] cardInstanceIds;
    }

    [MemoryPackable]
    public sealed partial class EndTurnRequest : IRequest { }

    [MemoryPackable]
    public sealed partial class ExitRoomRequest : IRequest
    {
        public uint roomId;
    }

    [MemoryPackable]
    public sealed partial class GetAllRoomRequest : IRequest { }

    [MemoryPackable]
    public sealed partial class GuardAttackMorningRequest : IRequest
    {
        public bool useDefense;
        public uint? cardInstanceId;
    }

    [MemoryPackable]
    public sealed partial class JoinRoomRequest : IRequest
    {
        public uint roomId;
        public string password;
    }

    [MemoryPackable]
    public sealed partial class KickRequest : IRequest
    {
        public uint targetPlayerId;
    }

    [MemoryPackable]
    public sealed partial class ReadyRequest : IRequest
    {
        public bool isReady;
    }

    [MemoryPackable]
    public sealed partial class RemoveRoomRequest : IRequest
    {
        public uint roomId;
    }

    [MemoryPackable]
    public sealed partial class SetNicknameRequest : IRequest
    {
        public string nickname;
    }

    [MemoryPackable]
    public sealed partial class StartGameRequest : IRequest
    {
        public uint roomId;
    }

    [MemoryPackable]
    public sealed partial class SynchronizeStateRequest : IRequest
    {
        public uint lastStateVersion;
    }

    [MemoryPackable]
    public sealed partial class UseCardMorningRequest : IRequest
    {
        public CardUseData[] cardDatas;
    }

    [MemoryPackable]
    public sealed partial class UseCardNightRequest : IRequest
    {
        public CardUseData[] cardDatas;
    }

    [MemoryPackable]
    public sealed partial class CardUseData
    {
        public uint cardInstanceId;
        public uint targetPlayerId; // 대상이 없는 카드(방어, 보급)는 0
    }

    [MemoryPackable]
    public sealed partial class UseNoCardNightRequest : IRequest { }

    [MemoryPackable]
    public sealed partial class UsePoliceActiveRequest : IRequest
    {
        public uint discardCardInstanceId;
        public uint targetPlayerId;
    }
}
