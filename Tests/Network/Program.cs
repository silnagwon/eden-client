using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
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
    new HeartbeatRequest(), new ResumeSessionRequest { ticket = new byte[32] }, new GetAllRoomRequest(),
    new CreateRoomRequest { roomName = "테스트 방", maxPlayers = 6, specialRole = new SpecialRole { mafiaCount = 1 } },
    new JoinRoomRequest { roomId = 1 }, new ExitRoomRequest { roomId = 1 },
    new RemoveRoomRequest { roomId = 1 }, new CustomizeCharacterRoomRequest { colorId = 1, faceId = 2, hatId = 3 },
    new StartGameRequest { roomId = 1 }, new SetNicknameRequest { nickname = "이든" },
    new ReadyRequest { isReady = true }, new KickRequest { targetPlayerId = 42 },
    new UseCardMorningRequest { cardDatas =
        [new CardUseData { cardInstanceId = uint.MaxValue, targetPlayerId = 0 }, new CardUseData { cardInstanceId = 0 }] },
    new GuardAttackMorningRequest { useDefense = true, cardInstanceId = 0 },
    new EndTurnRequest(), new UseCardNightRequest { cardDatas = new[]
        { new CardUseData { cardInstanceId = 3, targetPlayerId = 7 }, new CardUseData { cardInstanceId = 4 } } },
    new UseNoCardNightRequest(), new DiscardCardRequest { cardInstanceIds = new uint[] { 0, uint.MaxValue } },
    new UsePoliceActiveRequest { targetPlayerId = 42, discardCardInstanceId = 2 },
    new ChatRequest { message = "안녕!" }, new SynchronizeStateRequest { lastStateVersion = 3 }
};
void CheckIds<TClient, TServer>() where TClient : struct, Enum where TServer : struct, Enum
{
    var client = Enum.GetValues<TClient>().Select(value => (value.ToString(), Convert.ToUInt16(value)));
    var server = Enum.GetValues<TServer>().Select(value => (value.ToString(), Convert.ToUInt16(value)));
    Check(client.SequenceEqual(server), typeof(TClient).Name);
}

CheckIds<RequestIds, EdenBackend.Core.Dto.RequestIds>();
CheckIds<ResponseIds, EdenBackend.Core.Dto.ResponseIds>();
CheckIds<PacketTarget, Server.PacketTarget>();
CheckIds<CardId, EdenBackend.Card.CardId>();
var ids = Enum.GetValues<RequestIds>().Cast<object>().Concat(Enum.GetValues<ResponseIds>().Cast<object>())
    .Select(id => Convert.ToUInt16(id)).ToArray();
Check(ids.Distinct().Count() == ids.Length, "중복 패킷 ID");
Check(requests.Select(request => request.GetType()).Distinct().Count() == Enum.GetValues<RequestIds>().Length,
    "모든 요청 DTO의 호환성 확인 필요");
foreach (var request in requests)
{
    byte[] frame = PacketRegistry.Serialize(request);
    var parsed = ReadRequest(frame);
    Check(parsed.GetType().Name == request.GetType().Name && registry.Serialize(parsed).SequenceEqual(frame),
        request.GetType().Name);
}

// 서버의 일부 알림은 Request 네임스페이스에 있으므로 이름으로 구분한다.
var inbound = typeof(Server.IPacket).Assembly.GetTypes().Where(type =>
    typeof(Server.IPacket).IsAssignableFrom(type) && type.IsClass &&
    (type.Name.EndsWith("Response") || type.Name.EndsWith("Notification"))).ToArray();
Check(inbound.Length == Enum.GetValues<ResponseIds>().Length, "수신 DTO 누락");
foreach (var type in inbound)
{
    var frame = registry.Serialize((Server.IPacket)Activator.CreateInstance(type));
    Check(PacketRegistry.Deserialize(frame).GetType().Name == type.Name, type.Name);
}

