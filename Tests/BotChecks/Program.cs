using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Eden.Network;
using Eden.Network.Protocol;

// 로컬 서버에 실제 방을 만들고 별도 프로세스로 실행한 봇의 입장, 준비, 종료를 확인한다.
if (args.Length > 2) throw new ArgumentException("BotChecks [port] [EdenBots.exe]");
int port = args.Length == 0 ? TcpSession.DefaultPort : int.Parse(args[0]);
string? executable = args.Length == 2 ? Path.GetFullPath(args[1]) : null;
string testRoot = Path.Combine(AppContext.BaseDirectory, "Standalone");
string logs = Path.Combine(testRoot, "봇 로그");
string hostTrace = Path.Combine(testRoot, $"host-{Environment.ProcessId}.txt");
if (executable != null)
{
    string isolated = Directory.CreateDirectory(Path.Combine(testRoot, "OnlyExe")).FullName;
    string copy = Path.Combine(isolated, "EdenBots.exe");
    File.Copy(executable, copy, overwrite: true);
    if (Directory.EnumerateFileSystemEntries(isolated).Count() != 1)
        throw new Exception("독립 실행 검사 폴더에는 EdenBots.exe만 있어야 합니다.");
    executable = copy;
}
string name = $"Check{Guid.NewGuid():N}"[..15];
string secret = Guid.NewGuid().ToString("N");

async Task<T> Receive<T>(TcpSession session, Func<T, bool>? accept = null) where T : IServerPacket
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
    while (session.IsConnected)
    {
        while (session.TryDequeue(out var packet))
            if (packet is T result && (accept == null || accept(result))) return result;
        await Task.Delay(15, timeout.Token);
    }
    throw new IOException($"연결 종료 {typeof(T).Name}", session.DisconnectError);
}

async Task<uint> Create(TcpSession session, string? password)
{
    await session.SendAsync(new SetNicknameRequest { nickname = "CheckHost" });
    if ((await Receive<SetNicknameResponse>(session)).result != Result.Ok) throw new Exception("닉네임 실패");
    await session.SendAsync(new CreateRoomRequest
    {
        roomName = name, maxPlayers = 8, password = password ?? "",
        specialRole = new SpecialRole { mafiaCount = 1, policeCount = 1, doctorCount = 1 }
    });
    var response = await Receive<CreateRoomResponse>(session);
    if (response.result != Result.Ok) throw new Exception($"방 생성 실패 {response.result}");
    return response.roomId;
}

async Task<uint> Join(TcpSession guest, uint room, string? password = null)
{
    // 사람도 봇과 동일한 닉네임을 사용할 수 있다.
    await guest.SendAsync(new SetNicknameRequest { nickname = "Bot01" });
    var login = await Receive<SetNicknameResponse>(guest);
    await guest.SendAsync(new JoinRoomRequest { roomId = room, password = password ?? "" });
    if ((await Receive<JoinRoomResponse>(guest)).result != Result.Ok) throw new Exception("게스트 입장 실패");
    return login.playerId;
}

async Task Leave(TcpSession session, uint room)
{
    await session.SendAsync(new ExitRoomRequest { roomId = room });
    if ((await Receive<ExitRoomResponse>(session)).result != Result.Ok) throw new Exception("퇴장 실패");
}

// --mode pass로 실행한 봇들과 마지막 정산까지 진행한다. 방장도 카드를 쓰지 않는다.
async Task FinishGame(TcpSession session, uint ownerId)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
    HandCard[] hand = [];
    while (session.IsConnected)
    {
        while (session.TryDequeue(out var packet))
        {
            switch (packet)
            {
                case TurnStartedNotification turn when turn.playerId == ownerId:
                    await session.SendAsync(new EndTurnRequest());
                    break;
                case HandUpdatedNotification update:
                    hand = update.cards;
                    break;
                case DiscardRequiredNotification discard:
                    await session.SendAsync(new DiscardCardRequest
                    {
                        cardInstanceIds = hand.Take((int)discard.count).Select(c => c.cardInstanceId).ToArray()
                    });
                    break;
                case NightStartedNotification:
                    await session.SendAsync(new UseNoCardNightRequest());
                    break;
                case GameEndedNotification:
                    return;
            }
        }
        await Task.Delay(15, timeout.Token);
    }
    throw new IOException("게임 종료 전 방장 연결 끊김");
}

