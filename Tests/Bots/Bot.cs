using Eden.Network;
using Eden.Network.Protocol;
using static Eden.Network.Protocol.CardId;

sealed class BotRequestException(string name, Result result) : InvalidOperationException($"{name} {result}")
{
    public Result Result { get; } = result;
}

sealed class Bot(TcpSession session, int index, string mode, int seed, int delay, RunLog log,
    CancellationToken token) : IDisposable
{
    readonly string name = $"Bot{index:00}";
    readonly Random random = new(unchecked(seed + index));
    readonly HashSet<uint> standing = [];
    HandCard[] hand = [];
    PlayerJob job;
    uint id, owner, cycle;
    bool waitingForDraw, night, readyAfterGame;
    (CardId Card, uint Target)? pendingMorning;
    long actAt = long.MaxValue, checkAt = long.MaxValue, progressBy = long.MaxValue;
    public int Turns { get; private set; }
    public int Nights { get; private set; }
    public uint PlayerId => id;
    public int Index => index;
    public RoomStateNotification? Room { get; private set; }
    public bool Playing { get; private set; }
    public bool RoomRemoved { get; private set; }
    public bool Kicked { get; private set; }
    // 정산과 다음 라운드 시작이 한 번의 Pump에서 처리돼도 자동 검사가 첫 정산을 놓치지 않는다.
    public bool FirstRoundComplete { get; private set; }

    public static async Task<Bot> Connect(BotOptions options, int index, RunLog log, CancellationToken token)
    {
        var connection = await TcpSession.ConnectAsync(options.Host, options.Port, token, enableHeartbeat: true);
        var bot = new Bot(connection, index, options.Mode, options.Seed, options.DelayMs, log, token);
        try
        {
            await bot.Login(options.Auto ? Environment.GetEnvironmentVariable($"EDEN_BOT_NAME_{index}") : null);
            return bot;
        }
        catch
        {
            bot.Dispose();
            throw;
        }
    }

    public void Dispose() => session.Dispose();

    async Task Send(IRequest request)
    {
        log.Packet(name, "->", request);
        try
        {
            await session.SendAsync(request).WaitAsync(TimeSpan.FromSeconds(5), token);
        }
        catch (Exception e) when (!token.IsCancellationRequested && !session.IsConnected)
        {
            throw new IOException($"{name} 송신 중 연결 종료", e);
        }
    }

    bool Read(out IServerPacket packet)
    {
        if (!session.TryDequeue(out packet)) return false;
        log.Packet(name, "<-", packet);
        switch (packet)
        {
            case RoomStateNotification state:
                Room = state;
                owner = state.ownerId;
                Playing = state.isPlaying;
                break;
            case GameStartedNotification: Playing = true; break;
            // 정산 뒤 대기실 상태를 받아야 다시 인원을 조정할 수 있다.
            case RoomRemovedNotification: RoomRemoved = true; break;
            case KickedNotification: Kicked = true; break;
        }
        return true;
    }

    // 대기실에선 한 번에 한 요청만 보낸다. 게임 시작 후에는 모든 알림을 순서대로 처리한다.
    async Task<T> Receive<T>() where T : IServerPacket
    {
        long until = Environment.TickCount64 + 10000;
        while (Environment.TickCount64 < until)
        {
            while (Read(out var packet))
            {
                if (packet is T response) return response;
                if (RoomRemoved || Kicked)
                    throw new BotRequestException(name, RoomRemoved ? Result.RoomNotFound : Result.NotInRoom);
            }
            if (!session.IsConnected) throw new IOException($"{name} 연결 종료", session.DisconnectError);
            await Task.Delay(15, token);
        }
        throw new TimeoutException($"{name} {typeof(T).Name} 응답 없음");
    }

    void Check(Result result)
    {
        if (result != Result.Ok) throw new BotRequestException(name, result);
    }

    async Task Login(string? nickname)
    {
        await Send(new SetNicknameRequest { nickname = string.IsNullOrWhiteSpace(nickname) ? name : nickname });
        var login = await Receive<SetNicknameResponse>();
        Check(login.result);
        id = login.playerId;
        uint look = (uint)index + 1;
        await Send(new CustomizeCharacterRoomRequest { colorId = look, faceId = look, hatId = (uint)index });
        Check((await Receive<CustomizeCharacterResponse>()).result);
    }

    public async Task<RoomSummary> FindRoom(string? roomName, uint? roomId)
    {
        await Send(new GetAllRoomRequest());
        List<RoomSummary> matches = [];
        GetAllRoomResponse page;
        do
        {
            page = await Receive<GetAllRoomResponse>();
            matches.AddRange(page.rooms.Where(r => roomId.HasValue ? r.roomId == roomId : r.roomName == roomName));
        } while (!page.isLast);
        if (roomId.HasValue && matches.Count == 0)
            throw new BotRequestException($"방 #{roomId}", Result.RoomNotFound);
        if (matches.Count != 1)
            throw new InvalidOperationException($"같은 이름의 방이 {matches.Count}개입니다. 서버 주소와 고유한 방 이름을 확인하세요.");
        return matches[0];
    }

    public async Task Join(uint room, string? password)
    {
        await Send(new JoinRoomRequest { roomId = room, password = password });
        Check((await Receive<JoinRoomResponse>()).result);
        await Send(new ReadyRequest { isReady = true });
        Check((await Receive<ReadyResponse>()).result);
        log.Info($"{name} #{id} 준비");
    }

    public async Task Create(string room, string password)
    {
        await Send(new CreateRoomRequest { roomName = room, password = password, maxPlayers = 6,
            specialRole = new SpecialRole { mafiaCount = 1, policeCount = 1, doctorCount = 1 } });
        Check((await Receive<CreateRoomResponse>()).result);
    }

    public async Task Start(uint room)
    {
        await Send(new StartGameRequest { roomId = room });
        Check((await Receive<StartGameResponse>()).result);
    }

    public async Task<bool> Pump(bool managed = false)
    {
        while (Read(out var packet))
        {
            if (packet is KickedNotification or RoomRemovedNotification)
            {
                log.Info($"{name} {packet.GetType().Name}");
                return false;
            }
            if (!managed && packet is RoomStateNotification && owner == id && index != 0)
            {
                log.Info($"{name} 방장 위임으로 퇴장");
                return false;
            }
            await Handle(packet);
        }
        if (!session.IsConnected)
        {
            log.Warn($"{name} 연결 종료 {session.DisconnectError}");
            return false;
        }
        long now = Environment.TickCount64;
        if (now >= actAt)
        {
            actAt = long.MaxValue;
            var request = ChooseAction();
            if (!night) Turns++;
            await Send(request);
            // 밤 패스에는 별도 응답이 없다.
            if (request is not UseNoCardNightRequest) checkAt = now + 5000;
        }
        if (now >= checkAt)
        {
            if (pendingMorning.HasValue)
            {
                // 서버가 잘못된 카드 요청을 응답 없이 거절할 수 있다. 재사용하지 않고 턴만 넘긴다.
                log.Warn($"{name} 5초간 낮 카드 결과 없음. 턴 종료 요청");
                await EndMorningTurn();
            }
            else
            {
                log.Warn($"{name} 행동 후 5초간 손패/턴 갱신 없음");
                checkAt = long.MaxValue;
            }
        }
        if (now >= progressBy)
        {
            log.Warn($"{name} 30초간 게임 진행 알림 없음");
            progressBy = long.MaxValue;
        }
        return true;
    }

    async Task EndMorningTurn()
    {
        pendingMorning = null;
        await Send(new EndTurnRequest());
        checkAt = Environment.TickCount64 + 5000;
    }

    void UpdatePlayers(PlayerHp[] hps)
    {
        standing.Clear();
        foreach (var hp in hps)
            if (hp.hp > 0) standing.Add(hp.playerId);
    }

    async Task Handle(IServerPacket packet)
    {
        if (packet is GameStartedNotification or RoundStartedNotification or MorningStartedNotification
            or TurnStartedNotification or NightStartedNotification or NightResultNotification
            or RoundResultNotification or GameEndedNotification)
        {
            waitingForDraw = night = false;
            pendingMorning = null;
            actAt = checkAt = long.MaxValue;
            progressBy = Environment.TickCount64 + 30000;
            if (index == 1 && packet is not TurnStartedNotification)
                log.Info(packet switch
                {
                    MorningStartedNotification p => $"{p.round}라운드 {p.cycle}일차 낮",
                    NightStartedNotification p => $"{p.round}라운드 {p.cycle}일차 밤",
                    RoundResultNotification p => $"라운드 정산 {p.winnerTeam}",
                    GameEndedNotification => "게임 종료. 다음 게임 준비",
                    _ => packet.GetType().Name
                });
        }

        switch (packet)
        {
            case RoundStartedNotification p:
                UpdatePlayers(p.hps);
                break;
            case JobAssignedNotification p:
                job = p.job;
                break;
            case MorningStartedNotification p:
                cycle = p.cycle;
                standing.Clear();
                standing.UnionWith(p.turnOrder);
                break;
            case TurnStartedNotification p:
                // 서버는 턴 시작을 먼저 보내고 드로우가 반영된 손패를 따로 보낸다.
                waitingForDraw = p.playerId == id;
                if (waitingForDraw) checkAt = Environment.TickCount64 + 5000;
                break;
            case HandUpdatedNotification p:
                hand = p.cards;
                // 낮에는 손패보다 나중에 오는 사용 결과까지 기다린다.
                if (!pendingMorning.HasValue) checkAt = long.MaxValue;
                if (waitingForDraw)
                {
                    waitingForDraw = false;
                    actAt = Environment.TickCount64 + delay;
                }
                break;
            case MorningCardUsedNotification p when p.playerId == id &&
                pendingMorning == (p.cardId, p.targetPlayerId):
                // 공격 승인 직후에는 방어 대기 중이라 서버가 턴 종료를 받지 않는다.
                if (p.cardId == AttackCard) checkAt = Environment.TickCount64 + 5000;
                else await EndMorningTurn();
                break;
            case AttackGuardGuideNotification:
                var defense = mode == "pass" ? null : hand.FirstOrDefault(c => c.cardId == DefenseCard);
                await Send(new GuardAttackMorningRequest { useDefense = defense != null, cardInstanceId = defense?.cardInstanceId });
                break;
            case MorningAttackResultNotification p:
                if (p.targetHp == 0) standing.Remove(p.targetPlayerId);
                if (p.attackerId == id && pendingMorning == (AttackCard, p.targetPlayerId))
                    await EndMorningTurn();
                break;
            case PlayerEliminatedNotification p:
                standing.Remove(p.playerId);
                // 방어 중 대상이 퇴장하면 서버는 공격 결과 없이 턴을 재개한다.
                if (pendingMorning == (AttackCard, p.playerId)) await EndMorningTurn();
                break;
            case DiscardRequiredNotification p:
                pendingMorning = null;
                if (p.count == 0 || p.count > hand.Length)
                    log.Warn($"{name} 잘못된 버리기 요구 {p.count}/{hand.Length}");
                else
                {
                    await Send(new DiscardCardRequest { cardInstanceIds = hand.Take((int)p.count).Select(c => c.cardInstanceId).ToArray() });
                    checkAt = Environment.TickCount64 + 5000;
                }
                break;
            case NightStartedNotification when standing.Contains(id):
                night = true;
                actAt = Environment.TickCount64 + delay;
                break;
            case NightResultNotification p:
                UpdatePlayers(p.hps);
                Nights++;
                break;
            case RoundResultNotification:
                FirstRoundComplete = true;
                break;
            case GameEndedNotification:
                progressBy = long.MaxValue;
                // 종료 직후 방장이 바뀔 수 있으므로 서버의 대기실 상태를 먼저 확인한다.
                readyAfterGame = index != 0;
                break;
            case RoomStateNotification { isPlaying: false } when readyAfterGame:
                readyAfterGame = false;
                if (owner != id) await Send(new ReadyRequest { isReady = true });
                break;
            case ReadyResponse p when p.result != Result.Ok:
                log.Warn($"{name} 재준비 실패 {p.result}");
                break;
        }
    }

    IRequest ChooseAction()
    {
        var others = standing.Where(player => player != id).Order().ToArray();
        uint Target() => mode == "attack" && others.Contains(owner) ? owner : others[random.Next(others.Length)];
        IRequest Pass() => night ? new UseNoCardNightRequest() : new EndTurnRequest();

        if (mode == "pass" || hand.Length == 0) return Pass();
        if (night && job == PlayerJob.POLICE && others.Length > 0)
            return new UsePoliceActiveRequest { discardCardInstanceId = hand[0].cardInstanceId, targetPlayerId = Target() };
        // 섞어 쓰기 모드에서는 매 사이클 다른 봇이 패스해 버리기와 미제출도 재현한다.
        if (mode == "mixed" && (index + cycle + (night ? 1 : 0)) % 5 == 0) return Pass();

        var choices = hand.Where(c => c.cardId switch
        {
            AttackCard or LootCard => others.Length > 0,
            DefenseCard => night,
            HealCard or DistributionCard => true,
            _ => false
        }).ToArray();
        if (choices.Length == 0) return Pass();
        var card = (mode == "attack" ? choices.FirstOrDefault(c => c.cardId == AttackCard) : null)
            ?? choices[random.Next(choices.Length)];
        var use = new CardUseData
        {
            cardInstanceId = card.cardInstanceId,
            targetPlayerId = card.cardId switch
            {
                AttackCard or LootCard => Target(),
                HealCard => id,
                _ => 0
            }
        };
        if (night) return new UseCardNightRequest { cardDatas = [use] };
        pendingMorning = (card.cardId, use.targetPlayerId);
        return new UseCardMorningRequest { cardDatas = [use] };
    }
}
