using System.Collections.Generic;
using Eden.Game;
using UnityEngine;

/// <summary>플레이어 손패를 중앙 기준으로 겹쳐 배치합니다.</summary>
public class PlayerHandView : MonoBehaviour
{
    [SerializeField, Min(0f)] private float _normalHeight = 250f;
    [SerializeField, Min(0f)] private float _selectedHeight = 70f;
    [SerializeField, Min(0f)] private float _hoverHeight = 24f;
    [SerializeField, Min(0f)] private float _minimumVisibleWidth = 6f;
    [SerializeField, Min(0f)] private float _maximumVisibleWidth = 110f;
    [SerializeField, Min(0f)] private float _sideTiltDegrees = 6f;
    [SerializeField, Min(0f)] private float _sideDropPerCard = 32f;
    [SerializeField, Min(1f)] private float _liftSpeed = 700f;
    [SerializeField, Min(0f)] private float _maximumHandWidth = 1300f;
    [SerializeField, Min(0f)] private float _sideClearance;
    [SerializeField, Range(0.5f, 1f)] private float _cardScale = 1f;
    [SerializeField] private RectTransform _layoutRoot;
    [SerializeField] private CardFactory _cardFactory;

    public List<Card> PlayerHand = new();
    private readonly List<RectTransform> _layoutCards = new();
    private RectTransform _selectedCard;
    private RectTransform _hoveredCard;
    private Card _dragPreview;
    private bool _cardInputEnabled = true;
    private Vector2 _layoutSize;
    private Rect _safeArea;
    private Vector2 _handOrigin;

    internal CardFactory Factory => _cardFactory;
    internal Transform HandRoot => LayoutParent;
    internal CardDropResolver Drops { get; set; }
    internal bool AcceptsDrag(Card card) => isActiveAndEnabled && _cardInputEnabled && PlayerHand.Contains(card);

    internal void ShowPlans(UnityEngine.UI.Image template, PlayerCardAction cards, GameState state)
    {
        bool planning = cards != null && cards.IsOpenFor(PlayerCardAction.SelectionMode.Morning);
        foreach (var card in PlayerHand)
        {
            if (card == null || !card.TryGetComponent<HandCardClick>(out var input)) continue;
            string text = null;
            if (planning)
            {
                for (int i = 0; i < cards.Selections.Count; i++)
                {
                    var item = cards.Selections[i];
                    if (item.CardInstanceId != card.CardInstanceId) continue;
                    string target = item.TargetPlayerId is uint id ? state.NicknameOf(id) : "보급";
                    text = $"{i + 1} · {target}";
                    break;
                }
            }
            input.ShowPlan(template, text);
        }
    }

    private void OnEnable()
    {
        var flow = GameFlowController.Instance;
        if (_cardFactory != null && flow != null && flow.TryGetComponent<PlayerStateSync>(out var sync))
            sync.AttachHandView(this);
    }

    private void OnDisable()
    {
        if (Drops != null) Drops.CancelDrag();
        _hoveredCard = null;
        _dragPreview = null;
        var flow = GameFlowController.Instance;
        if (flow != null && flow.TryGetComponent<PlayerStateSync>(out var sync))
            sync.DetachHandView(this);
    }

    private void Update()
    {
        if (_layoutCards.Count == 0) return;
        if (_layoutRoot != null && (_layoutSize != _layoutRoot.rect.size || _safeArea != GameHud.NormalizedSafeArea))
            ArrangeCards();
        AnimateSelectedCard();
    }

    //PlayerHandInfoInput()이걸로 리스트 되면 실행됨
    public void PlayerHandInfoInput(IReadOnlyList<Card> playerhand)
    {
        PlayerHand = playerhand != null ? new List<Card>(playerhand) : new List<Card>();
        _selectedCard = null;
        CardShow();
    }

    public void CardShow()
    {
        if (PlayerHand == null)
            return;

        ResolveLayoutRoot();
        _layoutCards.Clear();
        foreach (Card card in PlayerHand)
        {
            if (card != null && card.transform is RectTransform rect)
                _layoutCards.Add(rect);
        }

        // 스냅샷에서 계속 사용하는 카드만 미리보기를 유지한다.
        if (!_layoutCards.Contains(_hoveredCard)) _hoveredCard = null;
        if (!PlayerHand.Contains(_dragPreview)) _dragPreview = null;
        ArrangeCards();
    }

