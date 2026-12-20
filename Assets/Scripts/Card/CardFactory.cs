using System;
using UnityEngine;

public sealed class CardFactory : MonoBehaviour
{
    [Serializable]
    private struct PrefabEntry
    {
        public CardType CardType;
        public GameObject Prefab;
    }

    [SerializeField] private CardDatabase _database;
    [SerializeField] private AttackSelectionUI _attackSelectionUI;
    [SerializeField] private HealSelectionUI _healSelectionUI;
    [SerializeField] private DefenseSelectionUI _defenseSelectionUI;
    [SerializeField] private LootSelectionUI _lootSelectionUI;
    [SerializeField] private PrefabEntry[] _prefabs =
    {
        new() { CardType = CardType.Attack },
        new() { CardType = CardType.Heal },
        new() { CardType = CardType.Defense },
        new() { CardType = CardType.Loot },
        new() { CardType = CardType.Supply }
    };

    /// <summary>생성한 카드의 소유권은 호출자에게 있습니다. 잘못된 등록이나 데이터는 예외로 알립니다.</summary>
    public Card CreateCard(CardType cardType, uint cardInstanceId, Transform parent)
    {
        if (parent == null)
            throw new ArgumentNullException(nameof(parent));

        GameObject prefab = GetPrefab(cardType);
        if (_database == null)
            throw new InvalidOperationException("CardDatabase가 연결되지 않았습니다.");
        if (!_database.TryGetCardData(cardType, out var data))
            throw new InvalidOperationException($"{cardType} 카드 데이터가 없거나 중복되었습니다.");
        if (data.CardImage == null || string.IsNullOrWhiteSpace(data.Description))
            throw new InvalidOperationException($"{cardType} 카드 이미지 또는 설명이 비어 있습니다.");

        GameObject instance = Instantiate(prefab, parent, false);
        try
        {
            Card card = instance.GetComponent<Card>();
            card.Initialize(cardInstanceId);
            if (card is AttackCard attack)
                attack.BindSelectionUI(_attackSelectionUI);
            else if (card is HealCard heal)
                heal.BindSelectionUI(_healSelectionUI);
            else if (card is DefenseCard defense)
                defense.BindSelectionUI(_defenseSelectionUI);
            else if (card is LootCard loot)
                loot.BindSelectionUI(_lootSelectionUI);

            if (!instance.TryGetComponent<CardView>(out var view))
                throw new InvalidOperationException($"{cardType} 카드 루트에 CardView가 없습니다.");

            view.Apply(data);
            return card;
        }
        catch
        {
            // Destroy가 지연되는 동안에도 실패한 카드가 보이거나 레이아웃에 남지 않게 합니다.
            instance.SetActive(false);
            instance.transform.SetParent(null, false);
            if (Application.isPlaying)
                Destroy(instance);
            else
                DestroyImmediate(instance);
            throw;
        }
    }

    private GameObject GetPrefab(CardType cardType)
    {
        if (!Enum.IsDefined(typeof(CardType), cardType))
            throw new ArgumentOutOfRangeException(nameof(cardType), cardType, "정의되지 않은 카드 종류입니다.");

        bool found = false;
        GameObject prefab = null;
        foreach (var entry in _prefabs)
        {
            if (entry.CardType != cardType)
                continue;
            if (found)
                throw new InvalidOperationException($"{cardType} 카드 프리팹이 중복 등록되었습니다.");

            found = true;
            prefab = entry.Prefab;
        }

        if (!found)
            throw new InvalidOperationException($"{cardType} 카드 프리팹이 등록되지 않았습니다.");
        if (prefab == null)
            throw new InvalidOperationException($"{cardType} 카드 프리팹 참조가 없습니다.");

        var cards = prefab.GetComponents<Card>();
        if (cards.Length != 1)
            throw new InvalidOperationException($"{prefab.name} 루트에는 Card 컴포넌트가 하나만 있어야 합니다.");
        if (cards[0].CardType != cardType)
            throw new InvalidOperationException($"{cardType} 등록에 {cards[0].CardType} 카드가 연결되었습니다.");

        return prefab;
    }
}
