// 검사 복사본의 Assets에만 넣고 -executeMethod ExhibitionPlayChecks.Run -edenBotCheckPort <로컬 포트>로 실행한다.
using System;
using System.Linq;
using System.Threading.Tasks;
using Eden;
using Eden.Exhibition;
using Eden.Game;
using Eden.Network;
using Eden.Network.Protocol;
using Eden.Room;
using UnityEngine;

public static class ExhibitionPlayChecks
{
#if UNITY_EDITOR
    public static void Run()
    {
        UnityEditor.EditorSettings.enterPlayModeOptionsEnabled = false;
        UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/CreateRoomScene.unity");
        UnityEditor.EditorApplication.EnterPlaymode();
    }

    [UnityEditor.InitializeOnLoadMethod]
    static void Register()
    {
        UnityEditor.EditorApplication.playModeStateChanged += mode =>
        {
            if (mode == UnityEditor.PlayModeStateChange.EnteredPlayMode) Check();
        };
    }
#endif

    static async Task Until(Func<bool> done, string step, int seconds = 22)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!done())
        {
            if (DateTime.UtcNow >= end) throw new TimeoutException(step);
            await Task.Delay(40);
        }
    }

    static CreateRoomRequest Create(string name, string password = null) => new()
    {
        roomName = name, maxPlayers = 8, password = password,
        specialRole = new SpecialRole { mafiaCount = 1, policeCount = 1, doctorCount = 1 }
    };

