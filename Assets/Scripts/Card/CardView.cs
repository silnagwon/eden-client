using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>카드 앞면의 공통 표시만 담당합니다.</summary>
[DisallowMultipleComponent]
public sealed class CardView : MonoBehaviour
{
    [SerializeField] private Image _cardImage;
    [SerializeField] private Text _description;

    internal Sprite FaceSprite => _cardImage.sprite;

    internal void Apply(CardData data)
    {
        if (_cardImage == null || _description == null || _description.font == null)
            throw new InvalidOperationException($"{data.CardType} 카드의 이미지, 설명 또는 폰트 참조가 없습니다.");

        _cardImage.sprite = data.CardImage;
        _description.text = data.Description;
    }
}