    private void ArrangeCards()
    {
        int count = _layoutCards.Count;
        if (count == 0)
            return;

        var first = _layoutCards.Find(card => card != null);
        if (first == null) return;
        float cardWidth = first.rect.width * _cardScale;
        float available = _maximumHandWidth;
        if (_layoutRoot != null)
        {
            _layoutSize = _layoutRoot.rect.size;
            _safeArea = GameHud.NormalizedSafeArea;
            // 카드의 앵커는 하단 중앙이다.
            _handOrigin = Vector2.Scale(_layoutSize, new Vector2(_safeArea.center.x - 0.5f, _safeArea.yMin));
            float safeWidth = _layoutSize.x * _safeArea.width;
            available = Mathf.Min(available, Mathf.Max(cardWidth, safeWidth - 2f * _sideClearance));
        }
        float visibleWidth = count <= 1
            ? cardWidth
            : Mathf.Clamp(_minimumVisibleWidth + Mathf.Max(0, count - 3) *
                ((_maximumVisibleWidth - _minimumVisibleWidth) / 4f),
                _minimumVisibleWidth, _maximumVisibleWidth);
        visibleWidth = Mathf.Min(visibleWidth * _cardScale, cardWidth);
        float step = count <= 1 ? 0f : cardWidth - visibleWidth;
        if (count > 1 && available > 0f)
        {
            float angle = Mathf.Min(15f, (count - 1) * 0.5f * _sideTiltDegrees) * Mathf.Deg2Rad;
            float rotatedWidth = cardWidth * Mathf.Cos(angle) + first.rect.height * _cardScale * Mathf.Sin(angle);
            step = Mathf.Min(step, Mathf.Max(0f, available - rotatedWidth) / (count - 1));
        }

        // 인덱스가 홀수일 때 중앙에 카드가 놓이고, 짝수일 때 중앙선을 기준으로 대칭됩니다.
        float center = (count - 1) * 0.5f;
        for (int i = 0; i < count; i++)
        {
            RectTransform rect = _layoutCards[i];
            if (rect == null)
                continue;

            rect.SetParent(LayoutParent, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.localScale = Vector3.one * _cardScale;
            float x = (i - center) * step;
            float angle = Mathf.Clamp((i - center) * _sideTiltDegrees, -15f, 15f);
            rect.anchoredPosition = new Vector2(_handOrigin.x + x, BaseHeight(i - center));
            rect.localRotation = Quaternion.Euler(0f, 0f, -angle);

            HandCardClick click = rect.GetComponent<HandCardClick>();
            if (click == null)
                click = rect.gameObject.AddComponent<HandCardClick>();
            click.Bind(this, rect);

            // 뒤에 있는 카드를 나중에 그려 앞 카드의 오른쪽 가장자리를 덮습니다.
            rect.SetSiblingIndex(i);
        }
    }

    private float BaseHeight(float offset) =>
        _handOrigin.y + _normalHeight - Mathf.Min(Mathf.Abs(offset) * _sideDropPerCard, 6f * _sideDropPerCard);

    internal void SelectCard(RectTransform selected)
    {
        // 게임 중에는 실제로 고른 카드만 올린다. 클릭은 PlayerCardAction이 처리한다.
        if (!_cardInputEnabled || selected == null || GameFlowController.Instance != null)
            return;

        // 같은 카드를 다시 누르면 선택을 해제하고 기본 겹침 순서를 복원합니다.
        if (_selectedCard == selected)
        {
            _selectedCard = null;
            ArrangeCards();
            return;
        }

        _selectedCard = selected;
        ArrangeCards();
        selected.SetAsLastSibling();
    }

    internal void SetCardInputEnabled(bool enabled)
    {
        _cardInputEnabled = enabled;
        if (!enabled && Drops != null) Drops.CancelDrag();
        if (enabled || _selectedCard == null) return;
        _selectedCard = null;
        ArrangeCards();
    }

    private void AnimateSelectedCard()
    {
        float center = (_layoutCards.Count - 1) * 0.5f;
        for (int i = 0; i < _layoutCards.Count; i++)
        {
            RectTransform rect = _layoutCards[i];
            if (rect == null)
                continue;

            float baseY = BaseHeight(i - center);
            float targetY = baseY + (IsLifted(rect) ? _selectedHeight : rect == _hoveredCard ? _hoverHeight : 0f);
            Vector2 position = rect.anchoredPosition;
            position.y = Mathf.MoveTowards(position.y, targetY, _liftSpeed * Time.deltaTime);
            rect.anchoredPosition = position;
        }
    }

    internal bool IsLifted(RectTransform rect)
    {
        var flow = GameFlowController.Instance;
        if (flow == null) return rect == _selectedCard;
        return flow.Cards != null && rect.TryGetComponent<Card>(out var card) && flow.Cards.IsChosen(card);
    }

    internal IReadOnlyList<RectTransform> LayoutCards => _layoutCards;

    /// <summary>마우스를 올린 카드입니다. 없으면 null입니다.</summary>
    internal Card HoveredCard => _hoveredCard != null && _hoveredCard.TryGetComponent<Card>(out var card) ? card : null;

    internal Card PreviewCard => isActiveAndEnabled && _cardInputEnabled
        ? (_dragPreview != null ? _dragPreview : HoveredCard) : null;

    /// <summary>드래그 시작 시 해당 카드, 취소나 종료 시 null을 전달한다.</summary>
    public void SetDragPreview(Card card) =>
        _dragPreview = card != null && PlayerHand.Contains(card) ? card : null;

    internal void SetHovered(RectTransform card, bool hovered)
    {
        if (hovered && _layoutCards.Contains(card)) _hoveredCard = card;
        else if (_hoveredCard == card) _hoveredCard = null;
    }

    private Transform LayoutParent => _layoutRoot != null ? _layoutRoot : transform;

    private void ResolveLayoutRoot()
    {
        if (_layoutRoot != null)
            return;

        _layoutRoot = transform as RectTransform;
    }
}
