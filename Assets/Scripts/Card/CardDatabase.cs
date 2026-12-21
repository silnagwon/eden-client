using System;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "CardDatabase", menuName = "Card/Card Database")]
public sealed class CardDatabase : ScriptableObject
{
    [SerializeField] private List<CardData> _cards = new();
    [NonSerialized] private Dictionary<CardType, CardData> _cardsByType;

    private void OnEnable()
    {
        _cardsByType = null;
    }

    private void OnValidate()
    {
        _cardsByType = null;
    }

    /// <summary>한 번만 등록된 종류를 조회합니다. 이미지와 설명의 완성 여부는 별도로 검사합니다.</summary>
    public bool TryGetCardData(CardType type, out CardData data)
    {
        _cardsByType ??= BuildLookup();
        return _cardsByType.TryGetValue(type, out data) && data != null;
    }

    /// <summary>미등록, 중복 또는 정의되지 않은 종류는 null을 반환합니다.</summary>
    public CardData GetCardData(CardType type)
    {
        return TryGetCardData(type, out var data) ? data : null;
    }

    public Sprite GetImage(CardType type) => GetCardData(type)?.CardImage;

    public string GetDescription(CardType type)
    {
        string description = GetCardData(type)?.Description;
        return string.IsNullOrWhiteSpace(description) ? string.Empty : description;
    }

    public IReadOnlyList<string> ValidateData()
    {
        var issues = new List<string>();
        _cardsByType = BuildLookup(issues);

        foreach (CardType type in Enum.GetValues(typeof(CardType)))
        {
            if (!_cardsByType.ContainsKey(type))
                issues.Add($"{type} 카드가 등록되지 않았습니다.");
        }

        return issues;
    }

    [ContextMenu("Validate Card Data")]
    private void LogValidation()
    {
        var issues = ValidateData();
        if (issues.Count == 0)
            Debug.Log("모든 카드 데이터가 정상적으로 등록되었습니다.", this);
        else
            Debug.LogWarning(string.Join("\n", issues), this);
    }

    private Dictionary<CardType, CardData> BuildLookup(List<string> issues = null)
    {
        var lookup = new Dictionary<CardType, CardData>();
        for (int i = 0; i < _cards.Count; i++)
        {
            CardData data = _cards[i];
            if (data == null)
            {
                issues?.Add($"Cards[{i}] 항목이 비어 있습니다.");
                continue;
            }

            CardType type = data.CardType;
            if (!Enum.IsDefined(typeof(CardType), type))
            {
                issues?.Add($"Cards[{i}]의 카드 종류({type})가 정의되지 않았습니다.");
                continue;
            }

            // 순서에 따라 다른 데이터가 선택되지 않도록 중복 키는 조회를 차단합니다.
            if (!lookup.TryAdd(type, data))
            {
                lookup[type] = null;
                issues?.Add($"Cards[{i}]에 {type} 카드가 중복 등록되었습니다.");
            }

            if (issues == null)
                continue;

            if (data.CardImage == null)
                issues.Add($"Cards[{i}] {type} 이미지가 없습니다.");
            if (string.IsNullOrWhiteSpace(data.Description))
                issues.Add($"Cards[{i}] {type} 설명이 없습니다.");
        }

        return lookup;
    }
}
