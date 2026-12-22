using System.Buffers;
using System.Net;
using System.Net.Sockets;
using Eden.Network;
using Eden.Network.Protocol;
using Server = EdenBackend.Core.Sockets;
using Requests = EdenBackend.Core.Dto.Request;
using Responses = EdenBackend.Core.Dto.Response;
using Notifications = EdenBackend.Core.Dto.Notification;

var registry = new Server.PacketRegistry();
registry.Init();

static void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

// 실제 서버의 헤더 파서와 레지스트리로 클라이언트 요청을 읽는다.
Server.IPacket ReadRequest(byte[] frame)
{
    var buffer = new ReadOnlySequence<byte>(frame);
    Check(Server.PacketHeader.TryReadFrame(ref buffer, 8192, out var id, out var target, out var body)
          && buffer.IsEmpty, "요청 프레임 길이");
    return registry.Deserialize(id, target, body);
}

IRequest[] requests =
{
    new GetAllRoomRequest(),
    new CreateRoomRequest { roomName = "테스트 방", maxPlayers = 6, specialRole = new SpecialRole { mafiaCount = 1 } },
    new JoinRoomRequest { roomId = 1 }, new ExitRoomRequest { roomId = 1 },
    new RemoveRoomRequest { roomId = 1 }, new CustomizeCharacterRoomRequest { colorId = 1, faceId = 2 },
    new StartGameRequest { roomId = 1 }, new SetNicknameRequest { nickname = "이든" },
    new ReadyRequest { isReady = true }, new KickRequest { targetPlayerId = 42 },
    new HeartbeatRequest(),
    new UseCardMorningRequest { cardDatas = new[] { new CardUseData { cardInstanceId = uint.MaxValue, targetPlayerId = 0 } } },
    new GuardAttackMorningRequest { useDefense = true, cardInstanceId = 0 },
    new EndTurnRequest(), new UseCardNightRequest { cardDatas = new[] { new CardUseData() } },
    new UseNoCardNightRequest(), new DiscardCardRequest { cardInstanceIds = new uint[] { 0, 1 } },
    new UsePoliceActiveRequest { targetPlayerId = 42, discardCardInstanceId = 2 },
    new ChatRequest { message = "안녕!" }, new SynchronizeStateRequest { lastStateVersion = 3 }
};
foreach (var request in requests)
{
    byte[] frame = PacketCodec.Encode(request);
    var parsed = ReadRequest(frame);
    Check(parsed.GetType().Name == request.GetType().Name && registry.Serialize(parsed).SequenceEqual(frame),
        request.GetType().Name);
}

var inbound = typeof(Server.IPacket).Assembly.GetTypes().Where(type =>
    typeof(Server.IPacket).IsAssignableFrom(type) && type.IsClass &&
    (type.Namespace == typeof(Responses.ReadyResponse).Namespace ||
     type.Namespace == typeof(Notifications.ChatNotification).Namespace)).ToArray();
foreach (var type in inbound)
{
    var frame = registry.Serialize((Server.IPacket)Activator.CreateInstance(type));
    Check(PacketCodec.Decode(frame).GetType().Name == type.Name, type.Name);
}
Console.WriteLine($"Server registry OK: {requests.Length} requests, {inbound.Length} responses/notifications");

// 기본값만으로는 잡히지 않는 열거형 값, 점수와 ID의 필드 순서도 서버 원본으로 확인한다.
var assigned = new Notifications.QuestAssignedNotification
    { questType = EdenBackend.Core.Dto.QuestType.TargetFaint, targetPlayerId = uint.MaxValue };
var completed = new Notifications.QuestCompletedNotification
    { questType = assigned.questType, bonusScore = 17 };
var settled = new Notifications.RoundResultNotification
{
    winnerTeam = EdenBackend.Core.Dto.Team.Citizen,
    quests = [new Notifications.QuestResult { playerId = 7, questType = completed.questType, bonusScore = completed.bonusScore }],
    scores = [new Notifications.PlayerScore { playerId = 7, score = 31 }, new Notifications.PlayerScore { playerId = 0, score = 9 }]
};
Check(PacketCodec.Decode(registry.Serialize(assigned)) is QuestAssignedNotification
    { questType: QuestType.TargetFaint, targetPlayerId: uint.MaxValue }, "개인 퀘스트");
Check(PacketCodec.Decode(registry.Serialize(completed)) is QuestCompletedNotification
    { questType: QuestType.TargetFaint, bonusScore: 17 }, "퀘스트 완료");
Check(PacketCodec.Decode(registry.Serialize(settled)) is RoundResultNotification
    { winnerTeam: Team.Citizen, quests: [{ playerId: 7, questType: QuestType.TargetFaint, bonusScore: 17 }],
      scores: [{ playerId: 7, score: 31 }, { playerId: 0, score: 9 }] }, "라운드 정산");
Console.WriteLine("Quest and round result payloads OK");

