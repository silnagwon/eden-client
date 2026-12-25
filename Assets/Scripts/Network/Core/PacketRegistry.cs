using System;
using System.Collections.Generic;
using System.IO;
using Eden.Network.Protocol;
using MemoryPack;
using static Eden.Network.Protocol.PacketTarget;

namespace Eden.Network
{
    internal static class PacketRegistry
    {
        private delegate IServerPacket Decoder(ReadOnlySpan<byte> body);

        private static readonly Dictionary<Type, Func<IRequest, byte[]>> Encoders = new();
        private static readonly Dictionary<ushort, (PacketTarget Target, Decoder Decode)> Decoders = new();

        // 정적 초기화 후에는 읽기 전용입니다. 구체 타입으로 MemoryPack 코드를 호출합니다.
        static PacketRegistry()
        {
            RegisterRequest<GetAllRoomRequest>(RequestIds.GetAllRoom, OutGame);
            RegisterRequest<CreateRoomRequest>(RequestIds.CreateRoom, OutGame);
            RegisterRequest<JoinRoomRequest>(RequestIds.JoinRoom, OutGame);
            RegisterRequest<ExitRoomRequest>(RequestIds.ExitRoom, OutGame);
            RegisterRequest<RemoveRoomRequest>(RequestIds.RemoveRoom, OutGame);
            RegisterRequest<CustomizeCharacterRoomRequest>(RequestIds.CustomizeCharacter, OutGame);
            RegisterRequest<StartGameRequest>(RequestIds.StartGame, OutGame);
            RegisterRequest<SetNicknameRequest>(RequestIds.SetNickname, OutGame);
            RegisterRequest<ReadyRequest>(RequestIds.Ready, OutGame);
            RegisterRequest<KickRequest>(RequestIds.Kick, OutGame);
            RegisterRequest<HeartbeatRequest>(RequestIds.Heartbeat, OutGame);
            RegisterRequest<ResumeSessionRequest>(RequestIds.ResumeSession, OutGame);
            RegisterRequest<UseCardMorningRequest>(RequestIds.UseCardMorning, InGame);
            RegisterRequest<GuardAttackMorningRequest>(RequestIds.GuardAttackMorning, InGame);
            RegisterRequest<EndTurnRequest>(RequestIds.EndTurn, InGame);
            RegisterRequest<UseCardNightRequest>(RequestIds.UseCardNight, InGame);
            RegisterRequest<UseNoCardNightRequest>(RequestIds.UseNoCardNight, InGame);
            RegisterRequest<DiscardCardRequest>(RequestIds.DiscardCard, InGame);
            RegisterRequest<UsePoliceActiveRequest>(RequestIds.UsePoliceActive, InGame);
            RegisterRequest<ChatRequest>(RequestIds.Chat, InGame);
            RegisterRequest<SynchronizeStateRequest>(RequestIds.SynchronizeState, InGame);

            RegisterServerPacket<GetAllRoomResponse>(ResponseIds.GetAllRoom, OutGame);
            RegisterServerPacket<CreateRoomResponse>(ResponseIds.CreateRoom, OutGame);
            RegisterServerPacket<JoinRoomResponse>(ResponseIds.JoinRoom, OutGame);
            RegisterServerPacket<ExitRoomResponse>(ResponseIds.ExitRoom, OutGame);
            RegisterServerPacket<RemoveRoomResponse>(ResponseIds.RemoveRoom, OutGame);
            RegisterServerPacket<CustomizeCharacterResponse>(ResponseIds.CustomizeCharacter, OutGame);
            RegisterServerPacket<StartGameResponse>(ResponseIds.StartGame, OutGame);
            RegisterServerPacket<SetNicknameResponse>(ResponseIds.SetNickname, OutGame);
            RegisterServerPacket<ReadyResponse>(ResponseIds.Ready, OutGame);
            RegisterServerPacket<KickResponse>(ResponseIds.Kick, OutGame);
            RegisterServerPacket<HeartbeatResponse>(ResponseIds.Heartbeat, OutGame);
            RegisterServerPacket<ResumeSessionResponse>(ResponseIds.ResumeSession, OutGame);
            RegisterServerPacket<SynchronizeStateResponse>(ResponseIds.SynchronizeState, InGame);
            RegisterServerPacket<RoomStateNotification>(ResponseIds.RoomState, OutGame);
            RegisterServerPacket<KickedNotification>(ResponseIds.Kicked, OutGame);
            RegisterServerPacket<RoomRemovedNotification>(ResponseIds.RoomRemoved, OutGame);
            RegisterServerPacket<GameStartedNotification>(ResponseIds.GameStarted, InGame);
            RegisterServerPacket<PlayerEliminatedNotification>(ResponseIds.PlayerEliminated, InGame);
            RegisterServerPacket<GameEndedNotification>(ResponseIds.GameEnded, InGame);
            RegisterServerPacket<ChatNotification>(ResponseIds.Chat, InGame);
            RegisterServerPacket<QuestAssignedNotification>(ResponseIds.QuestAssigned, InGame);
            RegisterServerPacket<QuestCompletedNotification>(ResponseIds.QuestCompleted, InGame);
            RegisterServerPacket<RoundResultNotification>(ResponseIds.RoundResult, InGame);
            RegisterServerPacket<JobAssignedNotification>(ResponseIds.JobAssigned, InGame);
            RegisterServerPacket<HandUpdatedNotification>(ResponseIds.HandUpdated, InGame);
            RegisterServerPacket<DiscardRequiredNotification>(ResponseIds.DiscardRequired, InGame);
            RegisterServerPacket<NightStartedNotification>(ResponseIds.NightStarted, InGame);
            RegisterServerPacket<MorningStartedNotification>(ResponseIds.MorningStarted, InGame);
            RegisterServerPacket<TurnStartedNotification>(ResponseIds.TurnStarted, InGame);
            RegisterServerPacket<AttackGuardGuideNotification>(ResponseIds.AttackGuardGuide, InGame);
            RegisterServerPacket<MorningCardUsedNotification>(ResponseIds.MorningCardUsed, InGame);
            RegisterServerPacket<MorningAttackResultNotification>(ResponseIds.MorningAttackResult, InGame);
            RegisterServerPacket<NightResultNotification>(ResponseIds.NightResult, InGame);
            RegisterServerPacket<PoliceResultNotification>(ResponseIds.PoliceResult, InGame);
            RegisterServerPacket<RoundStartedNotification>(ResponseIds.RoundStarted, InGame);
        }

