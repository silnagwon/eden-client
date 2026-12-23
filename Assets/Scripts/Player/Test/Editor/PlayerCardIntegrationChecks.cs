using System;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public static class PlayerCardIntegrationChecks
{
    [MenuItem("Tools/Card/Check Player Hand")]
    private static async void Run()
    {
        if (!Application.isPlaying)
        {
            Debug.Log("손패 검사를 시작하려면 Unity 상단의 ▶ Play를 누른 뒤 Tools → Card → Check Player Hand를 다시 실행하세요.");
            return;
        }

        try
        {
            await CheckAsync();
            Debug.Log("플레이어 손패 연동 검사 통과");
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
        }
    }

    public static async Task CheckAsync()
    {
        Require(Application.isPlaying, "Play Mode에서 실행하세요.");
        var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player 1.prefab");
        var spawner = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Card/Test/CardTestSpawner.prefab");
        var scope = new GameObject("PlayerHandCheck");
        try
        {
            // 자동 생성 스크립트는 실행하지 않고 테스트 DB가 연결된 팩토리만 복제한다.
            var factory = Object.Instantiate(spawner.GetComponentInChildren<CardFactory>(true), scope.transform);
            var player = Object.Instantiate(playerPrefab, scope.transform);
            var hand = player.GetComponent<PlayerHandManager>();
            var cards = player.GetComponent<PlayerInfo>().PlayerHands;
            var root = new GameObject("Hand", typeof(RectTransform)).transform;
            root.SetParent(scope.transform, false);
            hand.ClearHand();
            ExpectFailure<InvalidOperationException>(() => hand.AddCard(CardType.Attack, 0));
            ExpectFailure<ArgumentNullException>(() => hand.Initialize(null, root));
            ExpectFailure<ArgumentNullException>(() => hand.Initialize(factory, null));
            hand.Initialize(factory, root);

            foreach (CardId cardId in Enum.GetValues(typeof(CardId)))
            {
                CardType type = CardIdMapping.ToCardType(cardId)
                    ?? throw new InvalidOperationException($"{cardId} 카드 매핑이 없습니다.");
                uint id = (uint)cards.Count;
                Card card = hand.AddCard(type, id);
                Require(card.IsInitialized && card.CardType == type && card.CardInstanceId == id, "카드 초기화");
                Require(hand.TryGetCard(id, out Card found) && found == card && cards[^1] == card, "카드 조회");
                Require(card.transform.parent == root && root.childCount == cards.Count, "손패 부모와 개수");
            }

            Card first = cards[0];
            Card second = hand.AddCard(CardType.Attack, uint.MaxValue);
            int count = cards.Count;
            ExpectFailure<InvalidOperationException>(() => hand.Initialize(factory, scope.transform));
            ExpectFailure<InvalidOperationException>(() => hand.AddCard(CardType.Heal, 0));
            ExpectFailure<ArgumentOutOfRangeException>(() => hand.AddCard((CardType)uint.MaxValue, 99));
            Require(cards.Count == count && root.childCount == count && cards[0] == first, "실패 시 기존 손패 유지");
            Require(hand.RemoveCard(0) && !hand.RemoveCard(0) && !hand.TryGetCard(0, out _), "개별 제거");
            Require(!first.gameObject.activeSelf && first.transform.parent == null, "제거 즉시 숨김 및 분리");
            Card replacement = hand.AddCard(CardType.Attack, 0);
            await Awaitable.NextFrameAsync();
            Require(first == null && hand.TryGetCard(0, out Card current) && current == replacement, "ID 재사용");
            Require(hand.TryGetCard(uint.MaxValue, out Card other) && other == second, "동일 종류의 다른 카드 유지");

            Object.Destroy(second.gameObject);
            await Awaitable.NextFrameAsync();
            Require(!hand.TryGetCard(uint.MaxValue, out _) && cards.Count == count - 1, "외부 파괴 반영");
            hand.ClearHand();
            hand.ClearHand();
            Require(cards.Count == 0 && root.childCount == 0, "전체 제거");
            Card last = hand.AddCard(CardType.Supply, 0);
            Require(cards.Count == 1 && last.transform.parent == root, "초기화 유지");
            Object.Destroy(player);
            await Awaitable.NextFrameAsync();
            await Awaitable.NextFrameAsync();
            Require(last == null && replacement == null && cards.Count == 0 && root.childCount == 0, "플레이어 제거");
        }
        finally
        {
            Object.Destroy(scope);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void ExpectFailure<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException($"{typeof(T).Name} 예외가 발생해야 합니다.");
    }
}