async Task Run(string arguments, int expectedExit, string? password = null, Func<Task>? checkRoom = null,
    int? testPort = null)
{
    var start = new ProcessStartInfo(executable ?? "dotnet")
    {
        UseShellExecute = false, CreateNoWindow = true,
        RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
    };
    if (executable == null) start.ArgumentList.Add(typeof(TcpSession).Assembly.Location);
    else
    {
        start.WorkingDirectory = Path.GetDirectoryName(executable)!;
        start.Environment["PATH"] = Environment.SystemDirectory;
        start.Environment["DOTNET_ROOT"] = start.Environment["DOTNET_ROOT_X64"] = Path.Combine(testRoot, "NoRuntime");
        if (arguments == "--help")
        {
            start.Environment["DOTNET_HOST_TRACE"] = "1";
            start.Environment["DOTNET_HOST_TRACEFILE"] = hostTrace;
        }
        start.ArgumentList.Add("--log-dir");
        start.ArgumentList.Add(logs);
    }
    start.ArgumentList.Add("--port");
    start.ArgumentList.Add((testPort ?? port).ToString());
    foreach (var part in arguments.Split(' ')) start.ArgumentList.Add(part);
    if (password == null) start.Environment.Remove("EDEN_ROOM_PASSWORD");
    else start.Environment["EDEN_ROOM_PASSWORD"] = password;
    using var process = Process.Start(start)!;
    process.StandardInput.Close();
    var output = process.StandardOutput.ReadToEndAsync();
    var errors = process.StandardError.ReadToEndAsync();
    try
    {
        if (checkRoom != null) await checkRoom();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        var text = await output + await errors;
        if (text.Contains(secret) || text.Contains("입력 숨김")) throw new Exception("비밀번호 노출 또는 입력 요청");
        if (process.ExitCode != expectedExit)
            throw new Exception($"{arguments} 종료 코드 {process.ExitCode} (예상 {expectedExit})\n{text}");
        if (executable != null && expectedExit != 2 && arguments != "--help")
        {
            string path = Directory.GetFiles(logs, $"*-{process.Id}.log").MaxBy(File.GetLastWriteTimeUtc)!;
            string log = File.ReadAllText(path);
            if (log.Length == 0 || log.Contains(secret) || log.Contains("HandUpdatedNotification"))
                throw new Exception("전시용 로그 검사 실패");
        }
        Console.WriteLine($"PASS {arguments} (exit {expectedExit})");
    }
    finally
    {
        if (!process.HasExited)
        {
            process.Kill();
            await process.WaitForExitAsync();
        }
    }
}

if (executable != null)
{
    // win-x64의 단일 파일 호스트는 런타임을 별도 DLL로 추출하지 않고 직접 실행할 수도 있다.
    File.WriteAllText(hostTrace, "");
    await Run("--help", 0);
    string trace = File.ReadAllText(hostTrace);
    if (!trace.Contains("Detected Single-File app bundle") || !trace.Contains("Executing as a self-contained app"))
        throw new Exception("독립 실행 파일의 내장 런타임을 확인하지 못했습니다.");
    Console.WriteLine("PASS 단일 EXE 및 자체 포함 런타임 확인");
}

foreach (string invalid in new[] { "--room-id 0", "--room-id 4294967296", "--room-id 1 --room x",
    "--room x --target 5", "--room x --target 13", "--room x --target 6 --count 1", "--smoke --auto" })
    await Run(invalid, 2);

