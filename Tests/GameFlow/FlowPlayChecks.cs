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
using UnityEngine.UI;
using UnityEngine.EventSystems;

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
            byte[] HandSnapshot(params (uint Id, CardId Type)[] cards) => Frame(3109, new HandUpdatedNotification
            {
                cards = cards.Select(card => new HandCard { cardInstanceId = card.Id, cardId = card.Type }).ToArray()
            });
            byte[] Hand(params uint[] cards) => HandSnapshot(cards.Select(id => (id, CardId.HealCard)).ToArray());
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
                GameFlowController.Instance.GetComponent<PlayerRegistry>() == registry,
                "GameScene sees latest personal quest from the persistent registry");
            var visuals = UnityEngine.Object.FindAnyObjectByType<DayNightVisualController>();
            float Vignette() => GameObject.Find("Vignette").GetComponent<Image>().color.a;
            Check(visuals && !visuals.IsTransitioning && Mathf.Approximately(Vignette(), .4f),
                "scene entry during night immediately applies the latest phase");
            visuals.ApplyMorning();
            visuals.TransitionToMorning();
            Check(!visuals.IsTransitioning && Mathf.Approximately(Vignette(), .4f) && flow.State.Phase == GamePhase.Night,
                "offline preview cannot override a live night");
            var handView = UnityEngine.Object.FindFirstObjectByType<PlayerHandView>();
            var localHand = local.GetComponent<PlayerHandManager>();
            Check(localHand.IsInitialized && localHand.PlayerHands.Select(card => card.CardInstanceId).SequenceEqual(new uint[] { 0, 2 }) &&
                handView.PlayerHand.SequenceEqual(localHand.PlayerHands), "hand received before scene initialization is applied on scene entry");
            var earlyCard = localHand.PlayerHands[0];
            var back = EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            await Wait(() => back.isDone);
            await Task.Yield();
            Check(UnityEngine.Object.FindObjectsByType<PlayerRegistry>().Length==1 &&
                registry.TryGetLocalPlayer(out same) && same==local, "ServerScene reload keeps a single mapping");
            Check(earlyCard == null && !localHand.IsInitialized && localHand.PlayerHands.Count == 0 && flow.State.Hand.Count == 2,
                "scene unload releases hand objects and keeps the server snapshot");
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
            byte[] SupplyHand(params uint[] cards) => HandSnapshot(cards.Select(id => (id, CardId.DistributionCard)).ToArray());
            await Send(Turn(0,13), SupplyHand(71));
            var turnTime = flow.State.StartedAt;
            var gameplay = EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/GameScene.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            await Wait(() => gameplay.isDone);
            Check(!visuals, "old scene released its visual controller");
            visuals = UnityEngine.Object.FindAnyObjectByType<DayNightVisualController>();
            Check(visuals && !visuals.IsTransitioning && Mathf.Approximately(Vignette(), .25f),
                "morning re-entry restores the current view without replaying a transition");
            Check(flow.State.StartedAt==turnTime && flow.State.IsMyTurn && flow.RemainingSeconds>0 &&
                flow.RemainingSeconds<13 && flow.CanEndTurn, "turn clock survives scene transition");
            var action = doctor.GetComponent<PlayerCardAction>();
            var hand = doctor.GetComponent<PlayerHandManager>();
            var original = hand.PlayerHands.Single();
            Check(registry.TryGetPlayer(2, out same) && !same.GetComponent<PlayerHandManager>().IsInitialized &&
                same.PlayerHands.Count == 0, "hand snapshot does not create a remote player's cards");
            Check(action.IsWindowOpen && await action.TrySelectCardAsync(72) == null,
                "late card initialization opens only server hand IDs");
            Check((await action.TrySelectCardAsync(71))?.CardInstanceId == 71 && await action.TrySelectCardAsync(71) == null &&
                flow.CanEndTurn && peer.Available == 0, "card choice is staged without sending and rejects duplicate IDs");
            await Send(SupplyHand(71,72));
            var drawn = hand.PlayerHands[1];
            Check(action.IsWindowOpen && action.Selections.Count == 1 && hand.PlayerHands[0] == original && drawn.CardInstanceId == 72,
                "draw keeps existing card and creates only the new instance");
            int handChanges = Count(GameChange.Hand);
            await Send(SupplyHand(71,72));
            Check(hand.PlayerHands[0] == original && hand.PlayerHands[1] == drawn && Count(GameChange.Hand) == handChanges,
                "repeated snapshot keeps the same objects without a hand change");

            foreach (var bad in new[] { SupplyHand(71,71), HandSnapshot((71, (CardId)99)), Hand(71) })
            {
                await Send(bad);
                Check(hand.PlayerHands.Count == 2 && hand.PlayerHands[0] == original && hand.PlayerHands[1] == drawn &&
                    flow.State.Hand.Count == 2 && !action.IsWindowOpen && action.Selections.Count == 0,
                    "invalid snapshot preserves the hand and clears selections");
                await Send(SupplyHand(71,72));
                Check(action.IsWindowOpen && hand.PlayerHands[0] == original && hand.PlayerHands[1] == drawn,
                    "valid snapshot restores input without recreating retained cards");
            }

            var sceneFactory = UnityEngine.Object.FindFirstObjectByType<CardFactory>();
            var prefabsField = typeof(CardFactory).GetField("_prefabs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var prefabs = (Array)prefabsField.GetValue(sceneFactory);
            var configured = (Array)prefabs.Clone();
            var defense = prefabs.GetValue((int)CardType.Defense);
            defense.GetType().GetField("Prefab").SetValue(defense, null);
            prefabs.SetValue(defense, (int)CardType.Defense);
            var nextHand = HandSnapshot((71, CardId.DistributionCard), (73, CardId.AttackCard), (74, CardId.DefenseCard), (75, CardId.HealCard));
            try
            {
                await Send(nextHand);
                Check(hand.PlayerHands.Count == 2 && hand.PlayerHands[0] == original && hand.PlayerHands[1] == drawn &&
                    !hand.TryGetCard(73, out _) && !action.IsWindowOpen, "failed card creation rolls back staged additions and retains old cards");
            }
            finally { prefabsField.SetValue(sceneFactory, configured); }
            await Send(nextHand);
            Check(hand.PlayerHands.Count == 4 && hand.PlayerHands[0] == original && action.IsWindowOpen &&
                (drawn == null || !drawn.gameObject.activeSelf), "same snapshot retries failed rendering and removes missing card on success");

            var attack = hand.PlayerHands[1];
            var hud = UnityEngine.Object.FindAnyObjectByType<GameHud>();
            var drops = hud.GetComponent<CardDropResolver>();
            var controls = hud.transform.Find("Hud/SafeArea/Actions");
            var finish = controls.Find("SkipButton").GetComponent<Button>();
            var discard = controls.Find("DiscardConfirm").GetComponent<Button>();
            var profile = (RectTransform)hud.GetComponentInChildren<ProfileCardView>().transform;
            Vector2 myself = Camera.main.WorldToScreenPoint(profile.TransformPoint(profile.rect.center));
            var bodyBounds = SeatBoard.Current.Find(2).GetComponentsInChildren<SpriteRenderer>().Single(x => x.name == "Body").bounds;
            Vector2 opponent = Camera.main.WorldToScreenPoint(bodyBounds.center + Vector3.up * bodyBounds.extents.y * .66f);
            var pointer = new PointerEventData(EventSystem.current) { pointerId = 42 };
            void BeginDrop(Card card, bool allowed = true)
            {
                pointer.position = myself;
                pointer.eligibleForClick = true;
                ExecuteEvents.Execute(card.gameObject, pointer, ExecuteEvents.beginDragHandler);
                Check(drops.IsDragging == allowed && (!allowed || !pointer.eligibleForClick), $"drag {card.CardType} allowed={allowed}");
            }
            void Release(Card card, Vector2 point)
            {
                pointer.position = point;
                ExecuteEvents.Execute(card.gameObject, pointer, ExecuteEvents.dragHandler);
                ExecuteEvents.Execute(card.gameObject, pointer, ExecuteEvents.endDragHandler);
                ExecuteEvents.Execute(card.gameObject, pointer, ExecuteEvents.endDragHandler);
                Check(!drops.IsDragging && !hud.transform.Find("DragVisual").gameObject.activeSelf, "drop cleaned");
            }
            void Drop(Card card, Vector2 point)
            {
                BeginDrop(card);
                Release(card, point);
            }
            void ClickCard(Card card, bool right = false)
            {
                var click = new PointerEventData(EventSystem.current)
                {
                    button = right ? PointerEventData.InputButton.Right : PointerEventData.InputButton.Left
                };
                ExecuteEvents.Execute(card.gameObject, click, ExecuteEvents.pointerClickHandler);
            }
            Canvas.ForceUpdateCanvases();
            Check(!controls.Find("UseButton") && !discard.gameObject.activeSelf, "only phase actions visible");
            ClickCard(attack);
            ClickCard(original);
            BeginDrop(hand.PlayerHands[2], false);
            Drop(attack, myself);
            Check(!action.IsSelecting && action.Selections.Count == 0, "no normal click, self attack or morning defense");
            Drop(attack, opponent);
            Drop(original, myself);
            var healCard = hand.PlayerHands[3];
            Drop(healCard, opponent);
            Drop(healCard, myself);
            Drop(attack, Vector2.one);
            await Wait(() => finish.GetComponentInChildren<TMPro.TMP_Text>().text.StartsWith("3장"));
            Check(action.Selections.Select(c => c.CardInstanceId).SequenceEqual(new uint[] { 73, 71, 75 }) &&
                action.Selections[0].TargetPlayerId == 2 && !action.Selections[1].TargetPlayerId.HasValue &&
                action.Selections[2].TargetPlayerId == 0 && peer.Available == 0 && hand.PlayerHands.Count == 4,
                "ordered drops preserve target on invalid release, retarget in place and stay off wire");
            Check(attack.transform.Find("PlanBadge").GetComponentInChildren<TMPro.TMP_Text>().text.StartsWith("1 · ") &&
                original.transform.Find("PlanBadge").GetComponentInChildren<TMPro.TMP_Text>().text.Contains("보급"),
                "plan badges show order and no-target use");
            ClickCard(original, true);
            await Wait(() => !original.transform.Find("PlanBadge").gameObject.activeSelf);
            Check(action.Selections.Count == 2, "right click removes one plan");
            await Send(HandSnapshot((71, CardId.DistributionCard), (73, CardId.AttackCard), (74, CardId.DefenseCard),
                (75, CardId.HealCard), (79, CardId.AttackCard)));
            Drop(hand.PlayerHands[4], opponent);
            Check(action.Selections.Select(c => c.CardInstanceId).SequenceEqual(new uint[] { 75, 79 }), "new attack replaces old");
            await Send(nextHand);
            Check(action.Selections.Single().CardInstanceId == 75, "removed planned card pruned");
            ClickCard(healCard, true);
            Drop(attack, opponent);
            await Wait(() => finish.GetComponentInChildren<TMPro.TMP_Text>().text.StartsWith("1장"));
            same.SetTargetable(false);
            finish.onClick.Invoke();
            Check(action.Selections.Count == 0 && !flow.State.IsEndingTurn && peer.Available == 0,
                "invalid target pruned without turning a stale confirmation into an empty end turn");
            await Wait(() => finish.GetComponentInChildren<TMPro.TMP_Text>().text == "턴 종료");
            same.SetTargetable(true);
            BeginDrop(original);
            await Send(HandSnapshot((73, CardId.AttackCard), (74, CardId.DefenseCard), (75, CardId.HealCard)));
            Check(!drops.IsDragging && peer.Available == 0, "active hand removal cancels drag");
            await Send(nextHand);
            original = hand.PlayerHands[0];
            var attackUI = UnityEngine.Object.FindFirstObjectByType<AttackSelectionUI>();
            var targeting = action.TrySelectCardAsync(73);
            attackUI.GetComponentsInChildren<Button>().Single(button => button.name is "PlayerButton(Clone)" or "TargetMarker(Clone)").onClick.Invoke();
            Check((await targeting)?.TargetPlayerId == 2 && await action.TrySelectCardAsync(73) == null &&
                flow.TryPrepareMorningCardUse(out var attackUse) &&
                attackUse.cardDatas.Single() is { cardInstanceId: 73, targetPlayerId: 2 } &&
                action.RemoveSelection(73) && peer.Available == 0,
                "scene attack selects the opponent once and prepares the request without applying damage");
            var healUI = UnityEngine.Object.FindFirstObjectByType<HealSelectionUI>();
            Check(await action.TrySelectCardAsync(71) != null, "morning supply staged");
            var healing = action.TrySelectCardAsync(75);
            healUI.GetComponentsInChildren<UnityEngine.UI.Button>().Last(button => button.name is "PlayerButton(Clone)" or "TargetMarker(Clone)").onClick.Invoke();
            Check((await healing)?.TargetPlayerId == 0 && flow.TryPrepareMorningCardUse(out var morningUse) &&
                action.Selections[0].TargetPlayerId == null && morningUse.cardDatas.Length == 2 &&
                morningUse.cardDatas[0] is { cardInstanceId: 71, targetPlayerId: 0 } &&
                morningUse.cardDatas[1] is { cardInstanceId: 75, targetPlayerId: 0 } &&
                peer.Available == 0, "morning payload preserves order and maps absent target at the wire boundary");

            var selecting = action.TrySelectCardAsync(73);
            await Wait(() => attack.IsSelecting || selecting.IsCompleted);
            if (selecting.IsFaulted) await selecting;
            Check(attack.IsSelecting && !selecting.IsCompleted && !flow.TryPrepareMorningCardUse(out _) && !flow.CanEndTurn,
                "pending target selection prevents submission and end turn");
            await Send(SupplyHand(71,72));
            await Wait(() => selecting.IsCompleted);
            Check(selecting.IsCanceled && !hand.TryGetCard(73, out _) && hand.PlayerHands[0] == original &&
                action.Selections.Count == 1 && action.Selections[0].CardInstanceId == 71 &&
                peer.Available == 0, "removing a selected card cancels selection without sending");
            var senderField = typeof(GameFlowController).GetField("_requestSender",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var realSender = senderField.GetValue(flow);
            try
            {
                senderField.SetValue(flow, new CardRequestSender(_ => Task.FromException(new System.IO.IOException("test write failure"))));
                Check((await flow.TrySendMorningCardsAsync(new System.Threading.CancellationToken(true))).Status == CardSendStatus.Canceled &&
                    action.Selections.Count == 1 && !flow.State.IsRequestPending, "cancel before queue preserves the staged selection");
                Check((await flow.TrySendMorningCardsAsync()).Status == CardSendStatus.Failed && !flow.State.IsRequestPending &&
                    !flow.State.IsEndingTurn && hand.PlayerHands.Count == 2 && peer.Available == 0,
                    "write failure releases reservation without changing the hand or retransmitting");
            }
            finally { senderField.SetValue(flow, realSender); }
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
                flow.State.IsEndingTurn && action.IsWindowOpen, "discard window opens from server prompt");
            await Wait(() => discard.gameObject.activeInHierarchy);
            BeginDrop(original, false);
            ClickCard(original);
            discard.onClick.Invoke();
            Check(action.Selections.Count == 1 && peer.Available == 0 && !flow.State.IsRequestPending, "partial discard UI blocked");
            ClickCard(original);
            foreach (var badDiscard in new[] { Array.Empty<uint>(), new uint[] { 71, 71 }, new uint[] { 999 }, new uint[] { 71, 72, 73 } })
                Check((await flow.TrySendDiscardAsync(badDiscard)).Status == CardSendStatus.InvalidRequest &&
                    !flow.State.IsRequestPending && peer.Available == 0, "invalid discard stays off the wire");
            Check(action.ToggleDiscardSelection(72) && (await flow.TrySendDiscardAsync()).Status == CardSendStatus.Sent &&
                (await flow.TrySendDiscardAsync(new uint[] { 71 })).Status == CardSendStatus.InvalidRequest &&
                hand.PlayerHands.Count == 2, "discard transmits once and awaits server hand");
            await ExpectFrame(Frame(1106, new DiscardCardRequest { cardInstanceIds = new uint[] { 72 } }), "discard 72");
            await Send(Frame(3110,new DiscardRequiredNotification{count=2}));
            Check(flow.State.IsRequestPending,"duplicate discard prompt preserves current request");
            await Send(SupplyHand(71));
            Check(flow.State.DiscardRequired==1 && flow.CanDiscard && !flow.CanEndTurn && hand.PlayerHands.Count == 1 &&
                flow.State.StartedAt==turnTime,
                "partial discard retains turn clock and enables the remaining discard");
            ClickCard(original);
            await Wait(() => discard.interactable);
            discard.onClick.Invoke();
            discard.onClick.Invoke();
            await ExpectFrame(Frame(1106, new DiscardCardRequest { cardInstanceIds = new uint[] { 71 } }), "discard 71");
            await Send(Hand());
            Check(flow.State.DiscardRequired==0 && !flow.CanDiscard && !flow.CanAct &&
                !await flow.TryEndTurnAsync() && !action.IsWindowOpen && hand.PlayerHands.Count == 0,
                "empty server snapshot clears hand and last discard waits for server turn");
            await Send(Turn(2,7),Frame(3110,new DiscardRequiredNotification{count=1}));
            Check(flow.State.TurnPlayerId==2 && flow.State.TimeLimitSeconds==7 && flow.State.StartedAt!=turnTime &&
                flow.State.SecondsLeft==7 && !flow.State.IsEndingTurn && !flow.CanAct && !flow.CanDiscard &&
                !await flow.TryEndTurnAsync() && !action.IsWindowOpen && !flow.TryPrepareMorningCardUse(out _) &&
                peer.Available==0, "opponent timer and card input");
            byte[] MorningUse(uint owner, CardId card, uint target, uint hp) => Frame(3115,
                new MorningCardUsedNotification { playerId = owner, cardId = card, targetPlayerId = target, targetHp = hp });
            byte[] MorningAttack(uint owner, uint target, bool blocked, uint hp) => Frame(3116,
                new MorningAttackResultNotification { attackerId = owner, targetPlayerId = target, blocked = blocked, targetHp = hp });
            byte[] GuardGuide() => Frame(3114, new AttackGuardGuideNotification());
            Button DefenseButton(string name) => UnityEngine.Object.FindObjectsByType<DefenseSelectionUI>(FindObjectsSortMode.None)
                .SelectMany(ui => ui.GetComponentsInChildren<Button>()).Single(button => button.name == name);
            await Send(MorningUse(2, CardId.HealCard, 0, 2), MorningUse(2, CardId.HealCard, 0, 3),
                MorningUse(2, CardId.HealCard, 0, 2), HandSnapshot((70, CardId.DefenseCard)));
            Check(doctor.PayerHp == 3 && !doctor.IsFainted && flow.State.TryGetHp(0, out uint hp) && hp == 3,
                "morning healing applies absolute HP and ignores a repeated earlier heal");
            Check((await flow.TrySendMorningGuardAsync(false, null)).Status == CardSendStatus.InvalidRequest,
                "guard request needs a server guide");
            await Send(MorningUse(2, CardId.AttackCard, 0, 3), GuardGuide());
            var guardDeadline = flow.State.GuardResponseDeadline;
            double pausedTurn = flow.RemainingSeconds;
            await Send(GuardGuide());
            Check(doctor.PayerHp == 3 && action.IsWindowOpen && flow.State.GuardResponseDeadline == guardDeadline &&
                flow.RemainingSeconds == pausedTurn && (await flow.TrySendMorningGuardAsync(true, 71)).Status == CardSendStatus.InvalidRequest,
                "attack announcement pauses the turn, repeated guide retains deadline, unowned defense is rejected");
            await Wait(() => action.IsSelecting); // 공격받으면 HUD가 방어 선택을 연다.
            DefenseButton("Cancel").onClick.Invoke();
            await Wait(() => !action.IsSelecting);
            Check(flow.State.IsRequestPending && (await flow.TrySendMorningGuardAsync(false, null)).Status == CardSendStatus.InvalidRequest,
                "defense panel decline sends once");
            await ExpectFrame(Frame(1102, new GuardAttackMorningRequest { useDefense = false }), "guard decline");
            await Send(MorningAttack(2, 0, false, 2), MorningAttack(2, 0, false, 1));
            Check(doctor.PayerHp == 2 && !doctor.IsFainted && flow.State.MorningAttack is { Blocked: false, TargetHp: 2 } &&
                flow.State.GuardResponseDeadline == null && !flow.State.IsRequestPending && hand.TryGetCard(70, out _),
                "unblocked result updates HP once, clears response and retains unused defense card");
            await Send(Night(8),Morning(8,2),Turn(0,2),SupplyHand(71));
            Check(action.IsWindowOpen && Count(GameChange.MorningEnded)==evenings+1 &&
                Count(GameChange.MorningStarted)==mornings+2,"night closes morning and next day opens once");
            var timed = flow.State.StartedAt;
            Check(await action.TrySelectCardAsync(71) != null, "card staged before deadline");
            Time.timeScale = 0;
            await Wait(() => flow.State.SecondsLeft==0);
            Time.timeScale = 1;
            var ticks = changes.Where(x => x.Flags.HasFlag(GameChange.Timer) && x.State.StartedAt==timed)
                .Select(x => x.State.SecondsLeft);
            Check(ticks.SequenceEqual(new uint[]{2,1,0}) && flow.State.IsMyTurn && flow.RemainingSeconds==0 &&
                flow.State.Phase==GamePhase.Morning && !action.IsWindowOpen && !flow.CanAct &&
                action.Selections.Count == 0 && !await flow.TryEndTurnAsync() && peer.Available==0,
                "unscaled countdown clears staged cards without advancing or sending");
            await Send(Turn(2, 5), Turn(0, 2), SupplyHand(71, 72), Frame(3110, new DiscardRequiredNotification { count = 2 }));
            await Wait(() => discard.gameObject.activeInHierarchy && flow.CanDiscard);
            ClickCard(hand.PlayerHands[0]);
            ClickCard(hand.PlayerHands[1]);
            await Wait(() => discard.interactable);
            await Wait(() => flow.State.SecondsLeft == 0 && !discard.interactable);
            discard.onClick.Invoke();
            Check(!flow.CanDiscard && !action.IsWindowOpen && hand.PlayerHands.Count == 2 && peer.Available == 0,
                "discard timeout does not submit, end or modify the server hand");
            await Send(Night(8,2),Morning(8,3),Turn(0,9),SupplyHand(71));
            finish.onClick.Invoke();
            Check(flow.State.IsEndingTurn, "empty plan uses regular end");
            await ExpectEndTurn();
            await Send(Night(8,3), HandSnapshot((71, CardId.DistributionCard), (uint.MaxValue, CardId.DefenseCard)));
            Check(visuals.IsTransitioning, "night starts a visual transition while the hand is updated");
            Check(!flow.State.IsEndingTurn && !flow.State.IsRequestPending && !flow.State.IsMyTurn &&
                action.IsWindowOpen && !await flow.TryEndTurnAsync() && flow.State.TimeLimitSeconds==15 &&
                flow.CanSubmitNight && flow.State.TurnOrder.Count==0 && !flow.State.TurnPlayerId.HasValue,
                "night replaces turn clock and releases pending end request");
            ulong cardTicket = 0;
            Check(await action.TrySelectCardAsync(71) != null && await action.TrySelectCardAsync(uint.MaxValue) != null &&
                !flow.TryPrepareNightCardSubmission(out _, out _) && action.RemoveSelection(71) &&
                flow.TryPrepareNightCardSubmission(out var nightUse, out cardTicket) &&
                nightUse.cardDatas.Length == 1 && nightUse.cardDatas[0] is { cardInstanceId: uint.MaxValue, targetPlayerId: 0 } &&
                flow.State.NightSubmission==NightSubmission.CardsPending && !flow.CanSubmitNight &&
                !await flow.TryUseNoCardNightAsync() && !flow.TryPrepareNightCardSubmission(out _, out _) && peer.Available == 0,
                "night payload reserves submission and blocks duplicate cards and pass without writing a request");
            flow.FinishRequest(cardTicket);
            int attempts = 0;
            try
            {
                senderField.SetValue(flow, new CardRequestSender(_ =>
                {
                    attempts++;
                    return Task.FromException(new System.IO.IOException("night test write failure"));
                }));
                Drop(hand.PlayerHands[0], myself);
                await Wait(() => flow.CanSubmitNight);
                Check(attempts == 1 && peer.Available == 0 && hand.PlayerHands.Count == 2, "failed night drop unlocks without retry");
            }
            finally { senderField.SetValue(flow, realSender); }
            Drop(hand.PlayerHands[1], opponent);
            Check(peer.Available == 0 && flow.CanSubmitNight, "night defense rejects world target");
            Drop(hand.PlayerHands[1], myself);
            BeginDrop(hand.PlayerHands[0], false);
            finish.onClick.Invoke();
            Check(flow.State.NightSubmission == NightSubmission.CardsPending && !flow.CanSubmitNight && hand.PlayerHands.Count == 2,
                "night drop reserves one slot, blocks pass and awaits hand");
            await ExpectFrame(Frame(1104, new UseCardNightRequest { cardDatas = new[] { new CardUseData { cardInstanceId = uint.MaxValue } } }), "night cards");
            await Send(Night(8,3), SupplyHand(71));
            Check(flow.State.NightSubmission == NightSubmission.CardsPending && !action.IsWindowOpen &&
                !await flow.TryUseNoCardNightAsync(), "night submission stays reserved across snapshots and repeated phase packets");
            byte[] NightCards(uint round, uint cycle, uint ownHp) => Frame(3120, new NightResultNotification
            {
                round = round, cycle = cycle, hps = new[] { new PlayerHp { playerId = 0, hp = ownHp }, new PlayerHp { playerId = 2, hp = 3 } },
                effects = new[] { new NightEffect { type = NightEffectType.Looted, targetPlayerId = 2 } },
                faintedPlayerIds = ownHp == 0 ? new uint[] { 0 } : Array.Empty<uint>(),
            });
            byte[] RoundHealth(uint round) => Frame(3122, new RoundStartedNotification
            {
                round = round, hps = new[] { new PlayerHp { playerId = 0, hp = 4 }, new PlayerHp { playerId = 2, hp = 5 } }
            });
            var incomplete = Frame(3120, new NightResultNotification
            {
                round = 8, cycle = 3, hps = new[] { new PlayerHp { playerId = 2, hp = 0 } },
                effects = Array.Empty<NightEffect>(), faintedPlayerIds = Array.Empty<uint>()
            });
            var hpBefore = flow.State.Health;
            await Send(incomplete);
            Check(ReferenceEquals(flow.State.Health, hpBefore) && flow.State.LastNightCards == null,
                "incomplete night HP snapshot cannot overwrite health or settle the night");
            await Send(NightCards(8,3,0), NightCards(8,3,5));
            Check(flow.State.Phase == GamePhase.Night && flow.State.IsRequestPending && !flow.CanSubmitNight && doctor.IsFainted &&
                !doctor.IsTargetable && doctor.PayerHp == 0 && flow.State.LastNightCards.FaintedPlayerIds.SequenceEqual(new uint[] { 0 }) &&
                flow.State.LastNightCards.Effects.Single().Type == NightEffectType.Looted && hand.TryGetCard(71, out _) &&
                same.PlayerHands.Count == 0, "night result updates HP and fainted state once and does not change private hands");
            await Send(Settlement(),RoundHealth(9),Job(9),Morning(9),Turn(0,90),
                HandSnapshot((71, CardId.DistributionCard), (76, CardId.LootCard), (77, CardId.DefenseCard)));
            await Send(RoundHealth(9), NightCards(8,3,0));
            Check(doctor.PayerHp == 4 && !doctor.IsFainted && doctor.IsTargetable && flow.State.LastNightCards == null,
                "new round restores HP and ignores duplicate start and stale night result");
            var settled = changes.Last(x => x.Flags.HasFlag(GameChange.RoundResult));
            Check(settled.Flags.HasFlag(GameChange.NightEnded | GameChange.NightSubmissionChanged) &&
                settled.State.NightSubmission==NightSubmission.None && !settled.State.IsRequestPending &&
                settled.State.SecondsLeft==0 && !settled.State.StartedAt.HasValue && action.IsWindowOpen,
                "settlement clears night before next round restores morning action");
            var untilReady = DateTime.UtcNow.AddSeconds(60);
            while (!finish.interactable && DateTime.UtcNow < untilReady) await Task.Yield();
            Check(finish.interactable && finish.gameObject.activeInHierarchy, "settlement releases the next turn");
            Drop(hand.PlayerHands[1], myself);
            Check(action.Selections.Count == 0 && !action.IsSelecting, "self loot rejected");
            Drop(hand.PlayerHands[0], myself);
            Drop(hand.PlayerHands[1], opponent);
            await Wait(() => finish.GetComponentInChildren<TMPro.TMP_Text>().text.StartsWith("2장"));
            Check(peer.Available == 0 && action.Selections.Count == 2, "morning plans await confirmation");
            finish.onClick.Invoke();
            finish.onClick.Invoke();
            Check(flow.State.IsRequestPending && flow.State.IsEndingTurn && hand.PlayerHands.Count == 3 &&
                action.Selections.Count == 0, "one morning batch and no local consumption");
            await ExpectFrame(Frame(1101, new UseCardMorningRequest { cardDatas = new[]
            {
                new CardUseData { cardInstanceId = 71 }, new CardUseData { cardInstanceId = 76, targetPlayerId = 2 },
            } }), "morning supply and loot");
            var postUse = HandSnapshot((77, CardId.DefenseCard), (88, CardId.HealCard), (89, CardId.AttackCard), (90, CardId.LootCard));
            await Send(postUse);
            var transferred = hand.PlayerHands[3];
            await Send(postUse);
            Check(!hand.TryGetCard(71, out _) && !hand.TryGetCard(76, out _) && hand.PlayerHands.Count == 4 &&
                hand.TryGetCard(90, out var retainedTransfer) && retainedTransfer == transferred && same.PlayerHands.Count == 0,
                "server hand applies consumption, supply and transferred ID once without a remote hand");
            await Send(Turn(2,6));
            Check(!flow.State.IsEndingTurn && !flow.State.IsRequestPending && flow.State.TurnPlayerId==2 &&
                flow.State.TimeLimitSeconds==6 && !action.IsWindowOpen, "next turn releases pending end request");
            await Send(MorningUse(2, CardId.AttackCard, 0, 4), GuardGuide());
            await Wait(() => action.IsSelecting);
            GameObject TopHit(Transform target)
            {
                Canvas.ForceUpdateCanvases();
                var rect = (RectTransform)target;
                var point = Camera.main.WorldToScreenPoint(rect.TransformPoint(rect.rect.center));
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
                return hits.FirstOrDefault().gameObject;
            }
            var confirm = DefenseButton("Confirm");
            var decline = DefenseButton("Cancel");
            Check(TopHit(confirm.transform)?.GetComponentInParent<Button>() == confirm &&
                TopHit(decline.transform)?.GetComponentInParent<Button>() == decline,
                "guard buttons take priority over the wire");
            confirm.onClick.Invoke();
            await Wait(() => !action.IsSelecting);
            Check(hand.TryGetCard(77, out _) && flow.State.IsRequestPending,
                "guard acceptance sends the owned defense instance and waits for hand update");
            await ExpectFrame(Frame(1102, new GuardAttackMorningRequest { useDefense = true, cardInstanceId = 77 }), "guard acceptance");
            await Send(SupplyHand(71), MorningAttack(2, 0, true, 4));
            Check(!hand.TryGetCard(77, out _) && flow.State.MorningAttack is { Blocked: true } && doctor.PayerHp == 4 &&
                !flow.State.IsRequestPending && !action.IsWindowOpen, "server snapshot consumes defense and result records the block");
            var gear = hud.transform.Find("Hud/SafeArea/SettingsButton");
            var shield = UnityEngine.Object.FindAnyObjectByType<WireDefenseView>().transform.Find("Stage");
            await Task.Yield();
            Check(shield.gameObject.activeInHierarchy && TopHit(gear) == shield.gameObject &&
                TopHit(hand.PlayerHands[0].transform) == shield.gameObject,
                "wire result blocks clicks through to settings and cards");
            await Wait(() => !shield.gameObject.activeSelf);
            Check(TopHit(gear)?.GetComponentInParent<Button>() == gear.GetComponent<Button>(), "settings hit restored after guard result");
            await Send(Night(9), Morning(9,2), Turn(2), HandSnapshot((78, CardId.DefenseCard)),
                MorningUse(2, CardId.AttackCard, 0, 4), GuardGuide());
            await Wait(() => action.IsSelecting);
            await Wait(() => !action.IsSelecting);
            Check(!action.IsWindowOpen && flow.State.GuardSecondsLeft == 0 && doctor.PayerHp == 4 &&
                peer.Available == 0, "guard expiry closes selection and waits for the server's attack result");
            await Send(MorningAttack(2, 0, false, 3));
            Check(doctor.PayerHp == 3 && hand.TryGetCard(78, out _), "timeout result updates HP without consuming defense");
            await Send(Frame(3102,new PlayerEliminatedNotification{playerId=2,reason=EliminateReason.Disconnected}));
            Check(flow.State.Eliminations.Single()==(2u,EliminateReason.Disconnected) &&
                !registry.TryGetPlayer(2,out _),"disconnect recorded separately");
            await Send(End(Array.Empty<uint>(),new[]{new PlayerScore{playerId=0,score=12}}));
            Check(flow.State.Phase == GamePhase.Ended && flow.State.WinnerIds.Count == 0 &&
                flow.State.SecondsLeft==0 && !flow.CanEndTurn && !flow.CanAct &&
                flow.State.FinalResult.IsInterrupted && !flow.State.FinalResult.IsSharedWin &&
                flow.State.FinalResult.TryGetScore(0,out finalScore) && finalScore==12 &&
                !flow.State.FinalResult.TryGetScore(2,out _) && flow.State.LastRoundResult.Value.Round==8 &&
                Count(GameChange.MorningEnded)==evenings+5, "interruption closes morning and clears timer");
            Check(!visuals.IsTransitioning && Mathf.Approximately(Vignette(), .25f),
                "game end resets the presentation");

            // 빈 정산은 직전 패널과 같은 프레임의 표시 예약을 모두 취소해야 한다.
            var presentation = UnityEngine.Object.FindAnyObjectByType<RoundResultController>();
            var host = presentation.GetComponentInParent<ResultHost>();
            var scoreCanvas = presentation.GetComponent<Canvas>();
            var popups = host.transform.Find("Popups").GetComponent<Canvas>();
            var placeholder = popups.transform.Find("ResultPlaceholder").gameObject;
            Check(host.GetComponentsInChildren<RoundResultController>(true).Length == 1 &&
                scoreCanvas.isRootCanvas && scoreCanvas.worldCamera == Camera.main &&
                scoreCanvas.sortingOrder < popups.sortingOrder && !scoreCanvas.GetComponent<GraphicRaycaster>(),
                "one independent score canvas leaves HUD dialogs and input available");
            var emptyResult = Report(Team.Citizen, Array.Empty<PlayerScore>());
            await Send(Room(false), Start(), RoundHealth(1), Settlement(), RoundHealth(2));
            await Wait(() => presentation.State != PresentationState.Idle);
            Check(flow.State.Round == 2 && presentation.GetComponentsInChildren<PlayerScoreItem>().Length == 2,
                "next round preserves previous settlement rows");
            await Send(emptyResult);
            Check(presentation.State == PresentationState.Idle && !presentation.GetComponentInChildren<PlayerScoreItem>(),
                "empty settlement hides the previous round immediately");
            await Send(RoundHealth(3), Settlement(), RoundHealth(4), emptyResult);
            await Task.Yield();
            Check(presentation.State == PresentationState.Idle, "empty settlement clears pending rows");
            var jobCard = host.transform.Find("Overlay/JobCard").gameObject;
            var banner = host.transform.Find("Overlay/Banner").gameObject;
            var effects = host.transform.Find("Overlay/Effects");
            await Send(RoundHealth(5), Job(5), Morning(5), Turn(0));
            await Wait(() => jobCard.activeInHierarchy);
            await Send(Settlement());
            Check(!jobCard.activeSelf && !banner.activeSelf, "settlement cancels job reveal and queued turn banners");
            await Wait(() => presentation.State != PresentationState.Idle);
            Check(!placeholder.activeSelf, "score presentation replaces the temporary round dialog");
            await Send(End(new uint[] { 0 }, scores), Room(false));
            Check(presentation.State == PresentationState.Idle && placeholder.activeInHierarchy &&
                placeholder.GetComponentInChildren<Button>(), "final result keeps the return button and hides round scores");

            Check(!jobCard.activeSelf && !banner.activeSelf && !effects.GetComponentsInChildren<UnityEngine.UI.Image>().Any() &&
                host.transform.Find("Hud/SafeArea/Phase/CycleText").GetComponent<TMPro.TMP_Text>().text == "게임 종료",
                "room notification keeps end label and leaves no stale overlays behind the result");

            var leaveGameplay = EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            await Wait(() => leaveGameplay.isDone);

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
            activeAction.OpenWindow(PlayerCardAction.SelectionMode.Morning, new uint[] { 90 }, _ => flow.State.PlayerIds);
            var choosing=activeAction.TrySelectCardAsync(90);
            Check(activeAction.IsSelecting && !choosing.IsCompleted,"real target selection in progress");
            await Send(Night(1));
            await Wait(() => choosing.IsCompleted);
            Check(choosing.IsCanceled && activeAction.IsWindowOpen && activeAction.Selections.Count == 0,
                "phase change cancels an in-progress card choice");
            choosing = activeAction.TrySelectCardAsync(90);
            await Send(Morning(1,2), Turn(2));
            await Wait(() => choosing.IsCompleted);
            Check(choosing.IsCanceled && !activeAction.IsWindowOpen && await activeAction.TrySelectCardAsync(90) == null,
                "opponent turn cancels selection and closes card input");
            await Send(Turn(0));
            choosing = activeAction.TrySelectCardAsync(90);
            int ends=Count(GameChange.GameEnded);
            int returns=Count(GameChange.ReturnedToRoom);
            await Send(End(Array.Empty<uint>(),scores),Room(false),Start(),Room(true),Job(1),Morning(1),Turn(0));
            await Wait(()=>choosing.IsCompleted);
            Check(choosing.IsCanceled && !activeAction.IsWindowOpen && activeHand.PlayerHands.Count==0 &&
                peer.Available==0 && Count(GameChange.GameEnded)==ends+1 &&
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
            var delayedWrite = new TaskCompletionSource<bool>();
            senderField.SetValue(flow, new CardRequestSender(_ => delayedWrite.Task));
            try
            {
                var ending = flow.TryEndTurnAsync();
                Check(!ending.IsCompleted && flow.State.IsRequestPending, "write is in flight before phase change");
                await Send(Night(1,1,11));
                Check(flow.TryBeginNightCardSubmission(out var nextTicket), "new phase can reserve while old write is pending");
                delayedWrite.SetException(new System.IO.IOException("late write failure"));
                Check(!await ending && flow.State.NightSubmission == NightSubmission.CardsPending && flow.State.IsRequestPending,
                    "failed old write cannot release the new phase reservation");
                flow.FinishRequest(nextTicket);
            }
            finally { senderField.SetValue(flow, realSender); }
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
            var reconnectScene = EditorSceneManager.LoadSceneAsyncInPlayMode("Assets/Scenes/GameScene.unity",
                new LoadSceneParameters(LoadSceneMode.Single));
            await Wait(() => reconnectScene.isDone);
            visuals = UnityEngine.Object.FindAnyObjectByType<DayNightVisualController>();
            await Send(Room(false),Start(),Morning(1),Night(1));
            await Wait(() => Vignette() > .26f);
            Check(visuals.IsTransitioning, "night is in progress before remote EOF");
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
            Check(!visuals.IsTransitioning && Mathf.Approximately(Vignette(), .25f),
                "remote EOF cancels the presentation before reconnect");
            var returnScene = EditorSceneManager.LoadSceneAsyncInPlayMode(ScenePath, new LoadSceneParameters(LoadSceneMode.Single));
            await Wait(() => returnScene.isDone);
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
            await CardRequestSenderChecks.CheckAsync();
            Check(true, "card request validation and nullable values");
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
