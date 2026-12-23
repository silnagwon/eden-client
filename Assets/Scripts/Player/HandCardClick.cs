using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>손패 카드 클릭을 PlayerHandView에 전달합니다.</summary>
[DisallowMultipleComponent]
public sealed class HandCardClick : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    private PlayerHandView _handView;
    private RectTransform _card;

    internal void Bind(PlayerHandView handView, RectTransform card)
    {
        _handView = handView;
        _card = card;
    }

    public void OnPointerEnter(PointerEventData eventData) => _handView?.SetHovered(_card, true);
    public void OnPointerExit(PointerEventData eventData) => _handView?.SetHovered(_card, false);

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
            _handView?.SelectCard(_card);
    }
}
