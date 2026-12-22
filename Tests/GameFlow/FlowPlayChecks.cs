using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Eden.Network;
using Eden.Game;
using Eden.Network.Protocol;
using MemoryPack;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class FlowPlayChecks
{
    const string ScenePath = "Assets/Scenes/ServerScene.unity";
    public static void Run()
    {
        EditorSceneManager.OpenScene(ScenePath);
        SessionState.SetBool("flowCheck", true);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Init()
    {
        EditorApplication.playModeStateChanged += change =>
        {
            if (change == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool("flowCheck", false))
                Test();
        };
    }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
        Debug.Log("PASS " + message);
    }

    static async Task Wait(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(8);
        while (!done())
        {
            if (DateTime.UtcNow >= deadline) throw new TimeoutException();
            await Task.Yield();
        }
    }

    static byte[] Frame<T>(int id, T packet)
    {
        var body = MemoryPackSerializer.Serialize(packet);
        int length = body.Length + 5;
        return new byte[] { (byte)length, (byte)(length >> 8), (byte)id, (byte)(id >> 8),
            (byte)(id >= 3100 || (id >= 1100 && id < 1200) ? 2 : 1) }.Concat(body).ToArray();
    }


    static async void Test()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        int code = 1;
        // 첫 프로젝트 임포트 직후의 추가 도메인 재로드가 비동기 검사를 중단하지 않도록 한다.
        EditorApplication.LockReloadAssemblies();
        try
        {
            await Task.Yield();
            int thread = Environment.CurrentManagedThreadId;
            var flow = GameFlowController.Instance;
            var net = GamePacketHandler.Instance.Network;
            Check(flow && !flow.CanAct && flow.State.Phase == GamePhase.Waiting, "initial");
            var registry = flow.GetComponent<PlayerRegistry>();
            var sync = flow.GetComponent<PlayerStateSync>();
            Check(registry && sync && registry.GetPlayers().Count == 0, "empty persistent registry");
            listener.Start();
            await net.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
            using var peer = await listener.AcceptTcpClientAsync();
            var stream = peer.GetStream();
            var changes = new List<(GameChange Flags, GameState State)>();
            bool main = true;
            flow.StateChanged += (flags, state) =>
            {
                main &= Environment.CurrentManagedThreadId == thread;
                changes.Add((flags, state));
            };
            int raw = 0;
            net.PacketReceived += _ => raw++;
            async Task Send(params byte[][] packets)
            {
                int target = raw + packets.Length;
                var bytes = packets.SelectMany(b => b).ToArray();
                stream.Write(bytes, 0, bytes.Length);
                await Wait(() => raw == target);
            }
            int Count(GameChange flag) => changes.Count(x => (x.Flags & flag) != 0);
            int NonTimerChanges() => changes.Count(x => x.Flags != GameChange.Timer);
            var ids = new uint[] { 0, 2 };
            var scores = new[] { new PlayerScore {playerId = 0, score = 4}, new PlayerScore {playerId = 2, score = 0} };
            byte[] Room(bool playing, uint roomId=7, string nickname="A") => Frame(3001,new RoomStateNotification {
                roomId=roomId,roomName="Test Room",ownerId=0,isPlaying=playing,
                members = new[]{ new RoomMemberInfo {playerId=0, nickname=nickname,colorId=4,faceId=5},
                    new RoomMemberInfo {playerId=2, nickname="B",isReady=playing} } });
            byte[] Start() => Frame(3101,new GameStartedNotification {roomId=7, playerIds=ids});
            byte[] Hand(params uint[] cards) => Frame(3109,new HandUpdatedNotification {
                cards=cards.Select(i => new HandCard {cardInstanceId=i,cardId=CardId.HealCard}).ToArray()});
            byte[] Job(uint round, PlayerJob job = PlayerJob.MAFIA) => Frame(3108,new JobAssignedNotification {
                round=round, job=job, mafiaPlayerIds=job == PlayerJob.MAFIA ? new uint[]{0,2} : Array.Empty<uint>()});
            byte[] Morning(uint round, uint cycle=1) => Frame(3112,new MorningStartedNotification {round=round,cycle=cycle,turnOrder=ids});
            byte[] Turn(uint id,uint seconds=20) => Frame(3113,new TurnStartedNotification {playerId=id,timeLimitSeconds=seconds});
            Task ExpectEndTurn() => ExpectFrame(Frame(1103,new EndTurnRequest()),"EndTurn");
            Task ExpectNoCard() => ExpectFrame(Frame(1105,new UseNoCardNightRequest()),"UseNoCardNight");
            async Task ExpectFrame(byte[] expected, string name)
            {
                await Wait(() => peer.Available >= expected.Length);
                var received = new byte[expected.Length];
                int offset = 0;
                while (offset < received.Length)
                {
                    int read = await stream.ReadAsync(received, offset, received.Length-offset);
                    if (read == 0) throw new InvalidOperationException("early EOF");
                    offset += read;
                }
                Check(expected.SequenceEqual(received) && peer.Available == 0, $"exactly one {name} frame");
            }
            byte[] Night(uint round, uint cycle=1, uint seconds=15) =>
                Frame(3111,new NightStartedNotification {round=round,cycle=cycle,timeLimitSeconds=seconds});
            byte[] Settlement() => Frame(3107,new RoundResultNotification {winnerTeam=Team.Mafia,scores=scores,
                quests=new[]{new QuestResult{playerId=0,questType=QuestType.TargetFaint,bonusScore=3}}});
            await Send(Frame(2008,new SetNicknameResponse {result=Result.InvalidNickname,playerId=2}),
                Frame(3104,new ChatNotification()),Frame(2007,new StartGameResponse()));
            Check(changes.Count == 0, "unrelated packets and failed identity ignored");
            await Send(Frame(2008,new SetNicknameResponse {result=Result.Ok,playerId=0}),Room(false));
            Check(registry.GetPlayers().Count == 0, "lobby does not create game players");
            await Send(Frame(3101,new GameStartedNotification {roomId=7,playerIds=new uint[]{0,2,2}}),
                Room(true),Hand(0,2),Job(0),Morning(1,0),Settlement());
            Check(!flow.State.IsRoundActive && flow.State.Round==0 && flow.State.Cycle==0 &&
                flow.State.Hand.Count==2 && Count(GameChange.Round)==0 && !flow.State.LastRoundResult.HasValue,
                "game start waits for a valid server round");
            await Send(Job(1),
                Frame(3105,new QuestAssignedNotification {questType=QuestType.TargetFaint,targetPlayerId=2}),
                Morning(1),Turn(0),Hand(0,2,4,6));
            var first = flow.State;
            Check(first.RoomId == 7 && first.LocalPlayerId == 0 && first.PlayerIds.SequenceEqual(ids) &&
                first.Members[1].Nickname == "B" && first.Job == PlayerJob.MAFIA &&
                first.Quest.Value.TargetPlayerId==2 && first.MafiaPlayerIds.SequenceEqual(ids), "room, player 0, job and quest");
            Check(registry.TryGetLocalPlayer(out var local) && local.PlayerId == 0 && local.IsLocalPlayer &&
                registry.GetPlayers().Count == 2 && local.Profile.Value.Nickname=="A" &&
                local.PlayerJob == global::Job.PlayerID.Mafia && !local.IsMafiaTeammate &&
                local.PersonalQuest == first.Quest && local.PlayerHands.Count == 0, "local mapping without card objects");
            Check(registry.TryGetPlayer(2,out var remote) && !remote.IsLocalPlayer &&
                remote.IsMafiaTeammate && remote.PlayerJob == global::Job.PlayerID.Unknown &&
                remote.PersonalQuest == null && remote.Profile.Value.Nickname=="B","teammate and private data");
            int updates=0;
            registry.PlayerChanged += _ => updates++;
            await Send(Start(),Room(true),Job(1),
                Frame(3105,new QuestAssignedNotification {questType=QuestType.TargetFaint,targetPlayerId=2}));
            Check(updates==0 && registry.GetPlayers().Count==2 && registry.TryGetLocalPlayer(out var same) &&
                same==local && flow.State.Hand.Count==4 && Count(GameChange.Quest)==1 &&
                Count(GameChange.Job)==1, "duplicate start and assignments ignored");
            Check(first.Hand[0].CardInstanceId==0 && first.Hand.Count==4 && first.Round==1 &&
                first.TurnOrder.SequenceEqual(ids) && first.Cycle==1 && first.IsMyTurn && flow.CanAct &&
                first.TimeLimitSeconds==20 && flow.RemainingSeconds > 0,"morning and turn, hand before job");
            Check(Count(GameChange.GameStarted)==1 && Count(GameChange.Round)==1 && Count(GameChange.Turn)==1 &&
                Count(GameChange.Hand)==2, "one event per change");
            var opening = changes.Single(x => x.Flags.HasFlag(GameChange.Round)).State;
            Check(opening.IsRoundActive && opening.Round==1 && opening.Cycle==0 &&
                opening.Job==PlayerJob.MAFIA && opening.Hand.Count==2 && Count(GameChange.Cycle)==1,
                "first round notification includes the early hand and assigned job");
            Check(flow.TryBeginRequest(out var old) && !flow.CanAct && !flow.TryBeginRequest(out _),"input exclusion");
            int beforeDuplicates = NonTimerChanges();
            await Send(Morning(1),Turn(0),Job(1));
            Check(NonTimerChanges()==beforeDuplicates && flow.State.IsRequestPending && flow.State.StartedAt==first.StartedAt,
                "duplicate morning and turn keep active request and clock");
            await Send(Frame(3110,new DiscardRequiredNotification{count=2}));
            Check(!flow.CanAct && flow.CanDiscard && flow.TryBeginRequest(out _, true),"discard gate");
            await Send(Hand(0,2,4));
            Check(flow.State.DiscardRequired == 1 && flow.CanDiscard,"partial discard");
            await Send(Hand(0,2),Turn(2));
            Check(!flow.CanAct && !flow.CanDiscard && !flow.State.IsMyTurn, "remote turn");
            await Send(Frame(3102,new PlayerEliminatedNotification{playerId=2,reason=EliminateReason.Left}));
            await Send(Frame(3102,new PlayerEliminatedNotification{playerId=2,reason=EliminateReason.Left}));
            Check(!registry.TryGetPlayer(2,out _) && registry.GetPlayers().Count==1 &&
                flow.State.Eliminations.Single()==(2u,EliminateReason.Left) && Count(GameChange.PlayerEliminated)==1 &&
                !flow.State.MafiaPlayerIds.Contains(2u) && local.PayerHp==0 && local.IsLocalPlayer,
                "departure once, zero HP does not remove local player");
            Check(!flow.State.TurnPlayerId.HasValue && flow.State.PlayerIds.Count==1 && flow.State.TurnOrder.Count==1,"elimination");
            flow.enabled = false;
            Time.timeScale=0;
            await Send(Night(1));
            double before = Time.realtimeSinceStartupAsDouble;
            await Wait(() => Time.realtimeSinceStartupAsDouble > before + 0.15);
            flow.enabled = true;
            Check(flow.State.Phase == GamePhase.Night && flow.RemainingSeconds < 14.9 &&
                flow.State.Cycle==1 && flow.CanAct, "queued clock with paused scaled time");
            Time.timeScale = 1;
            Check(flow.TryBeginRequest(out var current),"night input");
            flow.FinishRequest(old);
            Check(flow.State.IsRequestPending,"stale completion");
            flow.FinishRequest(current);
            var load = EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/GameScene.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            await Send(Frame(3106,new QuestCompletedNotification{questType=QuestType.TargetFaint,bonusScore=3}));
            await Wait(() => load.isDone);
            await Task.Yield();
            Check(SceneManager.GetActiveScene().name=="GameScene" && registry.TryGetLocalPlayer(out same) &&
                same==local && local.CompletedQuest == flow.State.CompletedQuest && local.CompletedQuest.HasValue &&
                UnityEngine.Object.FindObjectsByType<PlayerRegistry>().Length == 1, "GameScene sees latest personal quest");
            var back = EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            await Wait(() => back.isDone);
            await Task.Yield();
            Check(UnityEngine.Object.FindObjectsByType<PlayerRegistry>().Length==1 &&
                registry.TryGetLocalPlayer(out same) && same==local, "ServerScene reload keeps a single mapping");
            Check(flow == GameFlowController.Instance && UnityEngine.Object.FindObjectsByType<GameFlowController>().Length==1 &&
                net.IsConnected && flow.State.CompletedQuest.Value.BonusScore==3 && flow.State.Scores.Count==0,
                "persistent controller, quest completion does not add score");
            await Send(Morning(1,2),Turn(0),Night(1,2),Morning(1,3),Turn(0),Night(1,3));
            Check(flow.State.Round==1 && flow.State.Cycle==3 && Count(GameChange.Cycle)==3 &&
                Count(GameChange.Round)==1 && flow.State.Phase==GamePhase.Night && flow.TryBeginRequest(out _),
                "three server cycles do not start another round");
            beforeDuplicates = NonTimerChanges();
            double? nightStart = flow.State.StartedAt;
            await Send(Night(1,3),Morning(1,3),Night(1,2),Morning(1,1));
            Check(NonTimerChanges()==beforeDuplicates && flow.State.IsRequestPending && flow.State.StartedAt==nightStart,
                "duplicate night and older cycles cannot rewind the phase");
            await Send(Settlement(),Hand(101,102),Settlement(),Morning(1,3),Job(1),Night(1,3));
            var result = changes.Single(x => x.Flags.HasFlag(GameChange.RoundResult)).State;
            Check(!flow.State.IsRoundActive && flow.State.Round==1 && flow.State.Cycle==3 &&
                flow.State.Phase==GamePhase.RoundResult && !flow.State.IsRequestPending && !flow.CanAct &&
                flow.State.Hand.Count==2 && flow.State.Job==null && Count(GameChange.Round)==1,
                "settlement once, no advance or loss of next hand");
            await Send(Job(2),Morning(2),Turn(0));
            var second = flow.State;
            Check(result.Phase==GamePhase.RoundResult && result.Hand.Count==0 && result.Job==null &&
                result.LastRoundResult.Value.Quests[0].BonusScore==3 && !result.StartedAt.HasValue &&
                first.Hand.Count==4 && first.TurnPlayerId==0,"frozen snapshots, round reset");
            Check(second.Round==2 && second.Hand[0].CardInstanceId==101 && second.Hand.Count==2 &&
                !second.Quest.HasValue && second.LastRoundResult.Value.Round==1 && second.Scores[0].Score==4 &&
                Count(GameChange.Round)==2 && Count(GameChange.Scores)==1,"next hand preserved and scores replaced");
            Check(local.PersonalQuest==null && local.CompletedQuest==null && local.IsLocalPlayer,
                "quest cleared on settlement without replacing local");
            var nextRound = changes.Last(x => x.Flags.HasFlag(GameChange.Round)).State;
            Check(nextRound.Round==2 && nextRound.Cycle==0 && nextRound.TurnOrder.Count==0 &&
                !nextRound.TurnPlayerId.HasValue && !nextRound.StartedAt.HasValue && nextRound.TimeLimitSeconds==0 &&
                nextRound.DiscardRequired==0 && !nextRound.IsRequestPending && nextRound.LocalPlayerId==0 &&
                nextRound.RoomId==7 && nextRound.Eliminations.Count==1 && nextRound.PlayerIds.Single()==0 &&
                nextRound.Scores.SequenceEqual(result.Scores) && Count(GameChange.Cycle)==4,
                "new round resets transient state and preserves game data");
            beforeDuplicates = NonTimerChanges();
            await Send(Job(1,PlayerJob.DOCTOR),Morning(1,3),Night(1,3));
            Check(NonTimerChanges()==beforeDuplicates && flow.State.IsMyTurn && flow.State.Round==2,
                "late numbered packets from the previous round ignored");
            Check(await Task.Run(() => {
                try { flow.TryBeginRequest(out _); return false; }
                catch (InvalidOperationException) { return true; }
            }), "request from worker rejected");
            var seen = new List<bool>();
            ulong nested = 0;
            void Begin(GameChange flags, GameState s)
            {
                if (flags.HasFlag(GameChange.Phase) && s.Phase==GamePhase.Night)
                    flow.TryBeginRequest(out nested);
            }
            void Observe(GameChange flags, GameState s) => seen.Add(s.IsRequestPending);
            flow.StateChanged += Begin;
            flow.StateChanged += Observe;
            await Send(Night(2));
            flow.StateChanged -= Begin;
            flow.StateChanged -= Observe;
            Check(nested!=0 && seen.SequenceEqual(new[]{false,true}), "nested notifications in order");
            byte[] End(uint[] winners, PlayerScore[] finalScores, uint roomId=7) =>
                Frame(3103,new GameEndedNotification{roomId=roomId,winnerIds=winners,scores=finalScores});
            await Send(End(ids,scores,8));
            Check(flow.State.IsPlaying && flow.State.IsRequestPending && flow.State.FinalResult==null,
                "wrong-room ending ignored");
            await Send(End(new uint[]{0},scores));
            var final=flow.State.FinalResult;
            Check(flow.State.Phase==GamePhase.Ended && flow.State.WinnerIds.Single()==0 && !flow.CanAct &&
                Count(GameChange.GameEnded)==1 && Count(GameChange.Scores)==1 &&
                flow.State.Hand.Count==0 && flow.RemainingSeconds==0 && !flow.State.IsRequestPending &&
                final.RoomId==7 && final.LocalPlayerId==0 && final.Round==2 && !final.IsInterrupted &&
                !final.IsSharedWin && final.TryGetScore(0,out var finalScore) && finalScore==4 &&
                final.RoundResults.Single().Round==1,"single winner and completed round retained separately");
            Check(registry.GetPlayers().Count==0 && !registry.LocalPlayerId.HasValue,"game end unregisters all");
            beforeDuplicates = changes.Count;
            await Send(End(ids,Array.Empty<PlayerScore>()),Room(false,8),Room(true),Start(),
                Job(3),Hand(303),Morning(3),Turn(0),Night(3),Settlement(),
                Frame(3105,new QuestAssignedNotification{questType=QuestType.NeverFaint}));
            Check(!flow.State.IsRoundActive && changes.Count==beforeDuplicates && flow.State.Round==2 &&
                flow.State.Phase==GamePhase.Ended && flow.State.WinnerIds.Single()==0 && flow.State.Hand.Count==0,
                "ended game ignores later progression packets");
            await Send(Room(false),Room(false,7,"New A"),End(ids,scores),Job(3),Hand(303),Night(3),Settlement());
            var lobby=flow.State;
            Check(net.IsConnected && lobby.Phase==GamePhase.Waiting && lobby.RoomId==7 && lobby.RoomOwnerId==0 &&
                lobby.RoomName=="Test Room" && lobby.LocalPlayerId==0 && lobby.Members[0].Nickname=="New A" &&
                lobby.Members[0].ColorId==4 && lobby.Members[0].FaceId==5 && lobby.Members.All(m=>!m.IsReady) &&
                Count(GameChange.GameEnded)==1 && Count(GameChange.ReturnedToRoom)==1 && peer.Available==0,
                "server lobby return once without disconnect or extra room request");
            Check(lobby.Round==0 && lobby.Cycle==0 && lobby.Scores.Count==0 && lobby.WinnerIds.Count==0 &&
                lobby.Eliminations.Count==0 && lobby.RoundResults.Count==0 && lobby.Hand.Count==0 &&
                !lobby.Job.HasValue && !lobby.Quest.HasValue && !lobby.IsRequestPending && !flow.CanAct &&
                lobby.FinalResult==final && final.Members[0].Nickname=="A" && final.WinnerIds.Single()==0,
                "lobby clears game data, result survives roster updates");
            await Send(Start());
            Check(flow.State.LocalPlayerId==0 && flow.State.Round==0 && flow.State.Scores.Count==0 &&
                flow.State.LastRoundResult==null && flow.State.WinnerIds.Count==0 && flow.State.Eliminations.Count==0 &&
                flow.State.FinalResult==null && flow.State.Members[0].Nickname=="New A" && net.IsConnected,
                "new game reset");
            sync.enabled=false;
            await Send(Hand(201),Job(1,PlayerJob.DOCTOR),
                Frame(3105,new QuestAssignedNotification{questType=QuestType.NeverFaint}));
            sync.enabled=true;
            Check(registry.TryGetLocalPlayer(out var doctor) && doctor.PlayerJob==global::Job.PlayerID.Doctor &&
                doctor.PersonalQuest.Value.Type==QuestType.NeverFaint && registry.GetPlayers().Count==2 &&
                flow.State.Hand.Single().CardInstanceId==201, "late binding restores doctor, quest and hand");
            foreach (var pair in new[] { (PlayerJob.POLICE,global::Job.PlayerID.Police),
                (PlayerJob.CITIZEN,global::Job.PlayerID.Citizen) })
            {
                await Send(Frame(3107,new RoundResultNotification {winnerTeam=Team.Citizen,
                    scores=scores,quests=Array.Empty<QuestResult>()}),Hand(202),Job(flow.State.Round+1,pair.Item1));
                Check(doctor.PlayerJob==pair.Item2 && flow.State.Hand.Single().CardInstanceId==202 &&
                    registry.TryGetPlayer(2,out var other) && !other.IsMafiaTeammate,"explicit role " + pair.Item1);
            }
            int roundEvents = Count(GameChange.Round);
            await Send(Night(3,3),Settlement(),Hand(303),
                Frame(3105,new QuestAssignedNotification{questType=QuestType.UseHealCard}),
                Morning(4),Job(4,PlayerJob.DOCTOR),Morning(4));
            Check(Count(GameChange.Round)==roundEvents+1 && flow.State.Round==4 && flow.State.Cycle==1 &&
                flow.State.Phase==GamePhase.Morning && doctor.PlayerJob==global::Job.PlayerID.Doctor &&
                doctor.PersonalQuest.Value.Type==QuestType.UseHealCard && flow.State.Hand.Single().CardInstanceId==303,
                "morning first, early quest and hand preserved, late assignment applied");
            int cycleEvents = Count(GameChange.Cycle);
            await Send(Night(4),Settlement(),Hand(401),Night(5),Job(5,PlayerJob.POLICE),Night(5));
            Check(Count(GameChange.Round)==roundEvents+2 && flow.State.Round==5 && flow.State.Cycle==1 &&
                Count(GameChange.Cycle)==cycleEvents+1 && flow.State.Phase==GamePhase.Night &&
                flow.State.Hand.Single().CardInstanceId==401 &&
                doctor.PlayerJob==global::Job.PlayerID.Police && !doctor.PersonalQuest.HasValue,
                "night first, one transition even with the same cycle number in another round");
            await Send(Morning(5,2),Turn(0),Frame(3110,new DiscardRequiredNotification{count=1}));
            Check(flow.TryBeginRequest(out _,true), "discard request pending before round change");
            await Send(Job(8,PlayerJob.CITIZEN));
            Check(flow.State.Round==8 && Count(GameChange.Round)==roundEvents+3 && flow.State.Cycle==0 &&
                flow.State.DiscardRequired==0 && !flow.State.IsRequestPending && !flow.State.TurnPlayerId.HasValue &&
                flow.State.TurnOrder.Count==0 && !flow.State.StartedAt.HasValue && flow.State.Scores.Count==2 &&
                flow.State.LastRoundResult.Value.Round==4 && registry.TryGetLocalPlayer(out same) && same==doctor,
                "number jump uses server value once without fabricating settlement or intermediate rounds");
            int mornings = Count(GameChange.MorningStarted);
            int evenings = Count(GameChange.MorningEnded);
            await Send(Morning(8),Morning(8));
            Check(Count(GameChange.MorningStarted)==mornings+1 && flow.State.TurnOrder.SequenceEqual(ids) &&
                !flow.State.TurnPlayerId.HasValue && flow.State.SecondsLeft==0 && !await flow.TryEndTurnAsync(),
                "morning waits for explicit turn");
            await Send(Turn(0,13));
            var turnTime = flow.State.StartedAt;
            var gameplay = EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/GameScene.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            await Wait(() => gameplay.isDone);
            Check(flow.State.StartedAt==turnTime && flow.State.IsMyTurn && flow.RemainingSeconds>0 &&
                flow.RemainingSeconds<13 && flow.CanEndTurn, "turn clock survives scene transition");
            var action = doctor.GetComponent<PlayerCardAction>();
            var hand = doctor.GetComponent<PlayerHandManager>();
            var spawner = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Card/Test/CardTestSpawner.prefab");
            var factory = UnityEngine.Object.Instantiate(spawner.GetComponentInChildren<CardFactory>(true),doctor.transform);
            var handRoot = new GameObject("TestHand",typeof(RectTransform)).transform;
            handRoot.SetParent(doctor.transform,false);
            hand.Initialize(factory,handRoot);
            hand.AddCard(CardType.Supply,71);
            hand.AddCard(CardType.Supply,72);
            await Send(Frame(3109,new HandUpdatedNotification {cards=new[]{
                new HandCard {cardInstanceId=71,cardId=CardId.DistributionCard}}}));
            var sending = new TaskCompletionSource<bool>();
            action.Initialize(registry,hand,new CardRequestSender((_,_,_) => sending.Task));
            Check(action.IsWindowOpen && await action.TryUseCardAsync(72)==null,
                "late card initialization opens only server hand IDs");
            var cardSend = action.TryUseCardAsync(71);
            await Wait(() => action.IsSending);
            Check(!flow.CanEndTurn && !await flow.TryEndTurnAsync(), "card send excludes end turn");
            sending.SetResult(true);
            Check((await cardSend)?.Status==CardSendStatus.Sent && flow.CanEndTurn, "card send released");
            await Send(Hand(71,72));
            Check(action.IsWindowOpen, "updated hand grants a new opportunity");
            void StopBeforeWrite(GameChange flags, GameState state)
            {
                if (state.IsEndingTurn) flow.enabled = false;
            }
            flow.StateChanged += StopBeforeWrite;
            bool interrupted = await flow.TryEndTurnAsync();
            flow.StateChanged -= StopBeforeWrite;
            flow.enabled = true;
            Check(!interrupted && !flow.State.IsRequestPending && !flow.State.IsEndingTurn &&
                flow.CanEndTurn && action.IsWindowOpen && peer.Available==0, "canceled end request unlocks input");
            var end = flow.TryEndTurnAsync();
            Check(!await flow.TryEndTurnAsync() && await end && !await flow.TryEndTurnAsync() &&
                flow.State.IsEndingTurn && flow.State.IsRequestPending && flow.State.IsMyTurn &&
                !flow.CanAct && !action.IsWindowOpen, "end turn remains pending after local write");
            await ExpectEndTurn();
            await Send(Frame(2011,new HeartbeatResponse()),Turn(0,13));
            Check(flow.State.IsEndingTurn && flow.State.IsRequestPending && flow.State.StartedAt==turnTime,
                "heartbeat and duplicate turn cannot acknowledge end turn");
            await Send(Frame(3110,new DiscardRequiredNotification{count=2}));
            Check(flow.CanDiscard && !flow.CanAct && !flow.CanEndTurn && !flow.State.IsRequestPending &&
                flow.State.IsEndingTurn && !action.IsWindowOpen && flow.TryBeginRequest(out _,true),
                "discard only after end turn");
            await Send(Frame(3110,new DiscardRequiredNotification{count=2}));
            Check(flow.State.IsRequestPending,"duplicate discard prompt preserves current request");
            await Send(Hand(71));
            Check(flow.State.DiscardRequired==1 && flow.CanDiscard && !flow.CanEndTurn &&
                flow.State.StartedAt==turnTime && flow.TryBeginRequest(out _,true), "partial discard retains turn clock");
            await Send(Hand());
            Check(flow.State.DiscardRequired==0 && !flow.CanDiscard && !flow.CanAct &&
                !await flow.TryEndTurnAsync() && !action.IsWindowOpen,"last discard waits for server turn");
            await Send(Turn(2,7),Frame(3110,new DiscardRequiredNotification{count=1}));
            Check(flow.State.TurnPlayerId==2 && flow.State.TimeLimitSeconds==7 && flow.State.StartedAt!=turnTime &&
                flow.State.SecondsLeft==7 && !flow.State.IsEndingTurn && !flow.CanAct && !flow.CanDiscard &&
                !await flow.TryEndTurnAsync() && !action.IsWindowOpen && peer.Available==0, "opponent timer and input");
            await Send(Night(8),Morning(8,2),Turn(0,2),Hand(71));
            Check(action.IsWindowOpen && Count(GameChange.MorningEnded)==evenings+1 &&
                Count(GameChange.MorningStarted)==mornings+2,"night closes morning and next day opens once");
            var timed = flow.State.StartedAt;
            Time.timeScale = 0;
            await Wait(() => flow.State.SecondsLeft==0);
            Time.timeScale = 1;
            var ticks = changes.Where(x => x.Flags.HasFlag(GameChange.Timer) && x.State.StartedAt==timed)
                .Select(x => x.State.SecondsLeft);
            Check(ticks.SequenceEqual(new uint[]{2,1,0}) && flow.State.IsMyTurn && flow.RemainingSeconds==0 &&
                flow.State.Phase==GamePhase.Morning && !action.IsWindowOpen && !flow.CanAct &&
                !await flow.TryEndTurnAsync() && peer.Available==0,"unscaled countdown expires without advancing or sending");
            await Send(Night(8,2),Morning(8,3),Turn(0,9),Hand(71));
            Check(await flow.TryEndTurnAsync(), "new turn permits another end request");
            await ExpectEndTurn();
            await Send(Night(8,3));
            Check(!flow.State.IsEndingTurn && !flow.State.IsRequestPending && !flow.State.IsMyTurn &&
                !action.IsWindowOpen && !await flow.TryEndTurnAsync() && flow.State.TimeLimitSeconds==15 &&
                flow.CanSubmitNight && flow.State.TurnOrder.Count==0 && !flow.State.TurnPlayerId.HasValue,
                "night replaces turn clock and releases pending end request");
            Check(flow.TryBeginNightCardSubmission(out var cardTicket) &&
                flow.State.NightSubmission==NightSubmission.CardsPending && !flow.CanSubmitNight &&
                !await flow.TryUseNoCardNightAsync() && !flow.TryBeginNightCardSubmission(out _),
                "night card reservation blocks both submission paths");
            flow.FinishRequest(cardTicket);
            Check(flow.State.NightSubmission==NightSubmission.None && flow.CanSubmitNight && !action.IsWindowOpen,
                "aborted card submission releases only night input");
            Check(await flow.TryUseNoCardNightAsync(),"no-card request before settlement");
            await ExpectNoCard();
            await Send(Settlement(),Job(9),Morning(9),Turn(0,9),Hand(71));
            var settled = changes.Last(x => x.Flags.HasFlag(GameChange.RoundResult));
            Check(settled.Flags.HasFlag(GameChange.NightEnded | GameChange.NightSubmissionChanged) &&
                settled.State.NightSubmission==NightSubmission.None && !settled.State.IsRequestPending &&
                settled.State.SecondsLeft==0 && !settled.State.StartedAt.HasValue && action.IsWindowOpen,
                "settlement clears night before next round restores morning action");
            Check(await flow.TryEndTurnAsync(),"new round end request");
            await ExpectEndTurn();
            await Send(Turn(2,6));
            Check(!flow.State.IsEndingTurn && !flow.State.IsRequestPending && flow.State.TurnPlayerId==2 &&
                flow.State.TimeLimitSeconds==6 && !action.IsWindowOpen, "next turn releases pending end request");
            await Send(Frame(3102,new PlayerEliminatedNotification{playerId=2,reason=EliminateReason.Disconnected}));
            Check(flow.State.Eliminations.Single()==(2u,EliminateReason.Disconnected) &&
                !registry.TryGetPlayer(2,out _),"disconnect recorded separately");
            await Send(End(Array.Empty<uint>(),new[]{new PlayerScore{playerId=0,score=12}}));
            Check(flow.State.Phase == GamePhase.Ended && flow.State.WinnerIds.Count == 0 &&
                flow.State.SecondsLeft==0 && !flow.CanEndTurn && !flow.CanAct &&
                flow.State.FinalResult.IsInterrupted && !flow.State.FinalResult.IsSharedWin &&
                flow.State.FinalResult.TryGetScore(0,out finalScore) && finalScore==12 &&
                !flow.State.FinalResult.TryGetScore(2,out _) && flow.State.LastRoundResult.Value.Round==8 &&
                Count(GameChange.MorningEnded)==evenings+4, "interruption closes morning and clears timer");

            byte[] Assign(QuestType type) => Frame(3105,new QuestAssignedNotification{questType=type});
            byte[] Complete(QuestType type, uint bonus) =>
                Frame(3106,new QuestCompletedNotification{questType=type,bonusScore=bonus});
            byte[] Report(Team team, PlayerScore[] totals, params QuestResult[] quests) =>
                Frame(3107,new RoundResultNotification{winnerTeam=team,scores=totals,quests=quests});
            await Send(Room(false),Start(),Job(1,PlayerJob.CITIZEN),Assign(QuestType.NeverFaint),Morning(1),Night(1,3));
            int scoreEvents=Count(GameChange.Scores);
            int completions=Count(GameChange.QuestCompleted);
            int settlements=Count(GameChange.RoundResult);
            Check(!flow.State.TryGetScore(0,out _) && flow.State.RoundResults.Count==0 &&
                flow.State.Quest?.Type==QuestType.NeverFaint && !flow.State.IsQuestCompleted,
                "scores unknown before first server totals");
            await Send(Complete(QuestType.TargetFaint,9));
            Check(!flow.State.IsQuestCompleted && Count(GameChange.QuestCompleted)==completions,
                "different quest cannot complete the current assignment");
            await Send(Complete(QuestType.NeverFaint,7),Assign(QuestType.NeverFaint),Complete(QuestType.NeverFaint,7));
            var privateState=flow.State;
            registry.TryGetLocalPlayer(out var owner);
            registry.TryGetPlayer(2,out var observer);
            Check(privateState.CompletedQuest==(QuestType.NeverFaint,7u) && privateState.Scores.Count==0 &&
                Count(GameChange.Scores)==scoreEvents && Count(GameChange.QuestCompleted)==completions+1 &&
                owner && owner.CompletedQuest==privateState.CompletedQuest && observer && !observer.PersonalQuest.HasValue &&
                !observer.CompletedQuest.HasValue && observer.PlayerJob==global::Job.PlayerID.Unknown,
                "completion fires once, remains private and never credits a local bonus");
            var totals1=new[]{new PlayerScore{playerId=2,score=0},new PlayerScore{playerId=0,score=11}};
            var report1=Report(Team.Citizen,totals1,
                new QuestResult{playerId=0,questType=QuestType.NeverFaint,bonusScore=7});
            await Send(report1,report1,Complete(QuestType.NeverFaint,7),Hand(901),Job(2),
                Assign(QuestType.NeverFaint),Morning(2));
            var firstReport=changes.Last(x=>x.Flags.HasFlag(GameChange.RoundResult));
            var saved=firstReport.State.LastRoundResult.Value;
            Check(firstReport.Flags.HasFlag(GameChange.Scores) && saved.Round==1 &&
                saved.WinnerTeam==Team.Citizen && saved.TryGetQuest(0,out var award) &&
                award==(QuestType.NeverFaint,7u) && !saved.TryGetQuest(2,out _) &&
                flow.State.TryGetScore(0,out var total) && total==11 && flow.State.TryGetScore(2,out total) &&
                total==0 && !flow.State.TryGetScore(99,out _) && Count(GameChange.Scores)==scoreEvents+1 &&
                Count(GameChange.RoundResult)==settlements+1 && Count(GameChange.QuestCompleted)==completions+1,
                "duplicate settlement, ID lookup, zero score and server totals without bonus addition");
            Check(flow.State.Round==2 && flow.State.LastRoundResult.Value.Round==1 &&
                flow.State.Quest?.Type==QuestType.NeverFaint && !flow.State.IsQuestCompleted &&
                !firstReport.State.Quest.HasValue && !firstReport.State.IsQuestCompleted &&
                privateState.IsQuestCompleted && !owner.CompletedQuest.HasValue && flow.State.Hand.Single().CardInstanceId==901,
                "immediate next round preserves report and resets an identical private quest");
            var totals2=new[]{new PlayerScore{playerId=0,score=19},new PlayerScore{playerId=2,score=13}};
            await Send(Night(2,3),Complete(QuestType.NeverFaint,8),Report(Team.Mafia,totals2,
                new QuestResult{playerId=2,questType=QuestType.NoNightSubmit,bonusScore=5},
                new QuestResult{playerId=0,questType=QuestType.NeverFaint,bonusScore=8}),Job(3));
            Check(flow.State.RoundResults.Count==2 && firstReport.State.RoundResults.Count==1 &&
                flow.State.RoundResults[0].TryGetScore(0,out total) && total==11 &&
                flow.State.LastRoundResult.Value.TryGetQuest(2,out award) && award==(QuestType.NoNightSubmit,5u) &&
                !observer.CompletedQuest.HasValue && !observer.PersonalQuest.HasValue &&
                flow.State.TryGetScore(0,out total) && total==19 && flow.State.TryGetScore(2,out total) && total==13 &&
                Count(GameChange.QuestCompleted)==completions+2 && Count(GameChange.Scores)==scoreEvents+2,
                "two immutable public reports and independent repeat quest completion");
            var order=changes.Where(x=>x.Flags.HasFlag(GameChange.QuestCompleted) ||
                x.Flags.HasFlag(GameChange.RoundResult)).TakeLast(2).ToArray();
            Check(order[0].Flags.HasFlag(GameChange.QuestCompleted) && order[0].State.TryGetScore(0,out total) &&
                total==11 && order[1].Flags.HasFlag(GameChange.RoundResult | GameChange.Scores),
                "private completion precedes public settlement in the same receive batch");
            await Send(Report(Team.Citizen,totals2.Reverse().ToArray()),
                Frame(3103,new GameEndedNotification{roomId=7,winnerIds=ids,scores=totals2}));
            Check(flow.State.RoundResults.Count==3 && flow.State.LastRoundResult.Value.Quests.Count==0 &&
                Count(GameChange.RoundResult)==settlements+3 && Count(GameChange.Scores)==scoreEvents+2,
                "reordered and identical totals do not emit score changes or suppress a new settlement");
            var shared=flow.State.FinalResult;
            await Send(Room(false));
            Check(shared==flow.State.FinalResult && shared.IsSharedWin && !shared.IsInterrupted &&
                shared.WinnerIds.SequenceEqual(ids) && shared.RoundResults.Count==3 &&
                shared.Scores.Count==2 && flow.State.Scores.Count==0,"server winner list retained without local ranking");

            await Send(Start(),Room(true),Job(1),Assign(QuestType.NeverFaint),Morning(1),Turn(0),Hand(90));
            registry.TryGetLocalPlayer(out var actor);
            var scope=new GameObject("End selection check");
            scope.SetActive(false);
            var selectionPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Card/Test/CardSelectionTester.prefab");
            var selectionRoot=UnityEngine.Object.Instantiate(selectionPrefab,scope.transform);
            var tester=selectionRoot.GetComponent<CardSelectionTester>();
            tester.enabled=false;
            if(UnityEngine.EventSystems.EventSystem.current!=null)
                selectionRoot.GetComponentInChildren<UnityEngine.EventSystems.EventSystem>(true).gameObject.SetActive(false);
            scope.SetActive(true);
            await Awaitable.NextFrameAsync();
            var activeHand=actor.GetComponent<PlayerHandManager>();
            activeHand.Initialize(selectionRoot.GetComponentInChildren<CardFactory>(true),selectionRoot.transform);
            activeHand.AddCard(CardType.Heal,90);
            var activeAction=actor.GetComponent<PlayerCardAction>();
            activeAction.Initialize(registry,activeHand,tester.MockSender);
            var choosing=activeAction.TryUseCardAsync(90);
            Check(activeAction.IsSelecting && !choosing.IsCompleted,"real target selection in progress");
            int ends=Count(GameChange.GameEnded);
            int returns=Count(GameChange.ReturnedToRoom);
            await Send(End(Array.Empty<uint>(),scores),Room(false),Start(),Room(true),Job(1),Morning(1),Turn(0));
            await Wait(()=>choosing.IsCompleted);
            Check(choosing.IsCanceled && !activeAction.IsWindowOpen && activeHand.PlayerHands.Count==0 &&
                tester.MockSender.AttemptCount==0 && Count(GameChange.GameEnded)==ends+1 &&
                Count(GameChange.ReturnedToRoom)==returns+1,"end cancels selection and clears external hand without sending");
            UnityEngine.Object.Destroy(scope);
            Check(registry.TryGetLocalPlayer(out var replacement) && replacement!=actor &&
                flow.State.FinalResult==null && !flow.State.Quest.HasValue && flow.CanEndTurn,
                "same batch restart creates fresh player and input");
            Check(flow.TryBeginRequest(out var fresh),"new game accepts a fresh ticket");
            flow.FinishRequest(nested);
            Check(flow.State.IsRequestPending,"previous game's request cannot release a new ticket");
            await Send(End(new uint[]{0},scores),Room(false));
            flow.FinishRequest(fresh);
            Check(flow.State.Phase==GamePhase.Waiting && !flow.State.IsRequestPending && net.IsConnected,
                "late completion cannot restore input in lobby");

            int nights = Count(GameChange.NightStarted);
            int dawns = Count(GameChange.NightEnded);
            await Send(Start(),Job(1),Assign(QuestType.NoNightSubmit),Morning(1),Turn(0),Hand(80));
            Check(flow.State.RoundResults.Count==0 && flow.State.LastRoundResult==null &&
                !flow.State.TryGetScore(0,out _) && !flow.State.IsQuestCompleted,"new game clears report history");
            Check(!flow.CanSubmitNight && !await flow.TryUseNoCardNightAsync() &&
                !flow.TryBeginNightCardSubmission(out _) && peer.Available==0,"morning rejects night requests");
            await Send(Night(1,1,11));
            var firstNight = flow.State;
            Check(firstNight.Phase==GamePhase.Night && firstNight.Round==1 && firstNight.Cycle==1 &&
                firstNight.TimeLimitSeconds==11 && firstNight.SecondsLeft==11 && flow.CanSubmitNight &&
                Count(GameChange.NightStarted)==nights+1 && !firstNight.IsMyTurn &&
                !flow.CanDiscard && !flow.CanEndTurn,"night uses server time and clears morning input");
            void InterruptNight(GameChange flags, GameState state)
            {
                if (state.NightSubmission==NightSubmission.NoCardPending) flow.enabled=false;
            }
            flow.StateChanged += InterruptNight;
            bool sent = await flow.TryUseNoCardNightAsync();
            flow.StateChanged -= InterruptNight;
            flow.enabled=true;
            Check(!sent && flow.CanSubmitNight && !flow.State.IsRequestPending &&
                flow.State.NightSubmission==NightSubmission.None && peer.Available==0,
                "interrupted no-card request rolls back the matching ticket");
            int submissions = Count(GameChange.NightSubmissionChanged);
            var noCard = flow.TryUseNoCardNightAsync();
            Check(!await flow.TryUseNoCardNightAsync() && await noCard && !await flow.TryUseNoCardNightAsync() &&
                !flow.TryBeginRequest(out _) && !flow.TryBeginNightCardSubmission(out _) &&
                flow.State.NightSubmission==NightSubmission.NoCardPending && flow.State.IsRequestPending &&
                !flow.CanAct && !flow.CanSubmitNight, "one pending no-card request, no local confirmation");
            await ExpectNoCard();
            flow.FinishRequest(cardTicket);
            await Send(Night(1,1,99),Hand(81),Frame(2011,new HeartbeatResponse()),
                Frame(3106,new QuestCompletedNotification{questType=QuestType.NoNightSubmit,bonusScore=1}));
            Check(flow.State.NightSubmission==NightSubmission.NoCardPending && flow.State.IsRequestPending &&
                flow.State.StartedAt==firstNight.StartedAt && flow.State.TimeLimitSeconds==11 &&
                Count(GameChange.NightStarted)==nights+1 && Count(GameChange.NightSubmissionChanged)==submissions+1,
                "duplicate night, stale ticket, hand, heartbeat and quest are not submission acknowledgements");
            await Send(Morning(1,2));
            Check(flow.State.Phase==GamePhase.Morning && flow.State.NightSubmission==NightSubmission.None &&
                !flow.State.IsRequestPending && !flow.CanAct && !flow.State.StartedAt.HasValue &&
                Count(GameChange.NightEnded)==dawns+1 && Count(GameChange.NightSubmissionChanged)==submissions+2,
                "next morning closes night once and waits for turn");
            await Send(Turn(2),Night(1,2,1));
            Time.timeScale=0;
            await Wait(() => flow.State.SecondsLeft==0);
            Time.timeScale=1;
            Check(flow.State.Phase==GamePhase.Night && !flow.CanSubmitNight && !flow.CanAct &&
                !await flow.TryUseNoCardNightAsync() && !flow.TryBeginNightCardSubmission(out _) &&
                Count(GameChange.NightEnded)==dawns+1 && peer.Available==0,"night expiry only closes input");
            await Send(Morning(1,3),Night(1,3,1));
            Check(await flow.TryUseNoCardNightAsync(),"fresh night permits no-card request");
            await ExpectNoCard();
            await Wait(() => flow.State.SecondsLeft==0);
            Check(flow.State.NightSubmission==NightSubmission.NoCardPending && flow.State.IsRequestPending &&
                Count(GameChange.NightEnded)==dawns+2,"timeout cannot confirm or clear pending submission");
            await Send(Frame(3103,new GameEndedNotification{roomId=7,winnerIds=ids,scores=scores}));
            Check(flow.State.Phase==GamePhase.Ended && !flow.State.IsRequestPending &&
                flow.State.NightSubmission==NightSubmission.None && !flow.State.StartedAt.HasValue &&
                !flow.CanSubmitNight && Count(GameChange.NightEnded)==dawns+3,"game end clears pending night");
            await Send(Room(false),Start(),Morning(1),Night(1));
            Check(flow.TryBeginNightCardSubmission(out _),"night card reservation before elimination");
            await Send(Frame(3102,new PlayerEliminatedNotification{playerId=0,reason=EliminateReason.Left}));
            Check(flow.State.Phase==GamePhase.Night && !flow.State.IsRequestPending && !flow.CanSubmitNight &&
                flow.State.NightSubmission==NightSubmission.None && !await flow.TryUseNoCardNightAsync(),
                "elimination locks local night input without ending the phase");
            await Send(Frame(2004,new ExitRoomResponse{result=Result.Ok}));
            Check(flow.State.RoomId==null && flow.State.PlayerIds.Count==0 && flow.State.LocalPlayerId==0,"room exit");
            await Send(Room(false),Start(),Morning(1),Night(1));
            Check(await flow.TryUseNoCardNightAsync(),"no-card request with no cards before remote EOF");
            await ExpectNoCard();
            ends=Count(GameChange.GameEnded);
            peer.Client.Shutdown(SocketShutdown.Send);
            await Wait(() => flow.State.Phase==GamePhase.Waiting);
            Check(!net.IsConnected && !flow.State.IsRequestPending && !flow.CanSubmitNight &&
                flow.State.NightSubmission==NightSubmission.None && flow.State.SecondsLeft==0 &&
                registry.GetPlayers().Count==0 && Count(GameChange.NightEnded)==dawns+5 &&
                Count(GameChange.GameEnded)==ends && Count(GameChange.Disconnected)==1 && flow.State.FinalResult==null,
                "remote EOF clears night without inventing an interruption result");
            await net.ConnectAsync("127.0.0.1",((IPEndPoint)listener.LocalEndpoint).Port);
            using var lastPeer=await listener.AcceptTcpClientAsync();
            bool closed=false;
            net.Disconnected+=_=>closed=true;
            flow.enabled=false;
            var closingPackets=new[]{Frame(2008,new SetNicknameResponse{result=Result.Ok,playerId=0}),
                Room(false),Start(),Job(1),End(ids,scores),Room(false)}.SelectMany(p=>p).ToArray();
            lastPeer.GetStream().Write(closingPackets,0,closingPackets.Length);
            lastPeer.Client.Shutdown(SocketShutdown.Send);
            await Wait(()=>closed);
            flow.enabled=true;
            Check(flow.State.FinalResult?.IsSharedWin==true && flow.State.RoomId==null &&
                flow.State.LocalPlayerId==null && Count(GameChange.GameEnded)==ends+1 &&
                changes.TakeLast(3).Select(x=>x.Flags).Zip(new[]{GameChange.GameEnded,GameChange.ReturnedToRoom,
                    GameChange.Disconnected},(flags,expected)=>flags.HasFlag(expected)).All(ok=>ok),
                "queued result and lobby handled before EOF, final result survives remote close");
            net.Disconnect();
            Check(main && flow.State.LocalPlayerId==null && flow.State.Phase==GamePhase.Waiting &&
                flow.State.FinalResult==null,"main thread and session reset");
            await PlayerCardIntegrationChecks.CheckAsync();
            Check(true, "existing player hand checks");
            await PlayerTargetChecks.CheckAsync();
            Check(true, "existing player target checks");
            await PlayerCardActionChecks.CheckAsync();
            Check(true, "existing player action checks");
            code=0;
        }
        catch(Exception ex) { Debug.LogException(ex); }
        finally
        {
            Time.timeScale=1;
            listener.Stop();
            SessionState.SetBool("flowCheck",false);
            EditorApplication.UnlockReloadAssemblies();
            Debug.Log("FLOW PLAY COMPLETE "+code);
            EditorApplication.Exit(code);
        }
    }
}