// 필드 이름과 값까지 비교해 순서나 자료형이 어긋난 DTO를 찾는다.
var json = new JsonSerializerOptions { IncludeFields = true };
string Json(object value) => JsonSerializer.Serialize(value, value.GetType(), json);
var hps = new[] { new Notifications.PlayerHp { playerId = 1, hp = 5 }, new Notifications.PlayerHp { playerId = 2, hp = 0 } };
Server.IPacket[] samples =
{
    new Responses.SynchronizeStateResponse { result = EdenBackend.Core.Dto.Result.InvalidState, game = null },
    new Responses.SynchronizeStateResponse
    {
        result = EdenBackend.Core.Dto.Result.Ok,
        game = new Responses.GameState
        {
            round = 1, cycle = 2, phase = Responses.GamePhase.Morning, secondsLeft = 30, turnPlayerId = 4,
            turnOrder = new uint[] { 4, 5 },
            pendingAttack = new Responses.PendingAttackState { attackerId = 4, targetPlayerId = 5, secondsLeft = 6 },
            hps = hps, scores = new[] { new Notifications.PlayerScore { playerId = 7, score = 8 } },
            me = new Responses.MyState
            {
                job = EdenBackend.InGame.PlayerJob.POLICE, mafiaPlayerIds = new uint[] { 9 },
                cards = new[] { new Notifications.HandCard { cardInstanceId = 10, cardId = EdenBackend.Card.CardId.HealCard } },
                discardCount = 11, nightSubmitted = true, questType = EdenBackend.Core.Dto.QuestType.TargetFaint,
                questTargetPlayerId = 12, questCompleted = false
            }
        }
    },
    new Notifications.MorningCardUsedNotification
        { playerId = 1, cardId = EdenBackend.Card.CardId.AttackCard, targetPlayerId = 2, targetHp = 3 },
    new Notifications.MorningAttackResultNotification { attackerId = 1, targetPlayerId = 2, blocked = true, targetHp = 3 },
    new Notifications.NightResultNotification
    {
        round = 1, cycle = 2, faintedPlayerIds = new uint[] { 3 }, hps = hps,
        effects = new[] { new Notifications.NightEffect
            { type = Notifications.NightEffectType.Looted, targetPlayerId = 4, amount = 5 } }
    },
    new Notifications.PoliceResultNotification { targetPlayerId = 1, isMafia = true },
    new Notifications.RoundStartedNotification { round = 1, hps = hps }
};
foreach (var sample in samples)
    Check(Json(PacketRegistry.Deserialize(registry.Serialize(sample))) == Json(sample), $"{sample.GetType().Name} 필드 값");
foreach (var request in requests)
    Check(Json(ReadRequest(PacketRegistry.Serialize(request))) == Json(request), $"{request.GetType().Name} 필드 값");
Console.WriteLine($"Server registry OK: {requests.Length} requests, {inbound.Length} responses/notifications");

var serverHand = new Notifications.HandUpdatedNotification
{
    cards =
    [
        new() { cardInstanceId = 0, cardId = EdenBackend.Card.CardId.AttackCard },
        new() { cardInstanceId = 1, cardId = EdenBackend.Card.CardId.DefenseCard },
        new() { cardInstanceId = 2, cardId = EdenBackend.Card.CardId.HealCard },
        new() { cardInstanceId = 3, cardId = EdenBackend.Card.CardId.LootCard },
        new() { cardInstanceId = uint.MaxValue, cardId = EdenBackend.Card.CardId.DistributionCard },
    ]
};
var clientHand = (HandUpdatedNotification)PacketRegistry.Deserialize(registry.Serialize(serverHand));
Check(clientHand.cards.Select(card => card.cardInstanceId).SequenceEqual(serverHand.cards.Select(card => card.cardInstanceId)),
    "손패 인스턴스 ID 보존");
Check(clientHand.cards.Select(card => CardIdMapping.ToCardType(card.cardId)).SequenceEqual(
    new CardType?[] { CardType.Attack, CardType.Defense, CardType.Heal, CardType.Loot, CardType.Supply }), "서버 카드 5종 매핑");
foreach (short id in new short[] { short.MinValue, 0, 101, short.MaxValue })
    Check(CardIdMapping.ToCardType((CardId)id) == null, $"미지원 서버 카드 ID {id}");

