if (args.Length == 0 || args.Contains("--help"))
{
    if (args.Length == 0) ReportUsage("방 번호 또는 방 이름을 지정하세요.");
    else Console.WriteLine(BotOptions.Usage);
    return args.Length == 0 ? 2 : 0;
}

BotOptions options;
try
{
    options = BotOptions.Parse(args);
}
catch (ArgumentException error)
{
    ReportUsage(error.Message);
    return 2;
}

using var stop = new CancellationTokenSource();
#if !EDEN_STANDALONE
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
#endif
using var log = OpenLog(options.LogDirectory);
if (log == null) return 1;
var bots = new List<Bot>();
var token = stop.Token;
async Task<Bot> Connect(int index)
{
    var bot = await Bot.Connect(options, index, log, token);
    bots.Add(bot);
    return bot;
}

try
{
    string? room = options.RoomName;
    string? password = null;
    if (options.Smoke)
    {
        room = $"Smoke{Guid.NewGuid():N}"[..13];
        password = Guid.NewGuid().ToString("N");
    }
    log.Info($"{options.Host}:{options.Port} room={room ?? $"#{options.RoomId}"} mode={options.Mode} " +
        $"seed={options.Seed} delay={options.DelayMs}ms smoke={options.Smoke} auto={options.Auto}");
    if (options.Auto)
    {
        await RunAutomatic(options, log, stop);
        return 0;
    }
    var first = await Connect(options.Smoke ? 0 : 1);
    if (options.Smoke) await first.Create(room!, password!);
    var target = await first.FindRoom(room, options.RoomId);
    int count = options.GetJoinCount(target);
    if (count == 0)
    {
        log.Info($"방 #{target.roomId} 현재 {target.memberCount}명으로 목표 {options.Target}명 충족. 추가 입장 없이 종료합니다.");
        return 0;
    }
    if (target.hasPassword && !options.Smoke)
        password = await ReadPassword(token);

    for (int i = 1; i <= count; i++)
    {
        var guest = i == 1 && !options.Smoke ? first : await Connect(i);
        await guest.Join(target.roomId, password);
    }
    log.Info($"방 #{target.roomId} 봇 {count}명 준비 완료.");
    if (options.Smoke)
    {
        await first.Start(target.roomId);
        stop.CancelAfter(TimeSpan.FromSeconds(60 + options.DelayMs * 0.025));
    }
    else log.Info($"Unity 방장이 게임 시작을 눌러 주세요. 현재 예상 인원 {target.memberCount + count}명 (최소 6명)");

    while (bots.Count > 0)
    {
        foreach (var bot in bots.ToArray())
        {
            if (await bot.Pump()) continue;
            if (options.Smoke) throw new InvalidOperationException("자동 검사 중 봇 퇴장");
            bots.Remove(bot);
            bot.Dispose();
        }
        if (options.Smoke && bots.All(b => b.FirstRoundComplete))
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
    log.Info(options.Smoke ? "자동 검사 중단 또는 시간 초과" : "종료 요청");
    return options.Smoke ? 1 : 0;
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

static async Task RunAutomatic(BotOptions options, RunLog log, CancellationTokenSource stop)
{
    using var manager = new BotManager(options, log, stop.Token);
    string? value = Environment.GetEnvironmentVariable("EDEN_UNITY_PID");
    if (string.IsNullOrEmpty(value))
    {
        // 수동 --auto 실행은 Unity 프로세스의 수명과 무관하다.
        await manager.Run();
        return;
    }

    if (!int.TryParse(value, out int pid) || pid <= 0 || pid == Environment.ProcessId)
        throw new ArgumentException("Unity 프로세스 번호가 잘못되었습니다.");

    System.Diagnostics.Process parent;
    try { parent = System.Diagnostics.Process.GetProcessById(pid); }
    catch (ArgumentException) { return; } // 봇이 시작되기 전에 이미 종료됨
    using (parent)
    using (var self = System.Diagnostics.Process.GetCurrentProcess())
    using (var watch = new CancellationTokenSource())
    {
        // 시작 전에 번호가 재사용된 경우를 거르고, 이후에는 같은 프로세스 핸들만 감시한다.
        if (parent.HasExited || parent.StartTime.ToUniversalTime() > self.StartTime.ToUniversalTime()) return;
        Task parentExit = parent.WaitForExitAsync(watch.Token);
        Task run = manager.Run();
        bool parentGone = await Task.WhenAny(parentExit, run) == parentExit;
        if (parentGone) stop.Cancel();
        watch.Cancel();
        try { await run; }
        finally
        {
            if (parentGone) log.Info("Unity 종료 감지. 봇 연결을 정리합니다.");
        }
    }
}

static RunLog? OpenLog(string? directory)
{
    try { return new RunLog(directory); }
    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
    {
        Console.Error.WriteLine($"로그 폴더를 열 수 없습니다. {e.Message}");
        return null;
    }
}

static void ReportUsage(string message)
{
    Console.Error.WriteLine(message);
    Console.Error.WriteLine(BotOptions.Usage);
#if EDEN_STANDALONE
    using var errorLog = OpenLog(null);
    errorLog?.Info($"ERROR {message}");
#endif
}

static Task<string> ReadPassword(CancellationToken token)
{
    var password = BotOptions.RoomPassword;
    if (!string.IsNullOrEmpty(password)) return Task.FromResult(password);
#if !EDEN_STANDALONE
    if (!Console.IsInputRedirected) return PromptPassword(token);
#endif
    throw new InvalidOperationException("비공개 방에 입장하려면 EDEN_ROOM_PASSWORD 환경 변수가 필요합니다.");
}

#if !EDEN_STANDALONE
static async Task<string> PromptPassword(CancellationToken token)
{
    Console.Write("방 비밀번호 (입력 숨김)> ");
    string password = "";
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
    return password;
}
#endif
