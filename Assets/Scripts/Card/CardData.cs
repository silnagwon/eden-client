using System;
using UnityEngine;

/// <summary>같은 종류의 카드가 공유하는 표시 데이터입니다.</summary>
[Serializable]
public sealed class CardData
{
    [SerializeField] private CardType _cardType;
    [SerializeField] private Sprite _cardImage;
    [SerializeField, TextArea(2, 6)] private string _description;

    public CardType CardType => _cardType;
    public Sprite CardImage => _cardImage;
    public string Description => _description;
}