var useMorning = requests.OfType<UseCardMorningRequest>().Single();
Check(ReadRequest(PacketRegistry.Serialize(useMorning)) is Requests.UseCardMorningRequest
    { cardDatas: [{ cardInstanceId: uint.MaxValue, targetPlayerId: 0 }, { cardInstanceId: 0, targetPlayerId: 0 }] },
    "카드 사용 ID 경계값과 대상 없음의 전송값");
foreach (uint? id in new uint?[] { null, 0, uint.MaxValue })
{
    var guard = new GuardAttackMorningRequest { useDefense = id.HasValue, cardInstanceId = id };
    Check(ReadRequest(PacketRegistry.Serialize(guard)) is Requests.GuardAttackMorningRequest parsed &&
        parsed.useDefense == guard.useDefense && parsed.cardInstanceId == id, "선택적 방어 카드 ID");
}
var nightResult = new Notifications.NightResultNotification
{
    round = 3, cycle = 2, faintedPlayerIds = [7],
    effects = [new Notifications.NightEffect { type = Notifications.NightEffectType.Looted, targetPlayerId = 7, amount = 0 }],
    hps = [new Notifications.PlayerHp { playerId = 7, hp = 0 }],
};
Check(PacketRegistry.Deserialize(registry.Serialize(nightResult)) is NightResultNotification
    { round: 3, cycle: 2, faintedPlayerIds: [7], effects: [{ type: NightEffectType.Looted, targetPlayerId: 7, amount: 0 }],
        hps: [{ playerId: 7, hp: 0 }] }, "밤 결과 수신 계약");
Console.WriteLine("Card IDs, mapping, request payloads and new notification schema OK");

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
Check(PacketRegistry.Deserialize(registry.Serialize(assigned)) is QuestAssignedNotification
    { questType: QuestType.TargetFaint, targetPlayerId: uint.MaxValue }, "개인 퀘스트");
Check(PacketRegistry.Deserialize(registry.Serialize(completed)) is QuestCompletedNotification
    { questType: QuestType.TargetFaint, bonusScore: 17 }, "퀘스트 완료");
Check(PacketRegistry.Deserialize(registry.Serialize(settled)) is RoundResultNotification
    { winnerTeam: Team.Citizen, quests: [{ playerId: 7, questType: QuestType.TargetFaint, bonusScore: 17 }],
      scores: [{ playerId: 7, score: 31 }, { playerId: 0, score: 9 }] }, "라운드 정산");
Console.WriteLine("Quest and round result payloads OK");

foreach (uint[] winners in new uint[][] { [0], [7, 0], [] })
{
    var ended = new Notifications.GameEndedNotification { roomId = 8, winnerIds = winners, scores = settled.scores };
    Check(PacketRegistry.Deserialize(registry.Serialize(ended)) is GameEndedNotification
        { roomId: 8, scores: [{ playerId: 7, score: 31 }, { playerId: 0, score: 9 }] } result &&
        result.winnerIds.SequenceEqual(winners), "게임 종료 결과");
}
Console.WriteLine("Single winner, shared win and interruption payloads OK");

var errors = new List<Exception>();
var dispatcher = new MessageDispatcher(errors.Add);
var calls = new List<string>();
void Late(SetNicknameResponse _) => calls.Add("late");
void Second(SetNicknameResponse _) => calls.Add("second");
void First(SetNicknameResponse _)
{
    calls.Add("first");
    dispatcher.Unregister<SetNicknameResponse>(Second);
    dispatcher.Register<SetNicknameResponse>(Late);
    throw new InvalidOperationException("handler");
}
dispatcher.Register<SetNicknameResponse>(First);
dispatcher.Register<SetNicknameResponse>(First);
dispatcher.Register<SetNicknameResponse>(Second);
dispatcher.Register<RoomStateNotification>(_ => calls.Add("room"));
dispatcher.Dispatch(new HandUpdatedNotification());
dispatcher.Dispatch(new SetNicknameResponse());
dispatcher.Dispatch(new RoomStateNotification());
dispatcher.Dispatch(new SetNicknameResponse());
dispatcher.Unregister<SetNicknameResponse>(First);
dispatcher.Unregister<SetNicknameResponse>(Late);
dispatcher.Dispatch(new SetNicknameResponse());
Check(calls.SequenceEqual(new[] { "first", "second", "room", "first", "late" }), "타입별 핸들러 전달 순서");
Check(errors.Count == 2 && errors.All(error => error.Message == "handler"), "핸들러 예외 격리");
Console.WriteLine("Dispatcher OK: routing, duplicates, mutation, unsubscribe, exception isolation");

