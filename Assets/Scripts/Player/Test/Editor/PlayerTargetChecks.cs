using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public static class PlayerTargetChecks
{
    [MenuItem("Tools/Card/Check Player Targets")]
    private static async void Run()
    {
        if (!Application.isPlaying || EditorApplication.isPaused)
        {
            Debug.Log("Play Mode에서 일시 정지를 풀고 Tools → Card → Check Player Targets를 실행하세요.");
            return;
        }

        try
        {
            await CheckAsync();
            Debug.Log("플레이어 등록 및 카드 대상 선택 검사 통과");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public static async Task CheckAsync()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Card/Test/CardSelectionTester.prefab");
        var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player 1.prefab");
        var scope = new GameObject("PlayerTargetCheck");
        scope.SetActive(false);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var root = Object.Instantiate(prefab, scope.transform);
            if (EventSystem.current != null)
                root.GetComponentInChildren<EventSystem>(true).gameObject.SetActive(false);
            scope.SetActive(true);
            await Awaitable.NextFrameAsync();
            await Awaitable.NextFrameAsync();

            var tester = root.GetComponent<CardSelectionTester>();
            var players = tester.TestPlayers;
            Require(players.GetPlayers().Count == 4 && players.TryGetLocalPlayer(out var local) &&
                local.IsLocalPlayer && local.PlayerId == 404, "테스트 참가자 초기화");

            PlayerInfo NewPlayer() => Object.Instantiate(playerPrefab, scope.transform).GetComponent<PlayerInfo>();
            var candidate = NewPlayer();
            Require(!players.TryRegister(candidate), "ID 없는 참가자 거부");
            candidate.Initialize(0);
            bool rejected = false;
            try { candidate.Initialize(1); }
            catch (InvalidOperationException) { rejected = true; }
            Require(rejected && candidate.PlayerId == 0, "ID 변경 차단");
            Require(!players.TryRegister(candidate, true) && players.TryRegister(candidate), "로컬 중복 거부와 ID 0");
            var duplicate = NewPlayer();
            duplicate.Initialize(0);
            Require(!players.TryRegister(duplicate), "ID 중복 거부");
            var max = NewPlayer();
            max.Initialize(uint.MaxValue);
            Require(players.TryRegister(max) && players.TryGetPlayer(max.PlayerId, out var actual) && actual == max,
                "최댓값과 실제 오브젝트 연결");

            var attack = root.GetComponentInChildren<AttackCard>();
            var heal = root.GetComponentInChildren<HealCard>();
            var loot = root.GetComponentInChildren<LootCard>();
            Button[] Buttons<T>() where T : SelectionButtonList =>
                root.GetComponentsInChildren<T>().SelectMany(s => s.GetComponentsInChildren<Button>())
                    .Where(b => b.name == "PlayerButton(Clone)").ToArray();
            Task<CardSelectionResult> Select(Card card, params uint[] ids) =>
                PlayerTargetSelection.SelectAsync(card, players, ids, timeout.Token);

            var attackTask = Select(attack, 404, 0, 0, 999);
            Buttons<PlayerSelector>().Single().onClick.Invoke();
            var result = await attackTask;
            Require(result.TargetPlayerId == 0 && result.CardInstanceId == attack.CardInstanceId, "공격 ID 구분");
            var healTask = Select(heal, 404, uint.MaxValue);
            Require(Buttons<PlayerSelector>().Length == 2, "회복 후보에 자신 포함");
            Buttons<PlayerSelector>()[0].onClick.Invoke();
            Require((await healTask).TargetPlayerId == 404, "회복 본인 선택");

            var pending = Select(attack, 0);
            Buttons<PlayerSelector>().Single().onClick.Invoke();
            Require(players.Unregister(0) && players.TryRegister(duplicate), "같은 ID 재등록");
            await RequireInvalidated(pending);
            Object.Destroy(candidate.gameObject);
            await Awaitable.NextFrameAsync();
            Require(players.TryGetPlayer(0, out var replacement) && replacement == duplicate, "이전 객체 파괴");
            pending = Select(attack, 0);
            duplicate.SetTargetable(false);
            await RequireInvalidated(pending);
            Require(!attack.IsSelecting && Buttons<PlayerSelector>().Length == 0, "무효화 후 입력 정리");

            var lootTask = Select(loot, 404, 0, uint.MaxValue);
            Buttons<PlayerSelector>().Single().onClick.Invoke();
            var lootResult = await lootTask;
            Require(lootResult.TargetPlayerId == max.PlayerId && lootResult.CardInstanceId == loot.CardInstanceId,
                "약탈 플레이어 한 번 선택으로 결과 반환");

            pending = Select(loot, 101, 202);
            Require(players.Unregister(101), "약탈 대상 퇴장");
            await RequireInvalidated(pending);
            Require(!loot.IsSelecting && Buttons<PlayerSelector>().Length == 0, "약탈 입력 정리");

            pending = Select(heal, max.PlayerId);
            Object.Destroy(max.gameObject);
            await RequireInvalidated(pending);
            await Awaitable.NextFrameAsync();
            Require(!players.TryGetPlayer(uint.MaxValue, out _), "파괴된 참가자 해제");
            pending = Select(attack, 202);
            attack.CancelSelection();
            try { await pending; }
            catch (OperationCanceledException) { }
            Require(pending.IsCanceled && !timeout.IsCancellationRequested, "사용자 취소 구분");

            players.Clear();
            Require(players.GetPlayerIds().Count == 0 && !players.TryGetLocalPlayer(out _) &&
                !players.Unregister(404), "판 종료 정리");
        }
        finally
        {
            timeout.Cancel();
            Object.Destroy(scope);
        }
    }

    private static async Task RequireInvalidated(Task<CardSelectionResult> task)
    {
        try { await task; }
        catch (PlayerTargetSelection.InvalidatedException) { return; }
        throw new InvalidOperationException("무효화된 대상에서 선택 결과가 반환되었습니다.");
    }

    private static void Require(bool condition, string check)
    {
        if (!condition)
            throw new InvalidOperationException($"플레이어 대상 검사 실패 - {check}");
    }
}