using var owner = await TcpSession.ConnectAsync("127.0.0.1", port, enableHeartbeat: true);
using var other = await TcpSession.ConnectAsync("127.0.0.1", port, enableHeartbeat: true);
uint otherId = await Create(other, null);
uint id = await Create(owner, secret);
string auto = $"--room-id {id} --target 6 --auto --mode pass --delay-ms 100";
await Run($"--room {name}", 1); // 같은 이름의 방이 두 개
await Run(auto, 1); // 비밀번호 누락
await Run(auto, 1, "incorrect");
await Run($"--room-id {id} --target 9 --auto", 1, secret); // 정원 초과
await Run(auto, 0, secret, async () =>
{
    await Receive<RoomStateNotification>(owner, s => s.roomId == id && s.members.Length == 6 &&
        s.members.Count(m => m.playerId != s.ownerId && m.isReady) == 5);
    await Run(auto, 0); // 동일 서버와 방을 감시하는 두 번째 관리자는 즉시 종료
    using var guest = await TcpSession.ConnectAsync("127.0.0.1", port);
    uint guestId = await Join(guest, id, secret);
    var reduced = await Receive<RoomStateNotification>(owner, s => s.members.Length == 6 &&
        s.members.Any(m => m.playerId == guestId) && s.members.Count(m => m.isReady) == 4);
    uint kicked = reduced.members.First(m => m.isReady).playerId;
    await owner.SendAsync(new KickRequest { targetPlayerId = kicked });
    await Receive<RoomStateNotification>(owner, s => s.members.Length == 6 &&
        s.members.All(m => m.playerId != kicked) && s.members.Count(m => m.isReady) == 4);
    await Leave(guest, id);
    await Receive<RoomStateNotification>(owner, s => s.members.Length == 6 &&
        s.members.Count(m => m.isReady) == 5 && s.members.All(m => m.playerId != guestId));
    Console.WriteLine("PASS 동일 닉네임 손님 입장, 봇 감축, 강퇴 후 대체, 손님 퇴장 후 충원");
    uint returning = await Join(guest, id, secret);
    var lobby = await Receive<RoomStateNotification>(owner, s => s.members.Length == 6 &&
        s.members.Any(m => m.playerId == returning) && s.members.Count(m => m.isReady) == 4);
    await guest.SendAsync(new ReadyRequest { isReady = true });
    await Receive<ReadyResponse>(guest);
    await owner.SendAsync(new StartGameRequest { roomId = id });
    await Receive<GameStartedNotification>(owner);
    await Leave(guest, id);
    await FinishGame(owner, lobby.ownerId);
    await Receive<RoomStateNotification>(owner, s => !s.isPlaying && s.members.Length == 6 &&
        s.members.Count(m => m.isReady) == 5);
    Console.WriteLine("PASS 게임 종료 후 기존 봇 재준비 및 부족한 한 자리 충원");
    await owner.SendAsync(new RemoveRoomRequest { roomId = id });
});
await Run(auto, 1, secret); // 삭제된 번호로 다른 방에 입장하지 않는다
await Run($"--room {name} --count 1", 0, checkRoom: async () =>
{
    await Receive<RoomStateNotification>(other, s => s.roomId == otherId && s.members.Length == 2 &&
        s.members.Any(m => m.playerId != s.ownerId && m.isReady));
    await other.SendAsync(new RemoveRoomRequest { roomId = otherId });
});

// 처음부터 실제 플레이어 6명인 방도 감시한다. 한 명이 나가면 봇 한 명이 입장한다.
using var host = await TcpSession.ConnectAsync("127.0.0.1", port, enableHeartbeat: true);
uint gameRoom = await Create(host, null);
var guests = new List<TcpSession>();
try
{
    for (int i = 0; i < 5; i++)
    {
        var guest = await TcpSession.ConnectAsync("127.0.0.1", port, enableHeartbeat: true);
        guests.Add(guest);
        await Join(guest, gameRoom);
        await guest.SendAsync(new ReadyRequest { isReady = true });
        await Receive<ReadyResponse>(guest);
    }
    await Receive<RoomStateNotification>(host, s => s.members.Length == 6 && s.members.Count(m => m.isReady) == 5);
    await Run($"--room-id {gameRoom} --target 6 --auto", 0, checkRoom: async () =>
    {
        await Task.Delay(1800);
        await Leave(guests[0], gameRoom);
        await Receive<RoomStateNotification>(host, s => s.members.Length == 6 && s.members.Count(m => m.isReady) == 5);
        await host.SendAsync(new StartGameRequest { roomId = gameRoom });
        await Receive<GameStartedNotification>(host);
        await Leave(guests[1], gameRoom);
        await Receive<RoomStateNotification>(host, s => s.isPlaying && s.members.Length == 5);
        await Task.Delay(1500);
        await guests[0].SendAsync(new GetAllRoomRequest());
        var page = await Receive<GetAllRoomResponse>(guests[0], p => p.rooms.Any(r => r.roomId == gameRoom));
        var current = page.rooms.Single(r => r.roomId == gameRoom);
        if (!current.isPlaying || current.memberCount != 5) throw new Exception("게임 중 충원 또는 종료");
        foreach (var guest in guests.Skip(2)) await Leave(guest, gameRoom);
        await Leave(host, gameRoom);
    });
    Console.WriteLine("PASS 봇 0명 감시, 게임 중 충원 중지, 마지막 플레이어 퇴장 후 종료");
}
finally
{
    foreach (var guest in guests) guest.Dispose();
}

// 로그인 도중 연결이 계속 끊기는 경우 최초 연결과 재시도 3회만 허용한다.
using var listener = new TcpListener(IPAddress.Loopback, 0);
listener.Start();
await Run("--room-id 1 --auto", 1, testPort: ((IPEndPoint)listener.LocalEndpoint).Port, checkRoom: async () =>
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    for (int i = 0; i < 4; i++)
    {
        using var client = await listener.AcceptTcpClientAsync(timeout.Token);
        await client.GetStream().ReadExactlyAsync(new byte[1], timeout.Token);
    }
});
if (listener.Pending()) throw new Exception("재시도 횟수 초과");
Console.WriteLine("PASS 연결 실패 시 재시도 3회 제한");

if (executable != null) Console.WriteLine("PASS 백그라운드 실행 및 로그 경로");
