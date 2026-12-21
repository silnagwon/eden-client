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
            Debug.Log("플레이어 카드 행동 및 Mock 요청 검사 통과");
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
            var mock = tester.MockSender;
            Require(tester.TestPlayers.TryGetLocalPlayer(out var owner), "로컬 등록");
            var hand = owner.GetComponent<PlayerHandManager>();
            var cards = owner.PlayerHands.ToArray();
            int hp = owner.PayerHp;
            Require(cards.Length == 5 && !action.IsBusy && !action.IsWindowOpen, "손패 초기화");
            Task<CardSendResult?> Use(uint id) => action.TryUseCardAsync(id, timeout.Token);
            Button[] Buttons<T>() where T : SelectionButtonList =>
                root.GetComponentsInChildren<T>().SelectMany(s => s.GetComponentsInChildren<Button>())
                    .Where(b => b.name == "PlayerButton(Clone)" || b.name == "CardBack(Clone)").ToArray();

            Require(await Use(1003) == null, "기회 밖 입력 거부");
            uint[] ids = { 1003, 9999 };
            action.OpenWindow(ids);
            ids[0] = 1001;
            Require(await Use(9999) == null && await Use(1001) == null, "미보유 및 허용 목록 외 입력 거부");
            Require(hand.TryGetCard(1003, out var supply) && supply.GetComponent<Image>().raycastTarget, "손패 입력");
            var click = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(supply.gameObject, click, ExecuteEvents.pointerClickHandler);
            ExecuteEvents.Execute(supply.gameObject, click, ExecuteEvents.pointerClickHandler);
            Require(mock.AttemptCount == 1 && mock.LastSelection.CardInstanceId == 1003 &&
                !supply.GetComponent<Image>().raycastTarget && await Use(1003) == null, "보급 연타 및 재제출 차단");

            uint[] targets = { 202 };
            void Open() => action.OpenWindow(new uint[] { 1001, 1002, 1003 }, _ => targets);
            Open();
            var pending = Use(1001);
            Require(action.IsSelecting && !action.IsSending && await Use(1001) == null &&
                await Use(1003) == null, "선택 중 동일·다른 카드 차단");
            Buttons<PlayerSelector>().Single().onClick.Invoke();
            Require((await pending)?.Status == CardSendStatus.Sent && mock.LastSelection.TargetPlayerId == 202 &&
                mock.LastSelection.CardInstanceId == 1001 && mock.AttemptCount == 2, "공격 전송");
            Open();
            pending = Use(1002);
            action.CancelSelection();
            await Expect<OperationCanceledException>(pending);
            Require(!action.IsBusy && action.IsWindowOpen && mock.AttemptCount == 2, "취소 후 재선택");
            pending = Use(1002);
            Buttons<PlayerSelector>().Single().onClick.Invoke();
            Require((await pending)?.Status == CardSendStatus.Sent && mock.LastSelection.TargetPlayerId == 202 &&
                mock.LastSelection.CardInstanceId == 1002 && mock.AttemptCount == 3, "회복 전송");

            action.OpenWindow(new uint[] { 1004, 1005 });
            Require(await Use(1004) == null && await Use(1005) == null, "외부 입력 없는 방어·약탈 거부");
            foreach (var timing in new[] { DefenseCard.Timing.MorningReaction, DefenseCard.Timing.NightSubmission })
            {
                action.OpenWindow(new uint[] { 1004 }, timing: timing);
                pending = Use(1004);
                if (timing == DefenseCard.Timing.MorningReaction)
                    root.GetComponentInChildren<DefenseSelectionUI>().GetComponentsInChildren<Button>()
                        .Single(b => b.name == "Confirm").onClick.Invoke();
                Require((await pending)?.Status == CardSendStatus.Sent && mock.LastDefenseTiming == timing &&
                    mock.LastSelection.CardInstanceId == 1004, "방어 시점 유지");
            }

            action.OpenWindow(new uint[] { 1005 }, _ => targets, lootProvider: (id, token) =>
                Task.FromResult(new LootCardOptions(id, new uint[] { 77 })));
            pending = Use(1005);
            Buttons<PlayerSelector>().Single().onClick.Invoke();
            while (!pending.IsCompleted && Buttons<TargetCardSelector>().Length == 0)
                await Awaitable.NextFrameAsync(timeout.Token);
            Buttons<TargetCardSelector>().Single().onClick.Invoke();
            Require((await pending)?.Status == CardSendStatus.Sent && mock.LastSelection.TargetPlayerId == 202 &&
                mock.LastSelection.TargetCardInstanceId == 77 && mock.LastDefenseTiming == null &&
                mock.AttemptCount == 6, "약탈 2단계 전송");
            Require(owner.PlayerHands.SequenceEqual(cards) && hp == owner.PayerHp, "승인 전 상태 보존");

            Open();
            pending = Use(1001);
            targets = Array.Empty<uint>();
            Buttons<PlayerSelector>().Single().onClick.Invoke();
            await Expect<PlayerTargetSelection.InvalidatedException>(pending);
            await Expect<InvalidOperationException>(Use(1001));
            targets = new uint[] { 202 };
            using var external = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            pending = action.TryUseCardAsync(1001, external.Token);
            external.Cancel();
            await Expect<OperationCanceledException>(pending);
            pending = Use(1001);
            action.CloseWindow();
            await Expect<OperationCanceledException>(pending);
            Require(!action.IsWindowOpen && !action.IsBusy, "외부 기회 종료");
            Open();
            pending = Use(1001);
            owner.gameObject.SetActive(false);
            await Expect<OperationCanceledException>(pending);
            owner.gameObject.SetActive(true);
            Require(!action.IsWindowOpen && !action.IsBusy, "로컬 비활성화");
            Open();
            pending = Use(1001);
            Require(hand.RemoveCard(1001), "선택 중 제거");
            hand.AddCard(CardType.Attack, 1001);
            await Expect<OperationCanceledException>(pending);
            Require(hand.RemoveCard(1001) && await Use(1001) == null && mock.AttemptCount == 6 &&
                !action.IsBusy, "같은 ID 교체 및 제거 후 미전송");

            mock.SendMode = MockCardRequestSender.Mode.Failure;
            Require((await Use(1003))?.Status == CardSendStatus.Failed && await Use(1003) == null,
                "실패 후 자동 재전송 차단");
            mock.SendMode = MockCardRequestSender.Mode.Cancel;
            Open();
            Require((await Use(1003))?.Status == CardSendStatus.Canceled && mock.AttemptCount == 8 &&
                !action.IsBusy, "전송 취소 구분");
            Open();
            pending = Use(1002);
            Object.Destroy(owner.gameObject);
            await Expect<OperationCanceledException>(pending);
            Require(!tester.TestPlayers.TryGetLocalPlayer(out _) && mock.AttemptCount == 8 &&
                Buttons<PlayerSelector>().Length == 0, "로컬 삭제 후 미전송 및 UI 해제");
            await CheckDelayedSend(scope, root.GetComponentInChildren<CardFactory>());
        }
        finally
        {
            timeout.Cancel();
            Object.Destroy(scope);
        }
    }

    private static async Task CheckDelayedSend(GameObject scope, CardFactory factory)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player 1.prefab");
        var player = Object.Instantiate(prefab, scope.transform).GetComponent<PlayerInfo>();
        player.Initialize(0);
        var players = scope.AddComponent<PlayerRegistry>();
        Require(players.TryRegister(player, true), "지연 전송용 로컬 등록");
        var hand = player.GetComponent<PlayerHandManager>();
        hand.Initialize(factory, scope.transform);
        hand.AddCard(CardType.Supply, uint.MaxValue);
        var action = player.gameObject.AddComponent<PlayerCardAction>();
        var completion = new TaskCompletionSource<bool>();
        CancellationToken sending = default;
        int attempts = 0;
        action.Initialize(players, hand, new CardRequestSender((selection, timing, token) =>
        {
            sending = token;
            attempts++;
            if (attempts == 3)
                throw new InvalidOperationException("전송 예외 테스트");
            return completion.Task;
        }));
        action.OpenWindow(new[] { uint.MaxValue });
        var pending = action.TryUseCardAsync(uint.MaxValue);
        action.OpenWindow(new[] { uint.MaxValue });
        Require(action.IsSending && !action.IsSelecting && sending.IsCancellationRequested &&
            await action.TryUseCardAsync(uint.MaxValue) == null && attempts == 1, "전송 중 중복 및 기회 교체");
        completion.SetResult(true);
        Require((await pending)?.Status == CardSendStatus.Sent && !action.IsBusy && action.IsWindowOpen &&
            (await action.TryUseCardAsync(uint.MaxValue))?.Status == CardSendStatus.Sent && attempts == 2,
            "늦은 전송 완료와 새 기회 분리");
        action.OpenWindow(new[] { uint.MaxValue });
        var failure = await action.TryUseCardAsync(uint.MaxValue);
        Require(failure?.Status == CardSendStatus.Failed && failure.Value.Error is InvalidOperationException &&
            !action.IsBusy && !action.IsWindowOpen && attempts == 3, "전송 예외 후 상태 정리");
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
