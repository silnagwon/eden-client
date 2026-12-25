using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>손패의 호버, 클릭과 포인터 드래그를 구분합니다.</summary>
[DisallowMultipleComponent]
public sealed class HandCardClick : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler,
    IBeginDragHandler, IDragHandler, IEndDragHandler
{
    private PlayerHandView _handView;
    private RectTransform _card;
    private Card _source;
    private TMPro.TMP_Text _badge;
    private Eden.Game.CardDropResolver Drops => _handView != null ? _handView.Drops : null;
    internal bool UsesDrops => Drops != null;
    internal string PlanLabel => _badge != null && _badge.isActiveAndEnabled ? _badge.text : null;

    internal void ShowPlan(UnityEngine.UI.Image template, string text)
    {
        if (_badge == null)
        {
            if (text == null) return;
            var view = Instantiate(template, transform, false);
            view.name = "PlanBadge";
            _badge = view.GetComponentInChildren<TMPro.TMP_Text>(true);
        }
        _badge.transform.parent.gameObject.SetActive(text != null);
        if (text != null) _badge.text = text;
    }

    internal void Bind(PlayerHandView handView, RectTransform card)
    {
        _handView = handView;
        _card = card;
        if (_source == null) _source = card.GetComponent<Card>();
    }

    public void OnPointerEnter(PointerEventData eventData) => _handView?.SetHovered(_card, true);
    public void OnPointerExit(PointerEventData eventData) => _handView?.SetHovered(_card, false);

    private void OnDisable()
    {
        if (_handView != null) _handView.SetHovered(_card, false);
        if (Drops != null && Drops.Source == _source) Drops.CancelDrag();
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (!UsesDrops || eventData.button != PointerEventData.InputButton.Left) return;
        if (Drops.Begin(_source, eventData)) eventData.eligibleForClick = false;
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (Drops != null) Drops.Move(_source, eventData);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (Drops != null) Drops.End(_source, eventData);
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (UsesDrops && eventData.button == PointerEventData.InputButton.Right)
            Drops.CancelPlan(_source);
        else if (!UsesDrops && eventData.button == PointerEventData.InputButton.Left)
            _handView?.SelectCard(_card);
    }
}