#if !UNITY_EDITOR
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
#endif
    static async void Check()
    {
        var args = Environment.GetCommandLineArgs();
        int arg = Array.IndexOf(args, "-edenBotCheckPort");
        if (arg < 0) return;
        int code = 1;
        int launches = 0;
        void OnLog(string text, string trace, LogType type)
        {
            if (text.StartsWith("[전시]") && text.Contains("자동 관리 시작")) launches++;
        }
        Application.logMessageReceived += OnLog;
        string nickname = PlayerProfile.Nickname;
        try
        {
            if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "MainScene")
                UnityEngine.SceneManagement.SceneManager.LoadScene("CreateRoomScene");
            await Task.Delay(2000);
            var client = RoomClient.Instance;
            var network = client.GetComponent<NetworkManager>();
            var manager = client.GetComponent<ExhibitionBotManager>();
            var config = manager.Config;
            if (!config) throw new Exception("전시 설정 누락");
            PlayerProfile.Nickname = "ExpoQA";
            // 테스트 서버는 티켓 없는 일반 연결을 사용한다. 실제 연결 주소가 전달되는지도 검증한다.
            await network.ConnectAsync("127.0.0.1", int.Parse(args[arg + 1]));
            void Enable(bool enabled)
            {
                JsonUtility.FromJsonOverwrite(enabled
                    ? "{\"_enableExhibitionMode\":true,\"_joinDelaySeconds\":0.6,\"_targetPlayers\":6,\"_botMode\":2,\"_botActionDelayMs\":100}"
                    : "{\"_enableExhibitionMode\":false}", config);
            }
            async Task Enter(string name, string password = null)
            {
                var result = await client.CreateRoomAsync(Create(name, password));
                if (result != Result.Ok) throw new Exception("방 생성 " + result);
                await Until(() => client.CurrentRoom?.roomName == name && client.IsOwner, "방장 확인");
            }
            async Task Exit()
            {
                if (await client.ExitRoomAsync() != Result.Ok) throw new Exception("퇴장 실패");
                if (manager.ProcessId.HasValue) throw new Exception("퇴장 후 프로세스 잔류");
            }
            bool Ready() => client.CurrentRoom?.members.Length == 6 &&
                client.CurrentRoom.members.Count(m => m.isReady && m.playerId != client.LocalPlayerId) == 5;
            RoomScreen Screen() => UnityEngine.Object.FindAnyObjectByType<RoomScreen>();
            bool Shows(string text) => Screen().GetComponentsInChildren<TMPro.TMP_Text>()
                .Any(label => label.name == "Status" && label.text.Contains(text));

            if (args.Contains("-edenParentLoss"))
            {
                Enable(true);
                await Enter("부모 종료 검사");
                await Until(Ready, "강제 종료 준비");
                Debug.Log($"EXPOCHECK parent ready botpid={manager.ProcessId}");
                await Task.Delay(30000);
                throw new TimeoutException("검사 플레이어가 종료되지 않음");
            }

            Enable(false);
            await Enter("일반 모드");
            await Task.Delay(1200);
            if (client.CurrentRoom.members.Length != 1 || launches != 0) throw new Exception("일반 방에서 실행됨");
            await Exit();
            Enable(true);
            await Enter("취소할 방");
            await Exit();
            await Task.Delay(1000);
            if (launches != 0) throw new Exception("퇴장한 방에서 실행됨");
            Debug.Log("EXPOCHECK PASS disabled and cancelled");

            await Enter("첫 번째 방 & 42");
            await Until(() => Shows("초 후 봇이 입장"), "대기 시간 안내");
            if (manager.ProcessId.HasValue) throw new Exception("대기 중 조기 실행");
            await Until(() => Shows("봇이 입장하고"), "입장 진행 안내");
            await Until(Ready, "공개 방 자동 준비");
            await Until(() => Shows("봇 준비 완료") && manager.BotIds.Length == 5, "준비 안내와 봇 번호 전달");
            if (await client.CreateRoomAsync(Create("중복 요청")) == Result.Ok) throw new Exception("중복 생성 허용");
            await Task.Delay(1000);
            if (launches != 1 || !Ready()) throw new Exception("중복 실행");
            Enable(false);
            await Until(() => client.CurrentRoom.members.Length == 1, "비활성화 후 봇 종료");
            await Exit();
            Debug.Log("EXPOCHECK PASS public ready, duplicate prevention, mode off");

            Enable(true);
            await Enter("두 번째 방 #7", "한글 42 & test");
            await Until(Ready, "비공개 방 자동 준비");
            if (launches != 2) throw new Exception("비공개 방 실행 횟수");
            if (await client.StartGameAsync() != Result.Ok) throw new Exception("시작 실패");
            await Until(() => UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "GameScene", "게임 씬");
            if (client.CurrentRoom.members.Length != 6 || launches != 2) throw new Exception("씬 전환 시 봇 변경");
            int firstPid = manager.ProcessId.Value;
            var flow = GameFlowController.Instance;
            var deadline = DateTime.UtcNow.AddSeconds(100);
            while (client.CurrentRoom.isPlaying)
            {
                if (DateTime.UtcNow >= deadline) throw new TimeoutException("게임 정산");
                if (flow.CanEndTurn) await flow.TryEndTurnAsync();
                else if (flow.CanSubmitNight) await flow.TryUseNoCardNightAsync();
                else if (flow.CanDiscard)
                {
                    await network.SendAsync(new DiscardCardRequest
                    {
                        cardInstanceIds = flow.State.Hand.Take((int)flow.State.DiscardRequired).Select(c => c.CardInstanceId).ToArray()
                    });
                    await Task.Delay(150);
                }
                await Task.Delay(20);
            }
            GameSceneFlow.Instance.ReturnToRoom();
            await Until(() => Ready() && UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "CreateRoomScene", "재준비");
            if (manager.ProcessId != firstPid || launches != 2) throw new Exception("재경기 전 프로세스 변경");
            if (await client.StartGameAsync() != Result.Ok) throw new Exception("재경기 시작 실패");
            await Until(() => client.CurrentRoom.isPlaying, "재경기");
            Debug.Log("EXPOCHECK PASS rematch same process");
            await Exit();
            await Task.Delay(700);
            Debug.Log("EXPOCHECK PASS private ready, game scene, exit");

            for (int i = 0; i < 3; i++)
            {
                await Enter("같은 이름의 새 방");
                await Until(Ready, "반복 생성");
                if (launches != 3 + i) throw new Exception("방 재생성 시 중복 실행");
                await Exit();
            }
            Debug.Log("EXPOCHECK PASS repeated create and exit");

            await Enter("복구 검사", "private 42");
            await Until(Ready, "복구 검사 준비");
            for (int i = 0; i < 4; i++)
            {
                int pid = manager.ProcessId.Value;
                using var child = System.Diagnostics.Process.GetProcessById(pid);
                if (!string.Equals(child.ProcessName, "EdenBots", StringComparison.OrdinalIgnoreCase))
                    throw new Exception("검사 봇이 아님");
                child.Kill();
                await Until(() => client.CurrentRoom.members.Length == 1, "종료한 봇 정리");
                if (i < 3) await Until(() => manager.ProcessId != pid && Ready(), "비공개 방 자동 재실행");
            }
            await Task.Delay(5400);
            if (manager.ProcessId.HasValue || launches != 9 || client.CurrentRoom.members.Length != 1)
                throw new Exception("재실행 한도 실패");
            Debug.Log("EXPOCHECK PASS private restart limit");
            await Until(() => Shows("입장에 실패"), "실패 안내");
            var retry = Screen().GetComponentsInChildren<UnityEngine.UI.Button>().Single(b => b.name == "RetryBots");
            if (!retry.IsInteractable()) throw new Exception("재시도 비활성");
            retry.onClick.Invoke();
            await Until(Ready, "같은 비공개 방에서 수동 재시도");
            if (launches != 10 || retry.gameObject.activeInHierarchy) throw new Exception("수동 재시도 중복");
            Debug.Log("EXPOCHECK PASS retry button and password");
            await Exit();

            JsonUtility.FromJsonOverwrite("{\"_joinDelaySeconds\":0,\"_autoStart\":true,\"_autoStartDelaySeconds\":1.5," +
                "\"_botNicknames\":[\" 구름 \",\"구름\",\"<b>금지\",\"12345678901234567\",\"봄 별\"]}", config);
            await Enter("자동 시작 검사");
            await Until(Ready, "닉네임 검사");
            var names = client.CurrentRoom.members.Select(m => m.nickname).ToArray();
            if (new[] { "구름", "Bot02", "Bot03", "Bot04", "봄 별" }.Except(names).Any())
                throw new Exception("봇 이름 " + string.Join(",", names));
            using (var guest = await TcpSession.ConnectAsync("127.0.0.1", int.Parse(args[arg + 1]), enableHeartbeat: true))
            {
                await guest.SendAsync(new SetNicknameRequest { nickname = "구름" });
                await guest.SendAsync(new JoinRoomRequest { roomId = client.CurrentRoom.roomId, password = "" });
                await Until(() => manager.BotIds.Length == 4 && Shows("다른 참가자"), "같은 이름 참가자 대기");
                await Task.Delay(1800);
                if (client.CurrentRoom.isPlaying) throw new Exception("미준비 상태에서 시작");
                await guest.SendAsync(new ReadyRequest { isReady = true });
                await Until(() => Shows("초 후 게임"), "시작 안내");
                await guest.SendAsync(new ReadyRequest { isReady = false });
                await Until(() => Shows("다른 참가자"), "준비 취소");
                await Task.Delay(1800);
                if (client.CurrentRoom.isPlaying) throw new Exception("준비 취소 후 시작");
                await guest.SendAsync(new ReadyRequest { isReady = true });
                await Until(() => client.CurrentRoom.isPlaying, "자동 게임 시작");
                Debug.Log("EXPOCHECK PASS nicknames, guest readiness, countdown cancellation, auto start");
            }
            await Exit();
            JsonUtility.FromJsonOverwrite("{\"_autoStart\":false}", config);
            await Enter("정상 종료 검사");
            await Until(Ready, "정상 종료 준비");
            Debug.Log($"EXPOCHECK PASS quit ready botpid={manager.ProcessId}");
            code = 0;
        }
        catch (Exception e) { Debug.LogException(e); }
        finally
        {
            Application.logMessageReceived -= OnLog;
            PlayerProfile.Nickname = nickname;
#if UNITY_EDITOR
            UnityEditor.EditorApplication.Exit(code);
#else
            Application.Quit(code);
#endif
        }
    }
}
