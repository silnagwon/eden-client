using System;
using System.Buffers.Binary;
using System.IO;
using Eden.Network.Protocol;
using MemoryPack;
using static Eden.Network.Protocol.PacketTarget;

namespace Eden.Network
{
    // 서버 PacketHeader, PacketRegistry 및 DtoIds와 동일한 양방향 프레임 규격.
    internal static class PacketCodec
    {
        internal const int HeaderSize = 5;
        internal const int MaxFrameSize = 8192;

        internal static byte[] Encode(IRequest request)
        {
            return request switch
            {
                GetAllRoomRequest value => Pack(value, 1001, OutGame),
                CreateRoomRequest value => Pack(value, 1002, OutGame),
                JoinRoomRequest value => Pack(value, 1003, OutGame),
                ExitRoomRequest value => Pack(value, 1004, OutGame),
                RemoveRoomRequest value => Pack(value, 1005, OutGame),
                CustomizeCharacterRoomRequest value => Pack(value, 1006, OutGame),
                StartGameRequest value => Pack(value, 1007, OutGame),
                SetNicknameRequest value => Pack(value, 1008, OutGame),
                ReadyRequest value => Pack(value, 1009, OutGame),
                KickRequest value => Pack(value, 1010, OutGame),
                HeartbeatRequest value => Pack(value, 1011, OutGame),
                UseCardMorningRequest value => Pack(value, 1101, InGame),
                GuardAttackMorningRequest value => Pack(value, 1102, InGame),
                EndTurnRequest value => Pack(value, 1103, InGame),
                UseCardNightRequest value => Pack(value, 1104, InGame),
                UseNoCardNightRequest value => Pack(value, 1105, InGame),
                DiscardCardRequest value => Pack(value, 1106, InGame),
                UsePoliceActiveRequest value => Pack(value, 1107, InGame),
                ChatRequest value => Pack(value, 1108, InGame),
                SynchronizeStateRequest value => Pack(value, 1109, InGame),
                null => throw new ArgumentNullException(nameof(request)),
                _ => throw new ArgumentException("등록되지 않은 요청입니다.", nameof(request))
            };
        }

        private static byte[] Pack<T>(T request, ushort id, PacketTarget target) where T : class, IRequest
        {
            byte[] body = MemoryPackSerializer.Serialize(request);
            if (body.Length > MaxFrameSize - HeaderSize)
                throw new InvalidDataException("서버의 최대 패킷 크기를 초과했습니다.");

            var frame = new byte[HeaderSize + body.Length];
            BinaryPrimitives.WriteUInt16LittleEndian(frame, (ushort)frame.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(2), id);
            frame[4] = (byte)target;
            body.CopyTo(frame, HeaderSize);
            return frame;
        }

        internal static int ReadSize(ReadOnlySpan<byte> header)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(header);
            if (size < HeaderSize || size > MaxFrameSize)
                throw new InvalidDataException($"잘못된 패킷 크기 ({size})");
            return size;
        }

        internal static IServerPacket Decode(ReadOnlySpan<byte> frame)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(2));
            var target = (PacketTarget)frame[4];
            var body = frame.Slice(HeaderSize);
            return (target, id) switch
            {
                (OutGame, 2001) => Unpack<GetAllRoomResponse>(body),
                (OutGame, 2002) => Unpack<CreateRoomResponse>(body),
                (OutGame, 2003) => Unpack<JoinRoomResponse>(body),
                (OutGame, 2004) => Unpack<ExitRoomResponse>(body),
                (OutGame, 2005) => Unpack<RemoveRoomResponse>(body),
                (OutGame, 2006) => Unpack<CustomizeCharacterResponse>(body),
                (OutGame, 2007) => Unpack<StartGameResponse>(body),
                (OutGame, 2008) => Unpack<SetNicknameResponse>(body),
                (OutGame, 2009) => Unpack<ReadyResponse>(body),
                (OutGame, 2010) => Unpack<KickResponse>(body),
                (OutGame, 2011) => Unpack<HeartbeatResponse>(body),
                (OutGame, 3001) => Unpack<RoomStateNotification>(body),
                (OutGame, 3002) => Unpack<KickedNotification>(body),
                (OutGame, 3003) => Unpack<RoomRemovedNotification>(body),
                (InGame, 3109) => Unpack<HandUpdatedNotification>(body),
                (InGame, 3110) => Unpack<DiscardRequiredNotification>(body),
                (InGame, 3111) => Unpack<NightStartedNotification>(body),
                (InGame, 3112) => Unpack<MorningStartedNotification>(body),
                (InGame, 3113) => Unpack<TurnStartedNotification>(body),
                (InGame, 3101) => Unpack<GameStartedNotification>(body),
                (InGame, 3102) => Unpack<PlayerEliminatedNotification>(body),
                (InGame, 3103) => Unpack<GameEndedNotification>(body),
                (InGame, 3104) => Unpack<ChatNotification>(body),
                (InGame, 3105) => Unpack<QuestAssignedNotification>(body),
                (InGame, 3106) => Unpack<QuestCompletedNotification>(body),
                (InGame, 3107) => Unpack<RoundResultNotification>(body),
                (InGame, 3108) => Unpack<JobAssignedNotification>(body),
                _ => throw new InvalidDataException($"잘못된 수신 패킷 (target={target}, id={id})")
            };
        }

        private static T Unpack<T>(ReadOnlySpan<byte> body) where T : class, IServerPacket
        {
            T packet = null;
            int consumed = MemoryPackSerializer.Deserialize(body, ref packet);
            if (packet == null || consumed != body.Length)
                throw new InvalidDataException($"잘못된 {typeof(T).Name} 본문입니다.");
            return packet;
        }
    }
}
