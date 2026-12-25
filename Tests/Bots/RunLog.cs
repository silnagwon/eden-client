using System.Text.Json;
using System.Text.Json.Serialization;
using Eden.Network.Protocol;

sealed class RunLog : IDisposable
{
    readonly StreamWriter file;
    readonly JsonSerializerOptions json = new()
    {
        IncludeFields = true, Converters = { new JsonStringEnumConverter() }
    };
    public int Warnings { get; private set; }

    public RunLog()
    {
        var dir = Directory.CreateDirectory("Logs/EdenBots");
        var path = Path.Combine(dir.FullName, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.log");
        file = new StreamWriter(path) { AutoFlush = true };
        Console.WriteLine($"로그 {path}");
    }

    public void Info(string message)
    {
        Console.WriteLine(message);
        file.WriteLine($"{DateTimeOffset.Now:O} {message}");
    }

    public void Warn(string message)
    {
        Warnings++;
        Info($"WARN {message}");
    }

    public void Packet(string name, string direction, object packet)
    {
        // 비밀번호, 타 방 목록, 채팅 및 참가자 닉네임은 저장하지 않는다.
        if (packet is HeartbeatResponse or ChatNotification or GetAllRoomResponse) return;
        object data = packet switch
        {
            CreateRoomRequest p => new { p.roomName, p.maxPlayers },
            JoinRoomRequest p => new { p.roomId },
            RoomStateNotification p => new { p.roomId, p.ownerId, p.isPlaying,
                members = p.members.Select(m => new { m.playerId, m.isReady }) },
            _ => packet
        };
        file.WriteLine($"{DateTimeOffset.Now:O} {name} {direction} {packet.GetType().Name} {JsonSerializer.Serialize(data, json)}");
    }

    public void Dispose() => file.Dispose();
}
