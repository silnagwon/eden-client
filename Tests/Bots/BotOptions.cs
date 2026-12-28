using Eden.Network;
using Eden.Network.Protocol;

sealed class BotOptions
{
    public const string Usage = """
        dotnet run --project Tests/Bots -- (--room "EdenQA" | --room-id 135) [--auto]
            [--host 127.0.0.1] [--port 7777] [--count 1..11 | --target 6..12]
            [--mode mixed|attack|pass] [--delay-ms 100..5000] [--seed 42] [--log-dir "경로"]
        dotnet run --project Tests/Bots -- --smoke [--port 7777] [--mode mixed|attack|pass]
        --room은 이름이 정확히 일치하는 방 하나, --room-id는 서버의 방 번호를 선택합니다.
        --count는 추가할 봇 수, --target은 현재 인원을 포함한 목표 인원입니다. 생략하면 빈자리를 모두 채웁니다.
        --auto는 입력 없이 대기실 인원을 계속 관리합니다. 비공개 방은 환경 변수 EDEN_ROOM_PASSWORD가 필요합니다.
        --log-dir로 로그 폴더를 지정합니다. 전시용 기본값은 %LOCALAPPDATA%\EdEN\Logs\EdenBots입니다.
        --smoke는 로컬 서버에 6인 비공개 방을 만들어 한 라운드를 자동 검사합니다.
        """;

    public string Host { get; private set; } = "127.0.0.1";
    public int Port { get; private set; } = TcpSession.DefaultPort;
    public string? RoomName { get; private set; }
    public uint? RoomId { get; private set; }
    public int? Count { get; private set; }
    public int? Target { get; private set; }
    public bool Auto { get; private set; }
    public bool Smoke { get; private set; }
    public string Mode { get; private set; } = "mixed";
    public int Seed { get; private set; } = 42;
    public int DelayMs { get; private set; } = 1300;
    public string? LogDirectory { get; private set; }
    public static string? RoomPassword => Environment.GetEnvironmentVariable("EDEN_ROOM_PASSWORD");

    private BotOptions() { }

    public static BotOptions Parse(string[] args)
    {
        var options = new BotOptions();
        var seen = new HashSet<string>();
        for (int i = 0; i < args.Length; i++)
        {
            string key = args[i];
            if (!seen.Add(key)) throw new ArgumentException("같은 옵션을 두 번 지정할 수 없습니다.");
            string Value()
            {
                if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                    throw new ArgumentException($"{key} 값이 필요합니다.");
                return args[i];
            }
            int Number(int min, int max) =>
                int.TryParse(Value(), out int n) && n >= min && n <= max
                    ? n : throw new ArgumentException($"{key} 값은 {min}~{max} 범위의 정수여야 합니다.");

            switch (key)
            {
                case "--room": options.RoomName = Value().Trim(); break;
                case "--room-id":
                    if (!uint.TryParse(Value(), out uint id) || id == 0)
                        throw new ArgumentException("--room-id는 1 이상의 유효한 방 번호여야 합니다.");
                    options.RoomId = id;
                    break;
                case "--host": options.Host = Value().Trim(); break;
                case "--log-dir":
                    options.LogDirectory = Value().Trim();
                    if (options.LogDirectory.Length == 0) throw new ArgumentException("로그 경로가 비어 있습니다.");
                    break;
                case "--port": options.Port = Number(1, 65535); break;
                case "--count": options.Count = Number(1, 11); break;
                case "--target": options.Target = Number(6, 12); break;
                case "--mode": options.Mode = Value(); break;
                case "--delay-ms": options.DelayMs = Number(100, 5000); break;
                case "--seed": options.Seed = Number(int.MinValue, int.MaxValue); break;
                case "--auto": options.Auto = true; break;
                case "--smoke": options.Smoke = true; break;
                default: throw new ArgumentException("알 수 없는 실행 옵션입니다.");
            }
        }

        if (options.Host.Length == 0 || options.Mode is not ("mixed" or "attack" or "pass"))
            throw new ArgumentException("--host 또는 --mode 값을 확인하세요.");
        if (options.Count.HasValue && options.Target.HasValue)
            throw new ArgumentException("--count와 --target은 함께 사용할 수 없습니다.");
        if (options.Smoke)
        {
            if (options.Host != "127.0.0.1" || options.RoomName != null || options.RoomId.HasValue ||
                options.Count.HasValue || options.Target.HasValue || options.Auto)
                throw new ArgumentException("--smoke는 로컬 전용이며 방, 인원, --auto 옵션을 사용할 수 없습니다.");
            if (!seen.Contains("--delay-ms")) options.DelayMs = 150;
        }
        else if ((options.RoomName != null) == options.RoomId.HasValue || options.RoomName?.Length is < 1 or > 20)
            throw new ArgumentException("--room(1~20자)과 --room-id 중 하나만 지정하세요.");

        return options;
    }

    // 수동 실행 및 --smoke 전용. 자동 모드는 BotManager에서 대기실 변경을 계속 반영한다.
    public int GetJoinCount(RoomSummary room)
    {
        if (room.isPlaying) throw new InvalidOperationException("이미 게임이 진행 중입니다.");
        int capacity = checked((int)room.maxPlayers);
        int members = checked((int)room.memberCount);
        int seats = capacity - members;
        int count = Count ?? seats;
        if (Target is int target)
        {
            if (target > capacity)
                throw new InvalidOperationException($"목표 인원 {target}명이 방 정원 {capacity}명을 초과합니다.");
            if (members >= target) return 0;
            count = target - members;
        }
        if (count < 1 || count > 11 || count > seats)
            throw new InvalidOperationException($"입장 불가. 빈자리={seats}, 요청={count}");
        return count;
    }
}
