using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public static class PlayerCardActionChecks
{
    [MenuItem("Tools/Card/Check Player Action")]
    private static async void Run()
    {
        if (!Application.isPlaying || EditorApplication.isPaused)
        {
            Debug.Log("Play Mode에서 일시 정지를 풀고 Tools → Card → Check Player Action을 실행하세요.");
            return;
        }

        try
        {
            await CheckAsync();
            Debug.Log("플레이어 카드 선택 검사 통과");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public static async Task CheckAsync()
    {
        var scope = new GameObject("PlayerActionCheck");
        scope.SetActive(false);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Card/Test/CardSelectionTester.prefab");
            var root = Object.Instantiate(prefab, scope.transform);
            if (EventSystem.current != null)
                root.GetComponentInChildren<EventSystem>(true).gameObject.SetActive(false);
            scope.SetActive(true);
            await Awaitable.NextFrameAsync();
            await Awaitable.NextFrameAsync();

            var tester = root.GetComponent<CardSelectionTester>();
            var action = tester.TestAction;
            Require(tester.TestPlayers.TryGetLocalPlayer(out var owner), "로컬 등록");
            var hand = owner.GetComponent<PlayerHandManager>();
            var cards = owner.PlayerHands.ToArray();
            int hp = owner.PayerHp;
            Require(cards.Length == 5 && !action.IsBusy && !action.IsWindowOpen, "손패 초기화");
            Task<CardSelectionResult> Select(uint id) => action.TrySelectCardAsync(id, timeout.Token);
            Button[] TargetButtons() => root.GetComponentsInChildren<PlayerSelector>()
                .SelectMany(selector => selector.GetComponentsInChildren<Button>())
                .Where(button => button.name == "PlayerButton(Clone)").ToArray();

            Require(await Select(1003) == null, "기회 밖 입력 거부");
            uint[] ids = { 1003, 9999 };
            action.OpenWindow(PlayerCardAction.SelectionMode.Morning, ids);
            ids[0] = 1001;
            Require(await Select(9999) == null && await Select(1001) == null, "미보유 및 허용 목록 외 입력 거부");
            Require(hand.TryGetCard(1003, out var supply) && supply.GetComponent<Image>().raycastTarget, "손패 입력");
            var click = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(supply.gameObject, click, ExecuteEvents.pointerClickHandler);
            Require(action.Selections.Count == 1 && action.Selections[0].CardInstanceId == 1003 &&
                await Select(1003) == null && action.IsWindowOpen, "보급 중복 선택 방지");
            ExecuteEvents.Execute(supply.gameObject, click, ExecuteEvents.pointerClickHandler);
            Require(action.Selections.Count == 0 && action.IsWindowOpen, "다시 눌러 선택 해제");

            uint[] targets = { 202 };
            void Open() => action.OpenWindow(PlayerCardAction.SelectionMode.Morning,
                new uint[] { 1001, 1002, 1003, 1004, 1005 }, _ => targets);
            Open();
            Require((await Select(1003))?.CardInstanceId == 1003, "보급 선택");
            Require(await Select(1001) == null && action.Selections.Single().CardInstanceId == 1003,
                "낮 공용 선택에서 두 번째 카드 누적 차단");
            Require(action.RemoveSelection(1003) && !action.RemoveSelection(1003), "선택 결과 제거");
            var pending = Select(1001);
            Require(action.IsSelecting && await Select(1001) == null && await Select(1002) == null, "입력 대기 중 추가 선택 차단");
            TargetButtons().Single().onClick.Invoke();
            Require((await pending)?.TargetPlayerId == 202 && action.Selections.Single().CardInstanceId == 1001,
                "공격 대상 선택 결과 확인");
            action.ClearSelections();

            targets = new[] { owner.PlayerId };
            pending = Select(1002);
            action.CancelSelection();
            await Expect<OperationCanceledException>(pending);
            Require(!action.IsBusy && action.IsWindowOpen && action.Selections.Count == 0, "취소한 선택은 저장하지 않음");
            pending = Select(1002);
            TargetButtons().Single().onClick.Invoke();
            Require((await pending)?.TargetPlayerId == owner.PlayerId, "회복 본인 선택");
            action.ClearSelections();
            Require(action.Selections.Count == 0 && action.IsWindowOpen, "선택 초기화 후 기회 유지");

            Require(await Select(1004) == null, "낮 일반 사용과 방어 반응 분리");
            action.OpenWindow(PlayerCardAction.SelectionMode.MorningReaction, new uint[] { 1003, 1004 });
            Require(await Select(1003) == null, "반응 창에서 일반 카드 제외");
            pending = Select(1004);
            root.GetComponentInChildren<DefenseSelectionUI>().GetComponentsInChildren<Button>()
                .Single(button => button.name == "Confirm").onClick.Invoke();
            Require((await pending)?.CardInstanceId == 1004 && action.Selections.Count == 1, "낮 방어 반응 입력");
            action.OpenWindow(PlayerCardAction.SelectionMode.Night, new uint[] { 1004 });
            Require((await Select(1004))?.TargetPlayerId == null && action.Selections.Count == 1, "밤 방어 대상 생략");

            action.OpenWindow(PlayerCardAction.SelectionMode.Investigate, new uint[] { 1003, 1004 }, discardLimit: 1);
            ExecuteEvents.Execute(supply.gameObject, click, ExecuteEvents.pointerClickHandler);
            Require(action.Selections.Single().CardInstanceId == 1003 && action.ToggleDiscardSelection(1004) &&
                action.Selections.Single().CardInstanceId == 1004, "경찰 조사 카드 선택 및 교체");
            Require(action.ToggleDiscardSelection(1004) && action.Selections.Count == 0, "경찰 조사 카드 선택 해제");

            targets = new[] { owner.PlayerId, 202u };
            Open();
            pending = Select(1005);
            TargetButtons().Single().onClick.Invoke();
            Require((await pending)?.TargetPlayerId == 202 && action.Selections.Count == 1, "약탈 한 번 선택으로 완료");
            Require(tester.TestPlayers.TryGetPlayer(202, out var target), "약탈 대상 등록");
            target.SetTargetable(false);
            Require(action.Selections.Count == 0, "선택한 대상 무효화");
            target.SetTargetable(true);
            Require(owner.PlayerHands.SequenceEqual(cards) && hp == owner.PayerHp, "선택 후 상태 보존");

            pending = Select(1001);
            targets = Array.Empty<uint>();
            TargetButtons().Single().onClick.Invoke();
            await Expect<PlayerTargetSelection.InvalidatedException>(pending);
            targets = new uint[] { 202 };
            using var external = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            pending = action.TrySelectCardAsync(1001, external.Token);
            external.Cancel();
            await Expect<OperationCanceledException>(pending);

            pending = Select(1001);
            action.CloseWindow();
            await Expect<OperationCanceledException>(pending);
            Require(!action.IsWindowOpen && !action.IsBusy && action.Selections.Count == 0, "외부 기회 종료");
            Open();
            pending = Select(1001);
            owner.gameObject.SetActive(false);
            await Expect<OperationCanceledException>(pending);
            owner.gameObject.SetActive(true);
            Require(!action.IsWindowOpen && !action.IsBusy, "로컬 비활성화");
            Open();
            pending = Select(1001);
            Require(hand.RemoveCard(1001), "선택 중 제거");
            hand.AddCard(CardType.Attack, 1001);
            await Expect<OperationCanceledException>(pending);
            Require(action.Selections.Count == 0 && !action.IsBusy, "같은 ID 교체 후 이전 선택 취소");
        }
        finally
        {
            timeout.Cancel();
            Object.Destroy(scope);
        }
    }

    private static async Task Expect<T>(Task task) where T : Exception
    {
        try { await task; }
        catch (T) { return; }
        throw new InvalidOperationException($"예상한 예외가 발생하지 않았습니다. {typeof(T).Name}");
    }

    private static void Require(bool condition, string check)
    {
        if (!condition)
            throw new InvalidOperationException($"카드 행동 검사 실패 - {check}");
    }
}
