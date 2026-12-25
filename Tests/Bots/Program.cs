using Eden.Network;
using Eden.Network.Protocol;

const string usage = """
    dotnet run --project Tests/Bots -- --room "EdenQA" [--host 127.0.0.1] [--port 7777]
        [--count 1..11] [--mode mixed|attack|pass] [--delay-ms 100..5000] [--seed 42]
    dotnet run --project Tests/Bots -- --smoke [--port 7777]
    방 이름은 정확히 입력하세요. 기본은 빈자리 전체입니다. 비공개 방은 비밀번호를 물어봅니다.
    --smoke는 로컬 서버에 6인 비공개 방을 만들어 한 라운드를 자동 검사합니다.
    """;
if (args.Length == 0 || args.Contains("--help"))
{
    Console.WriteLine(usage);
    return args.Length == 0 ? 2 : 0;
}

string host = "127.0.0.1", room = "", mode = "mixed";
int port = TcpSession.DefaultPort, count = 0, delay = 1300, seed = 42;
bool smoke = false;
try
{
    for (int i = 0; i < args.Length; i++)
    {
        string value() => ++i < args.Length ? args[i] : throw new ArgumentException();
        switch (args[i])
        {
            case "--room": room = value().Trim(); break;
            case "--host": host = value(); break;
            case "--port": port = int.Parse(value()); break;
            case "--count": count = int.Parse(value()); if (count < 1) throw new ArgumentException(); break;
            case "--mode": mode = value(); break;
            case "--delay-ms": delay = int.Parse(value()); break;
            case "--seed": seed = int.Parse(value()); break;
            case "--smoke": smoke = true; break;
            default: throw new ArgumentException();
        }
    }
    if (port is < 1 or > 65535 || string.IsNullOrWhiteSpace(host) || count > 11 ||
        delay is < 100 or > 5000 || mode is not ("mixed" or "attack" or "pass") ||
        (smoke ? host != "127.0.0.1" || room != "" || count != 0 : room.Length is < 1 or > 20))
        throw new ArgumentException();
}
catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
{
    Console.Error.WriteLine(usage);
    return 2;
}

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
using var log = new RunLog();
var bots = new List<Bot>();
var token = stop.Token;
async Task<Bot> Connect(int index)
{
    var session = await TcpSession.ConnectAsync(host, port, token, enableHeartbeat: true);
    var bot = new Bot(session, index, mode, seed, delay, log, token);
    bots.Add(bot);
    await bot.Login();
    return bot;
}

try
{
    string? password = null;
    if (smoke)
    {
        room = $"Smoke{Guid.NewGuid():N}"[..13];
        password = Guid.NewGuid().ToString("N");
        if (!args.Contains("--delay-ms")) delay = 150;
    }
    log.Info($"{host}:{port} room={room} mode={mode} seed={seed} delay={delay}ms smoke={smoke}");
    var first = await Connect(smoke ? 0 : 1);
    if (smoke) await first.Create(room, password);
    var target = await first.FindRoom(room);
    int seats = checked((int)target.maxPlayers - (int)target.memberCount);
    if (count == 0) count = seats;
    if (target.isPlaying || count < 1 || count > 11 || count > seats)
        throw new InvalidOperationException($"입장 불가. 진행 중={target.isPlaying}, 빈자리={seats}, 요청={count}");
    if (target.hasPassword && !smoke)
    {
        password = Environment.GetEnvironmentVariable("EDEN_ROOM_PASSWORD");
        if (string.IsNullOrEmpty(password))
        {
            Console.Write("방 비밀번호 (입력 숨김)> ");
            password = "";
            while (true)
            {
                while (!Console.KeyAvailable) await Task.Delay(50, token);
                var key = Console.ReadKey(intercept: true);
                token.ThrowIfCancellationRequested();
                if (key.Key == ConsoleKey.Enter) break;
                if (key.Key == ConsoleKey.Backspace && password.Length > 0) password = password[..^1];
                else if (!char.IsControl(key.KeyChar)) password += key.KeyChar;
            }
            Console.WriteLine();
        }
    }
    for (int i = 1; i <= count; i++)
    {
        var guest = i == 1 && !smoke ? first : await Connect(i);
        await guest.Join(target.roomId, password);
    }
    log.Info($"방 #{target.roomId} 봇 {count}명 준비 완료. Ctrl+C로 종료합니다.");
    if (smoke)
    {
        await first.Start(target.roomId);
        stop.CancelAfter(TimeSpan.FromSeconds(60 + delay * 0.025));
    }
    else log.Info($"Unity 방장이 게임 시작을 눌러 주세요. 현재 예상 인원 {target.memberCount + count}명 (최소 6명)");

    while (bots.Count > 0)
    {
        foreach (var bot in bots.ToArray())
        {
            if (await bot.Pump()) continue;
            if (smoke) throw new InvalidOperationException("자동 검사 중 봇 퇴장");
            bots.Remove(bot);
            bot.Dispose();
        }
        if (smoke && bots.All(b => b.RoundComplete))
        {
            // 첫 턴 전에 기절한 봇은 턴을 받지 못할 수 있다.
            if (bots.Any(b => b.Nights != 3) || bots.All(b => b.Turns == 0) || log.Warnings != 0)
                throw new InvalidOperationException("라운드 검증 실패. 경고와 턴/밤 횟수를 확인하세요.");
            log.Info($"PASS 6인 라운드 정산, 봇 턴 {bots.Sum(b => b.Turns)}회, 밤 결과 3회");
            break;
        }
        await Task.Delay(25, token);
    }
    return 0;
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    log.Info(smoke ? "자동 검사 중단 또는 시간 초과" : "종료 요청");
    return smoke ? 1 : 0;
}
catch (Exception error)
{
    log.Info($"ERROR {error}");
    return 1;
}
finally
{
    foreach (var bot in bots) bot.Dispose();
    log.Info($"연결 종료. 경고 {log.Warnings}건");
}
