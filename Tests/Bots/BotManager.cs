using System.Net.Sockets;
using Eden.Network.Protocol;

// 한 프로세스가 한 방만 관리한다. 대기실 작업은 직렬로 실행하고 매번 최신 인원을 다시 확인한다.
sealed class BotManager(BotOptions options, RunLog log, CancellationToken token) : IDisposable
{
    readonly List<Bot> bots = [];
    readonly HashSet<uint> leaving = [];
    Bot? candidate;
    Mutex? roomLock;
    uint roomId;
    int target, failures;
    string? password;
    long nextCheck;
    RoomStateNotification? checkedState;

    // Unity가 실행한 프로세스의 출력 파이프로만 전달한다. 서버 패킷과 닉네임에 의존하지 않는다.
    readonly bool reportToUnity = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("EDEN_UNITY_PID"));
    void ReportRoster()
    {
        if (reportToUnity)
            Console.WriteLine("EDEN_BOTS " + string.Join(",", bots.Select(bot => bot.PlayerId)));
    }

    public void Dispose()
    {
        candidate?.Dispose();
        foreach (var bot in bots) bot.Dispose();
        roomLock?.Dispose();
    }

    public async Task Run()
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (!await PumpBots()) return;
                if (Environment.TickCount64 >= nextCheck)
                {
                    if (bots.Count == 0)
                    {
                        if (!await ObserveLobby()) return;
                    }
                    else if (!await UpdateLobby()) return;
                }
            }
            catch (BotRequestException e) when (roomId != 0 && e.Result == Result.RoomNotFound)
            {
                log.Info($"방 #{roomId} 삭제 확인");
                return;
            }
            catch (BotRequestException e) when (e.Result is Result.RoomFull or Result.GameInProgress
                or Result.NotInRoom or Result.InvalidState)
            {
                // 입장과 동시에 정원 도달, 시작, 강퇴, 방장 변경이 발생할 수 있다.
                log.Info($"입장 보류 {e.Result}");
                ResetCandidate();
                nextCheck = Environment.TickCount64 + 1000;
            }
            catch (Exception e) when (IsConnectionError(e))
            {
                ResetCandidate();
                Retry(e.Message);
            }
            await Task.Delay(25, token);
        }
    }

    static bool IsConnectionError(Exception e) => e is IOException or SocketException or TimeoutException;

    void Retry(string reason)
    {
        if (++failures > 3)
        {
            if (bots.Count == 0) throw new IOException($"연결 재시도 한도 초과. {reason}");
            log.Warn($"추가 연결 재시도 중단. 기존 봇은 유지합니다. {reason}");
            checkedState = bots[0].Room;
            return;
        }
        int seconds = 1 << (failures - 1);
        log.Warn($"{reason} {seconds}초 후 연결 재시도 {failures}/3");
        nextCheck = Environment.TickCount64 + seconds * 1000;
    }

    async Task<bool> PumpBots()
    {
        bool disconnected = false;
        for (int i = bots.Count - 1; i >= 0; i--)
        {
            var bot = bots[i];
            try
            {
                if (await bot.Pump(managed: true)) continue;
            }
            catch (Exception e) when (IsConnectionError(e))
            {
                log.Warn($"봇 #{bot.PlayerId} 연결 오류 {e.Message}");
            }
            if (bot.RoomRemoved) return false;
            if (!bot.Kicked) disconnected = true;
            Remove(bot);
        }
        if (disconnected) Retry("봇 연결 종료");
        return true;
    }

    // 입장한 봇이 없으면 방 상태 알림을 받을 수 없다. 목록 조회용 연결은 좌석을 차지하지 않는다.
    async Task<bool> ObserveLobby()
    {
        candidate ??= await Bot.Connect(options, 1, log, token);
        var summary = await candidate.FindRoom(options.RoomName, roomId == 0 ? options.RoomId : roomId);
        if (roomId == 0)
        {
            roomId = summary.roomId;
            target = options.Target ?? checked((int)summary.maxPlayers);
            if (target > summary.maxPlayers)
                throw new InvalidOperationException($"목표 인원 {target}명이 방 정원 {summary.maxPlayers}명을 초과합니다.");

            // 소유 스레드에 의존하지 않고 핸들을 보관하는 동안 같은 PC의 중복 실행을 막는다.
            string host = options.Host.ToLowerInvariant() is "localhost" or "::1" ? "127.0.0.1" : options.Host.ToLowerInvariant();
            roomLock = new Mutex(false, $"EdenBots-{host}-{options.Port}-{roomId}", out bool first);
            if (!first)
            {
                log.Info($"방 #{roomId} 자동 관리가 이미 실행 중입니다.");
                return false;
            }
            if (summary.hasPassword)
            {
                password = BotOptions.RoomPassword;
                if (string.IsNullOrEmpty(password))
                    throw new InvalidOperationException("비공개 방은 EDEN_ROOM_PASSWORD 환경 변수가 필요합니다.");
            }
            log.Info($"방 #{roomId} 자동 관리 시작. 목표 {target}명, 최대 봇 {options.Count ?? 11}명");
        }
        leaving.Clear();
        if (summary.isPlaying || summary.memberCount >= target)
        {
            nextCheck = Environment.TickCount64 + 1000;
            failures = 0;
        }
        else await JoinCandidate();
        return true;
    }

    async Task<bool> UpdateLobby()
    {
        var room = bots[0].Room;
        if (room == null || room == checkedState) return true;
        // 이전 입퇴장이 반영되기 전의 알림으로 여러 명을 한꺼번에 내보내거나 추가하지 않는다.
        if (room.members.Any(m => leaving.Contains(m.playerId)) ||
            bots.Any(b => !room.members.Any(m => m.playerId == b.PlayerId))) return true;
        leaving.Clear();
        int humans = room.members.Length - bots.Count;
        if (humans == 0)
        {
            log.Info($"방 #{roomId}에 실제 플레이어가 없어 종료합니다.");
            return false;
        }
        if (bots.Any(b => b.Playing))
        {
            ResetCandidate();
            return true;
        }

        int desired = Math.Clamp(target - humans, 0, options.Count ?? 11);
        var owner = bots.Find(b => b.PlayerId == room.ownerId);
        if (owner != null || bots.Count > desired)
        {
            ResetCandidate();
            // 방장이 된 봇부터 빠져 다음 실제 플레이어에게 방장 권한을 넘긴다.
            Remove(owner ?? bots[^1]);
        }
        else if (bots.Count < desired)
        {
            if (candidate == null)
            {
                int slot = Enumerable.Range(1, 11).First(i => bots.All(b => b.Index != i));
                candidate = await Bot.Connect(options, slot, log, token);
                // 연결 중에도 게임이 시작되거나 인원이 바뀔 수 있어 다음 Pump 후에 입장한다.
            }
            else await JoinCandidate();
        }
        else
        {
            ResetCandidate();
            checkedState = room;
            failures = 0;
            log.Info($"방 #{roomId} 실제 플레이어 {humans}명, 봇 {bots.Count}명");
        }
        return true;
    }

    async Task JoinCandidate()
    {
        await candidate!.Join(roomId, password);
        bots.Add(candidate);
        ReportRoster();
        candidate = null;
        checkedState = null;
        failures = 0;
    }

    void ResetCandidate()
    {
        candidate?.Dispose();
        candidate = null;
    }

    void Remove(Bot bot)
    {
        bots.Remove(bot);
        ReportRoster();
        leaving.Add(bot.PlayerId);
        bot.Dispose();
        checkedState = null;
        log.Info($"방 #{roomId} 봇 #{bot.PlayerId} 퇴장");
    }
}
