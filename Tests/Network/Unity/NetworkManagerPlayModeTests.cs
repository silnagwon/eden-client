#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network;
using Eden.Network.Protocol;
using Eden.Room;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

public sealed class NetworkManagerPlayModeTests
{
    private NetworkManager _client;

    [SetUp]
    public void SetUp()
    {
        _client = new GameObject("Network test").AddComponent<NetworkManager>();
    }

    [TearDown]
    public void TearDown() => UnityEngine.Object.DestroyImmediate(_client.gameObject);

    private static IEnumerator WaitFor(Func<bool> ready)
    {
        float end = Time.realtimeSinceStartup + 10f;
        while (!ready())
        {
            Assert.Less(Time.realtimeSinceStartup, end, "네트워크 대기 시간 초과");
            yield return null;
        }
    }

    private static IEnumerator Complete(Task task)
    {
        yield return WaitFor(() => task.IsCompleted);
        task.GetAwaiter().GetResult();
    }

    [UnityTest]
    public IEnumerator DispatchBeforeEofAndReconnectWithoutSubscribers()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            int mainThread = Thread.CurrentThread.ManagedThreadId;
            var calls = new List<string>();
            var threads = new List<int>();
            Exception error = null;
            void Receive(HeartbeatResponse response)
            {
                threads.Add(Thread.CurrentThread.ManagedThreadId);
                calls.Add("packet");
            }
            _client.Register<HeartbeatResponse>(Receive);
            _client.Register<HeartbeatResponse>(Receive);
            _client.Disconnected += reason =>
            {
                error = reason;
                calls.Add("eof");
            };