        private static void RegisterRequest<T>(RequestIds id, PacketTarget target) where T : class, IRequest
        {
            Encoders.Add(typeof(T), request =>
            {
                byte[] body = MemoryPackSerializer.Serialize((T)request);
                if (body.Length > PacketHeader.MaxFrameSize - PacketHeader.Size)
                    throw new InvalidDataException("서버의 최대 패킷 크기를 초과했습니다.");

                var frame = new byte[PacketHeader.Size + body.Length];
                PacketHeader.Write(frame, (ushort)id, target);
                body.CopyTo(frame, PacketHeader.Size);
                return frame;
            });
        }

        private static void RegisterServerPacket<T>(ResponseIds id, PacketTarget target)
            where T : class, IServerPacket
        {
            Decoders.Add((ushort)id, (target, Unpack<T>));
        }

        internal static byte[] Serialize(IRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            if (!Encoders.TryGetValue(request.GetType(), out var encode))
                throw new ArgumentException("등록되지 않은 요청입니다.", nameof(request));
            return encode(request);
        }

        internal static IServerPacket Deserialize(ReadOnlySpan<byte> frame)
        {
            var (id, target) = PacketHeader.Read(frame);
            if (!Decoders.TryGetValue(id, out var entry) || entry.Target != target)
                throw new InvalidDataException($"잘못된 수신 패킷 (target={target}, id={id})");
            return entry.Decode(frame.Slice(PacketHeader.Size));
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