foreach (uint[] winners in new uint[][] { [0], [7, 0], [] })
{
    var ended = new Notifications.GameEndedNotification { roomId = 8, winnerIds = winners, scores = settled.scores };
    Check(PacketCodec.Decode(registry.Serialize(ended)) is GameEndedNotification
        { roomId: 8, scores: [{ playerId: 7, score: 31 }, { playerId: 0, score: 9 }] } result &&
        result.winnerIds.SequenceEqual(winners), "게임 종료 결과");
}
Console.WriteLine("Single winner, shared win and interruption payloads OK");

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
int port = ((IPEndPoint)listener.LocalEndpoint).Port;
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
var token = deadline.Token;

async Task Exercise(Func<TcpSession, NetworkStream, Task> test)
{
    using var session = await TcpSession.ConnectAsync("127.0.0.1", port, token);
    using var peer = await listener.AcceptTcpClientAsync(token);
    await test(session, peer.GetStream()).WaitAsync(token);
    session.Dispose();
    await session.Completion.WaitAsync(token);
    Check(!session.IsConnected, "연결 종료");
}

byte[] nickname = registry.Serialize(new Responses.SetNicknameResponse
{
    result = EdenBackend.Core.Dto.Result.Ok, playerId = uint.MaxValue
});
byte[] hand = registry.Serialize(new Notifications.HandUpdatedNotification
{
    cards = new[] { new Notifications.HandCard { cardInstanceId = 17, cardId = EdenBackend.Card.CardId.LootCard } }
});

await Exercise(async (session, stream) =>
{
    var sends = Enumerable.Range(0, 64).Select(i => session.SendAsync(new ChatRequest { message = $"메시지{i}" }));
    await Task.WhenAll(sends);
    for (int i = 0; i < 64; i++)
    {
        byte[] header = new byte[5];
        await stream.ReadExactlyAsync(header, token);
        byte[] frame = new byte[PacketCodec.ReadSize(header)];
        header.CopyTo(frame, 0);
        await stream.ReadExactlyAsync(frame.AsMemory(5), token);
        Check(ReadRequest(frame) is Requests.ChatRequest chat && chat.message == $"메시지{i}", "송신 FIFO");
    }

    await stream.WriteAsync(nickname.AsMemory(0, 2), token);
    await Task.Delay(10, token);
    await stream.WriteAsync(nickname.AsMemory(2, 4), token);
    await Task.Delay(10, token);
    Check(!session.TryDequeue(out _), "불완전한 본문");
    await stream.WriteAsync(nickname[6..].Concat(hand).Concat(nickname).ToArray(), token);
    stream.Close();
    await session.Completion.WaitAsync(token);
    Check(session.DisconnectError == null, "정상 EOF");
    // 씬 로딩 등으로 소비가 늦은 경우에도 이미 큐에 들어온 시간은 타이머에 반영한다.
    await Task.Delay(80, token);
    Check(session.TryDequeue(out var a, out double queuedSeconds) && a is SetNicknameResponse { playerId: uint.MaxValue }, "분할 수신");
    Check(queuedSeconds >= 0.05, "수신 큐 대기 시간");
    Check(session.TryDequeue(out var b) && b is HandUpdatedNotification
        { cards: [{ cardInstanceId: 17, cardId: CardId.LootCard }] }, "중첩 DTO");
    Check(session.TryDequeue(out var c) && c is SetNicknameResponse && !session.TryDequeue(out _), "병합 수신");
});

foreach (byte[] invalid in new byte[][]
{
    [4, 0, 0, 0, 1], [1, 32, 0, 0, 1], [5, 0, 0, 0, 1], nickname[..6],
    [.. nickname[..4], 2, .. nickname[5..]], [6, 0, .. nickname[2..5], 255]
})
{
    await Exercise(async (session, stream) =>
    {
        await stream.WriteAsync(invalid, token);
        stream.Close();
        await session.Completion.WaitAsync(token);
        Check(session.DisconnectError is IOException or InvalidDataException && !session.TryDequeue(out _),
            "잘못된 프레임 거부");
    });
}

await Exercise(async (session, stream) =>
{
    await stream.WriteAsync(Enumerable.Repeat(nickname, 257).SelectMany(x => x).ToArray(), token);
    await session.Completion.WaitAsync(token);
    Check(session.DisconnectError is IOException, "수신 큐 상한");
});
await Exercise((session, stream) =>
{
    Check(!session.TryDequeue(out _), "재접속 시 큐 격리");
    return Task.CompletedTask;
});

await Exercise(async (session, stream) =>
{
    try
    {
        await session.SendAsync(new ChatRequest { message = new string('x', 8192) });
        throw new Exception("과대 패킷 송신 허용");
    }
    catch (InvalidDataException) { }

    var message = new ChatRequest { message = new string('x', 7000) };
    var writes = Enumerable.Range(0, 256).Select(i => session.SendAsync(message)).ToArray();
    session.Dispose();
    session.Dispose();
    await session.Completion.WaitAsync(token);
    Check(writes.All(write => write.IsCompleted), "종료 후 송신 대기 작업 잔류");
    foreach (var write in writes)
    {
        if (write.IsFaulted) _ = write.Exception;
    }
});

try
{
    using var canceled = await TcpSession.ConnectAsync("127.0.0.1", port, new CancellationToken(true));
    throw new Exception("취소된 접속 허용");
}
catch (OperationCanceledException) { }
Console.WriteLine("TCP loopback OK: FIFO, split/coalesced frames, EOF, invalid input, queue limit, reconnect, cancellation, shutdown");