            // 2011, OutGame, 필드 없는 MemoryPack 응답
            byte[] response = { 6, 0, 219, 7, 1, 0 };
            for (int i = 0; i < 2; i++)
            {
                yield return Complete(_client.ConnectAsync("127.0.0.1", port));
                using (var peer = listener.AcceptTcpClient())
                    peer.GetStream().Write(response, 0, response.Length);
                yield return WaitFor(() => calls.Count >= 2 + i);
                Assert.IsNull(error);
                Assert.IsFalse(_client.IsConnected);
                _client.Unregister<HeartbeatResponse>(Receive);
            }
            CollectionAssert.AreEqual(new[] { "packet", "eof", "eof" }, calls);
            CollectionAssert.AreEqual(new[] { mainThread }, threads);
            Assert.IsTrue(_client.TryDequeue(out var last));
            Assert.IsInstanceOf<HeartbeatResponse>(last);
            Assert.IsFalse(_client.TryDequeue(out _));
        }
        finally { listener.Stop(); }
    }

    [UnityTest]
    public IEnumerator FrameBudgetAndLegacyEvent()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            int typed = 0, legacy = 0, firstFrame = -1, lastFrame = -1;
            bool disconnected = false;
            _client.Register<HeartbeatResponse>(_ =>
            {
                if (typed++ == 0) firstFrame = Time.frameCount;
                lastFrame = Time.frameCount;
            });
            _client.PacketReceived += _ => legacy++;
            _client.Disconnected += _ => disconnected = true;
            yield return Complete(_client.ConnectAsync("127.0.0.1", port));
            using (var peer = listener.AcceptTcpClient())
            {
                byte[] response = { 6, 0, 219, 7, 1, 0 };
                var frames = new byte[65 * response.Length];
                for (int i = 0; i < frames.Length; i += response.Length)
                    response.CopyTo(frames, i);
                peer.GetStream().Write(frames, 0, frames.Length);
            }
            yield return WaitFor(() => disconnected);
            Assert.AreEqual(65, typed);
            Assert.AreEqual(65, legacy);
            Assert.Greater(lastFrame, firstFrame);
        }
        finally { listener.Stop(); }
    }

    [UnityTest]
    public IEnumerator DisconnectStopsCurrentPacket()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int calls = 0;
            void Stop(HeartbeatResponse _) { calls++; _client.Disconnect(); }
            _client.Register<HeartbeatResponse>(Stop);
            _client.Register<HeartbeatResponse>(_ => calls++);
            _client.PacketReceived += _ => calls++;
            yield return Complete(_client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port));
            using var peer = listener.AcceptTcpClient();
            peer.GetStream().Write(new byte[] { 6, 0, 219, 7, 1, 0 }, 0, 6);
            yield return WaitFor(() => calls > 0);
            Assert.AreEqual(1, calls);
            Assert.IsFalse(_client.IsConnected);
        }
        finally { listener.Stop(); }
    }

    private static byte[] Nicknames(int first, int count)
    {
        // SetNicknameResponse, Result.Ok, playerId 순으로 전달 순서를 구별한다.
        var frames = new byte[11 * count];
        for (int i = 0; i < count; i++)
        {
            int id = first + i;
            new byte[] { 11, 0, 216, 7, 1, 2, 0, (byte)id, (byte)(id >> 8), 0, 0 }.CopyTo(frames, i * 11);
        }
        return frames;
    }

    [UnityTest]
    public IEnumerator PendingPacketsRespectFrameBudgetAndEof()
    {
        var handler = _client.gameObject.AddComponent<GamePacketHandler>();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            bool closed = false;
            _client.Disconnected += _ => closed = true;
            yield return Complete(_client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port));
            using (var peer = listener.AcceptTcpClient())
            {
                var frames = Nicknames(0, 130);
                peer.GetStream().Write(frames, 0, frames.Length);
            }
            yield return WaitFor(() => closed);
            var receiver = new Receiver();
            handler.Attach(receiver);
            Assert.AreEqual(64, receiver.Ids.Count);
            handler.Detach(receiver);
            handler.Attach(receiver);
            Assert.AreEqual(64, receiver.Ids.Count);
            Assert.IsFalse(receiver.Closed);
            yield return WaitFor(() => receiver.Closed);
            Assert.AreEqual(130, receiver.Ids.Count);
            for (int i = 0; i < 130; i++) Assert.AreEqual(i, receiver.Ids[i]);
        }
        finally { listener.Stop(); }
    }

    [UnityTest]
    public IEnumerator PendingOverflowResetsSession()
    {
        var handler = _client.gameObject.AddComponent<GamePacketHandler>();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int dispatched = 0, closed = 0;
            Exception error = null;
            _client.PacketReceived += _ => dispatched++;
            _client.Disconnected += reason => { closed++; error = reason; };
            yield return Complete(_client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port));
            using var peer = listener.AcceptTcpClient();
            // 수신 큐가 먼저 넘치지 않도록 나누어 보낸다.
            for (int i = 0; i < 256; i += 64)
            {
                var frames = Nicknames(i, 64);
                peer.GetStream().Write(frames, 0, frames.Length);
                yield return WaitFor(() => dispatched == i + 64);
            }
            Assert.IsTrue(_client.IsConnected);
            peer.GetStream().Write(Nicknames(256, 1), 0, 11);
            yield return WaitFor(() => closed > 0);
            Assert.IsInstanceOf<IOException>(error);
            Assert.IsFalse(_client.IsConnected);
            Assert.AreEqual(256, dispatched);
            var receiver = new Receiver();
            handler.Attach(receiver);
            Assert.AreEqual(0, receiver.Ids.Count);
            Assert.IsTrue(receiver.Closed);
            Assert.AreEqual(1, closed);
        }
        finally { listener.Stop(); }
    }

    private sealed class Receiver : IGamePacketReceiver
    {
        internal readonly List<uint> Ids = new();
        internal bool Closed;
        public void Receive(SetNicknameResponse packet) => Ids.Add(packet.playerId);
        internal uint RestoredPlayer;
        internal SyncGameState Snapshot;
        internal PlayerJob? Job;
        internal HandCard[] Hand;
        public void Restore(uint playerId, RoomStateNotification room, SyncGameState game)
        {
            RestoredPlayer = playerId;
            Snapshot = game;
        }
        public void OnDisconnected() => Closed = true;
        public void Receive(RoomStateNotification packet) { }
        public void Receive(ExitRoomResponse packet) { }
        public void Receive(RemoveRoomResponse packet) { }
        public void Receive(KickedNotification packet) { }
        public void Receive(RoomRemovedNotification packet) { }
        public void Receive(GameStartedNotification packet) { }
        public void Receive(RoundStartedNotification packet) { }
        public void Receive(JobAssignedNotification packet) => Job = packet.job;
        public void Receive(QuestAssignedNotification packet) { }
        public void Receive(QuestCompletedNotification packet) { }
        public void Receive(HandUpdatedNotification packet) => Hand = packet.cards;
        public void Receive(SynchronizeStateResponse packet) { }
        public void Receive(DiscardRequiredNotification packet) { }
        public void Receive(MorningStartedNotification packet) { }
        public void Receive(TurnStartedNotification packet) { }
        public void Receive(NightStartedNotification packet) { }
        public void Receive(MorningCardUsedNotification packet) { }
        public void Receive(AttackGuardGuideNotification packet) { }
        public void Receive(MorningAttackResultNotification packet) { }
        public void Receive(NightResultNotification packet) { }
        public void Receive(PoliceResultNotification packet) { }
        public void Receive(PlayerEliminatedNotification packet) { }
        public void Receive(RoundResultNotification packet) { }
        public void Receive(GameEndedNotification packet) { }
    }

    [UnityTest]
    public IEnumerator RoomDeadlineIncludesQueuedWrites()
    {
        var root = _client.gameObject;
        root.SetActive(false);
        var room = root.AddComponent<RoomClient>();
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(RoomClient).GetField("_network", fields).SetValue(room, _client);
        typeof(RoomClient).GetField("_responseTimeout", fields).SetValue(room, 1f);
        root.SetActive(true);
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Server.ReceiveBufferSize = 4096;
        listener.Start();
        try
        {
            yield return Complete(_client.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port));
            using var peer = listener.AcceptTcpClient();
            var request = new ChatRequest { message = new string('x', 7000) };
            Task write = null;
            for (int i = 0; i < 32; i++)
            {
                for (int j = 0; j < 64; j++) write = _client.SendAsync(request);
                yield return new WaitForSecondsRealtime(0.1f);
                if (!write.IsCompleted) break;
            }
            Assert.IsFalse(write.IsCompleted, "송신 정체 재현 실패");
            var rooms = room.GetRoomsAsync();
            yield return WaitFor(() => rooms.IsCompleted);
            Assert.IsInstanceOf<TimeoutException>(rooms.Exception?.InnerException);
            Assert.IsFalse(_client.IsConnected);
            Assert.IsTrue(write.IsCanceled);
        }
        finally { listener.Stop(); }
    }

    private RoomClient CreateClient(int port)
    {
        var root = _client.gameObject;
        root.SetActive(false);
        var room = root.AddComponent<RoomClient>();
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(RoomClient).GetField("_network", fields).SetValue(room, _client);
        var server = ScriptableObject.CreateInstance<ServerConfig>(); // 기본 주소는 127.0.0.1
        typeof(ServerConfig).GetField("_port", fields).SetValue(server, port);
        typeof(NetworkManager).GetField("_server", fields).SetValue(_client, server);
        root.SetActive(true);
        return room;
    }

    private static void Reply<T>(TcpClient peer, ResponseIds id, T packet)
    {
        byte[] payload = MemoryPack.MemoryPackSerializer.Serialize(packet);
        int size = payload.Length + 5;
        byte[] frame = new byte[size];
        frame[0] = (byte)size;
        frame[1] = (byte)(size >> 8);
        frame[2] = (byte)id;
        frame[3] = (byte)((int)id >> 8);
        frame[4] = id == ResponseIds.SynchronizeState ? (byte)PacketTarget.InGame : (byte)PacketTarget.OutGame;
        payload.CopyTo(frame, 5);
        peer.GetStream().Write(frame, 0, size);
    }

    private static IEnumerator Expect(TcpClient peer, RequestIds id)
    {
        yield return WaitFor(() => peer.Available >= 5);
        var header = new byte[5];
        var stream = peer.GetStream();
        for (int i = 0; i < header.Length; i++) header[i] = (byte)stream.ReadByte();
        Assert.AreEqual((int)id, header[2] + 256 * header[3]);
        int remaining = header[0] + 256 * header[1] - 5;
        yield return WaitFor(() => peer.Available >= remaining);
        while (remaining-- > 0) stream.ReadByte();
    }

    [UnityTest]
    public IEnumerator RetryQueryWithoutOldPagesAndCancelBackoff()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var room = CreateClient(((IPEndPoint)listener.LocalEndpoint).Port);
            var opened = new ResumeSessionResponse { result = Result.Ok, playerId = 42, ticket = new byte[32] };
            var query = room.GetRoomsAsync();
            yield return WaitFor(listener.Pending);
            using (var first = listener.AcceptTcpClient())
            {
                yield return Expect(first, RequestIds.ResumeSession);
                Reply(first, ResponseIds.ResumeSession, opened);
                yield return Expect(first, RequestIds.GetAllRoom);
                Reply(first, ResponseIds.GetAllRoom, new GetAllRoomResponse
                {
                    rooms = new[] { new RoomSummary { roomId = 1 } }, isLast = false
                });
            }
            yield return WaitFor(() => _client.IsReconnecting);
            Assert.IsFalse(_client.IsConnected);
            Assert.Throws<InvalidOperationException>(() => { _client.SendAsync(new EndTurnRequest()); });
            yield return WaitFor(listener.Pending);
            using (var second = listener.AcceptTcpClient())
            {
                yield return Expect(second, RequestIds.ResumeSession);
                Reply(second, ResponseIds.ResumeSession, opened);
                yield return Expect(second, RequestIds.GetAllRoom);
                Reply(second, ResponseIds.GetAllRoom, new GetAllRoomResponse
                {
                    rooms = new[] { new RoomSummary { roomId = 2 } }, isLast = true
                });
                yield return Complete(query);
                Assert.AreEqual(1, query.Result.Count);
                Assert.AreEqual(2u, query.Result[0].roomId);
            }
            yield return WaitFor(() => _client.IsReconnecting);
            _client.Disconnect();
            yield return new WaitForSecondsRealtime(1.2f);
            Assert.IsFalse(listener.Pending());
            Assert.IsFalse(_client.IsReconnecting);
        }
        finally { listener.Stop(); }
    }

    [UnityTest]
    public IEnumerator ReadyRetryUsesRestoredMembershipAndServerValue()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        TcpClient peer = null;
        try
        {
            var room = CreateClient(((IPEndPoint)listener.LocalEndpoint).Port);
            var opened = new ResumeSessionResponse { result = Result.Ok, playerId = 42, ticket = new byte[32] };
            var state = new RoomStateNotification
            {
                roomId = 7, members = new[] { new RoomMemberInfo { playerId = 42 } }
            };
            var query = room.GetRoomsAsync();
            yield return WaitFor(listener.Pending);
            peer = listener.AcceptTcpClient();
            yield return Expect(peer, RequestIds.ResumeSession);
            Reply(peer, ResponseIds.ResumeSession, opened);
            yield return Expect(peer, RequestIds.GetAllRoom);
            Reply(peer, ResponseIds.GetAllRoom, new GetAllRoomResponse { isLast = true });
            Reply(peer, ResponseIds.RoomState, state);
            yield return Complete(query);
            yield return WaitFor(() => room.CurrentRoom != null);

            opened.roomId = state.roomId;
            state.members[0].isReady = true;
            foreach (bool desired in new[] { true, false })
            {
                var ready = room.SetReadyAsync(desired);
                yield return Expect(peer, RequestIds.Ready);
                peer.Dispose();
                yield return WaitFor(listener.Pending);
                peer = listener.AcceptTcpClient();
                yield return Expect(peer, RequestIds.ResumeSession);
                Reply(peer, ResponseIds.ResumeSession, opened);
                yield return Expect(peer, RequestIds.SynchronizeState);
                Reply(peer, ResponseIds.RoomState, state);
                Reply(peer, ResponseIds.SynchronizeState, new SynchronizeStateResponse { result = Result.Ok });
                if (!desired)
                {
                    yield return Expect(peer, RequestIds.Ready);
                    Reply(peer, ResponseIds.Ready, new ReadyResponse { result = Result.Ok });
                }
                yield return Complete(ready);
                Assert.AreEqual(Result.Ok, ready.Result);
                Assert.AreEqual(0, peer.Available);
            }
        }
        finally { peer?.Dispose(); listener.Stop(); }
    }

    [UnityTest]
    public IEnumerator ResumeInProgressWithSameIdentity()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("EDEN_TEST_PORT"), out int port))
            Assert.Ignore("실제 서버를 지정해야 합니다.");
        var room = CreateClient(port);
        var handler = _client.gameObject.AddComponent<GamePacketHandler>();
        var receiver = new Receiver();
        handler.Attach(receiver);
        yield return Complete(room.GetRoomsAsync());
        yield return Complete(_client.SendAsync(new SetNicknameRequest { nickname = "Host" }));
        yield return WaitFor(() => receiver.Ids.Count == 1);
        uint id = receiver.Ids[0];
        yield return Complete(_client.SendAsync(new CreateRoomRequest
        {
            roomName = "Recovery", maxPlayers = 6, specialRole = new SpecialRole { mafiaCount = 1 }
        }));
        yield return WaitFor(() => room.CurrentRoom != null);
        uint roomId = room.CurrentRoom.roomId;
        var players = new List<TcpSession>();
        try
        {
            for (int i = 0; i < 5; i++)
            {
                var join = TcpSession.ConnectAsync("127.0.0.1", port);
                yield return Complete(join);
                var guest = join.Result;
                players.Add(guest);
                yield return Complete(guest.SendAsync(new SetNicknameRequest { nickname = "Guest" + i }));
                yield return Complete(guest.SendAsync(new JoinRoomRequest { roomId = roomId }));
                yield return WaitFor(() => room.CurrentRoom.members.Length == i + 2);
                yield return Complete(guest.SendAsync(new ReadyRequest { isReady = true }));
                yield return WaitFor(() => room.CurrentRoom.members[i + 1].isReady);
            }
            var start = room.StartGameAsync();
            yield return Complete(start);
            Assert.AreEqual(Result.Ok, start.Result);
            yield return WaitFor(() => receiver.Hand != null && receiver.Job.HasValue);
            var hand = Array.ConvertAll(receiver.Hand, card => card.cardInstanceId);
            var job = receiver.Job;
            var connection = typeof(NetworkManager).GetField("_session", BindingFlags.Instance | BindingFlags.NonPublic);
            ((TcpSession)connection.GetValue(_client)).Dispose();
            yield return WaitFor(() => _client.IsReconnecting);
            yield return WaitFor(() => receiver.Snapshot != null);
            Assert.AreEqual(id, receiver.RestoredPlayer);
            Assert.AreEqual(id, room.LocalPlayerId);
            Assert.AreEqual(roomId, room.CurrentRoom.roomId);
            Assert.AreEqual(6, room.CurrentRoom.members.Length);
            Assert.IsTrue(room.IsOwner);
            Assert.IsFalse(receiver.Closed);
            Assert.AreEqual(job, receiver.Snapshot.me.job);
            CollectionAssert.AreEqual(hand, Array.ConvertAll(receiver.Snapshot.me.cards, card => card.cardInstanceId));
            Assert.AreEqual(6, receiver.Snapshot.hps.Length);
            Assert.IsTrue(_client.IsConnected);
        }
        finally { foreach (var guest in players) guest.Dispose(); }
    }

    [UnityTest]
    public IEnumerator BackendResponseAndNotification()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("EDEN_TEST_PORT"), out int port))
            Assert.Ignore("로컬 테스트 서버를 시작하고 EDEN_TEST_PORT를 지정하세요.");

        int mainThread = Thread.CurrentThread.ManagedThreadId;
        var threads = new List<int>();
        SetNicknameResponse nickname = null;
        CreateRoomResponse created = null;
        RoomStateNotification room = null;
        int heartbeat = 0;
        _client.Register<SetNicknameResponse>(packet =>
        {
            threads.Add(Thread.CurrentThread.ManagedThreadId);
            nickname = packet;
        });
        _client.Register<CreateRoomResponse>(packet => created = packet);
        _client.Register<RoomStateNotification>(packet =>
        {
            threads.Add(Thread.CurrentThread.ManagedThreadId);
            room = packet;
        });
        _client.Register<HeartbeatResponse>(_ => heartbeat++);
        yield return Complete(_client.ConnectAsync("127.0.0.1", port));
        yield return Complete(_client.SendAsync(new HeartbeatRequest()));
        yield return Complete(_client.SendAsync(new SetNicknameRequest { nickname = "EdenTest" }));
        yield return WaitFor(() => nickname != null && heartbeat == 1);
        Assert.AreEqual(Result.Ok, nickname.result);
        yield return Complete(_client.SendAsync(new CreateRoomRequest
        {
            roomName = "NetworkTest", maxPlayers = 6, specialRole = new SpecialRole { mafiaCount = 1 }
        }));
        yield return WaitFor(() => created != null);
        Assert.AreEqual(Result.Ok, created.result);
        yield return WaitFor(() => room != null);
        Assert.AreEqual(created.roomId, room.roomId);
        CollectionAssert.AreEqual(new[] { mainThread, mainThread }, threads);
        _client.enabled = false;
        Assert.IsFalse(_client.IsConnected);
    }
}
#endif
