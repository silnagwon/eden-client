#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network;
using Eden.Network.Protocol;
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