using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
int port = ((IPEndPoint)listener.LocalEndpoint).Port;
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(55));
var token = deadline.Token;

async Task Exercise(Func<TcpSession, NetworkStream, Task> test, bool enableHeartbeat = false)
{
    using var session = await TcpSession.ConnectAsync("127.0.0.1", port, token, enableHeartbeat);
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
        byte[] frame = new byte[PacketHeader.ReadSize(header)];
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

await Exercise(async (_, stream) =>
{
    var expected = PacketRegistry.Serialize(new HeartbeatRequest());
    var frame = new byte[expected.Length];
    await stream.ReadExactlyAsync(frame, token);
    Check(expected.SequenceEqual(frame) && ReadRequest(frame) is Requests.HeartbeatRequest, "유휴 하트비트");
}, enableHeartbeat: true);

foreach (byte[] invalid in new byte[][]
{
    nickname[..1], nickname[..4], [4, 0, 0, 0, 1], [1, 32, 0, 0, 1], [5, 0, 0, 0, 1], nickname[..6],
    PacketRegistry.Serialize(new GetAllRoomRequest()), [12, 0, .. nickname[2..], 0],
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
Console.WriteLine("TCP loopback OK: FIFO, split/coalesced frames, EOF, invalid input, queue limit, heartbeat, reconnect, cancellation, shutdown");

async Task CheckStalledWriter()
{
    using var slow = new TcpListener(IPAddress.Loopback, 0);
    slow.Server.ReceiveBufferSize = 4096;
    slow.Start();
    using var session = await TcpSession.ConnectAsync("127.0.0.1", ((IPEndPoint)slow.LocalEndpoint).Port, token);
    using var peer = await slow.AcceptTcpClientAsync(token);
    // 상대가 읽지 않아 송신 버퍼가 찰 때까지 한 건씩 보내고 뒤에 한 건을 더 대기시킨다.
    var request = new ChatRequest { message = new string('x', 7000) };
    for (int i = 0; i < 4096; i++)
    {
        var write = session.SendAsync(request);
        if (await Task.WhenAny(write, Task.Delay(250, token)) == write)
        {
            await write;
            continue;
        }
        var queued = session.SendAsync(request);
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(13), token);
        Check(session.DisconnectError is TimeoutException &&
            write.Exception?.InnerException is TimeoutException && queued.Exception?.InnerException is TimeoutException,
            "정체된 송신과 후속 요청 종료");
        return;
    }
    throw new Exception("송신 정체 재현 실패");
}

async Task CheckHeartbeatDeadline()
{
    await Exercise(async (session, stream) =>
    {
        var heartbeat = PacketRegistry.Serialize(new HeartbeatRequest());
        var frame = new byte[heartbeat.Length];
        await stream.ReadExactlyAsync(frame, token);
        Check(frame.SequenceEqual(heartbeat), "하트비트 수신");
        await stream.WriteAsync(registry.Serialize(new Responses.HeartbeatResponse()), token);
        // 최초 접속 기준 20초는 지나도 마지막 정상 수신 후 20초 전에는 유지되어야 한다.
        await Task.Delay(TimeSpan.FromSeconds(16), token);
        Check(session.IsConnected && session.TryDequeue(out var packet) && packet is HeartbeatResponse,
            "메인 스레드 소비 전 하트비트 응답 반영");
        await session.Completion.WaitAsync(TimeSpan.FromSeconds(7), token);
        Check(session.DisconnectError is TimeoutException, "하트비트 무응답 종료");
    }, enableHeartbeat: true);
}

await Task.WhenAll(CheckStalledWriter(), CheckHeartbeatDeadline());
Console.WriteLine("TCP deadlines OK: blocked writer, queued write, heartbeat renewal and timeout");
