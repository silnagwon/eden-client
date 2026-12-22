using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>플레이어 손패를 중앙 기준으로 겹쳐 배치합니다.</summary>
public class PlayerHandView : MonoBehaviour
{
    public GameObject CardPrefab;
    [SerializeField, Min(0f)] private float _normalHeight = 0f;
    [SerializeField, Min(0f)] private float _selectedHeight = 42f;
    [SerializeField, Min(0f)] private float _minimumVisibleWidth = 28f;
    [SerializeField, Min(0f)] private float _maximumVisibleWidth = 110f;
    [SerializeField, Min(0f)] private float _sideTiltDegrees = 0f;

    public PlayerHandManager _PlayerHandManager;
    public List<Card> PlayerHand = new();
    private readonly List<RectTransform> _layoutCards = new();

    private void Start()
    {
        // 프리팹을 연결해 둔 빈 손패는 바로 3장으로 미리 볼 수 있습니다.
        if ((PlayerHand == null || PlayerHand.Count == 0) && CardPrefab != null)
            CreatePreviewHand(3);
    }

    private void Update()
    {
        if (CardPrefab == null)
            return;

        if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
            CreatePreviewHand(1);
        else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
            CreatePreviewHand(2);
        else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3))
            CreatePreviewHand(3);
    }

    public void PlayerHandInfoInput(List<Card> playerhand)
    {
        PlayerHand = playerhand != null ? new List<Card>(playerhand) : new List<Card>();
        CardShow();
    }

    public void CardShow()
    {
        if (PlayerHand == null)
            return;

        _layoutCards.Clear();
        foreach (Card card in PlayerHand)
        {
            if (card != null && card.transform is RectTransform rect)
                _layoutCards.Add(rect);
        }

        ArrangeCards();
    }

    /// <summary>Card 컴포넌트가 없어도 연결된 UI 프리팹으로 배치 모양을 시험합니다.</summary>
    public void CreatePreviewHand(int count)
    {
        if (CardPrefab == null || count < 0)
            return;

        foreach (RectTransform oldCard in _layoutCards)
        {
            if (oldCard != null && oldCard.gameObject != CardPrefab)
            {
                oldCard.gameObject.SetActive(false);
                Destroy(oldCard.gameObject);
            }
        }
        _layoutCards.Clear();
        PlayerHand ??= new List<Card>();
        PlayerHand.Clear();

        // 씬에 이미 놓아 둔 같은 카드 이미지들을 먼저 사용합니다.
        Image prefabImage = CardPrefab.GetComponent<Image>();
        if (prefabImage != null && prefabImage.sprite != null)
        {
            foreach (Image image in GetComponentsInChildren<Image>(true))
            {
                if (_layoutCards.Count >= count)
                    break;
                if (image == prefabImage || image.sprite != prefabImage.sprite || image.transform == transform)
                    continue;
                if (image.transform is RectTransform existingRect)
                    _layoutCards.Add(existingRect);
            }
        }

        while (_layoutCards.Count < count)
        {
            GameObject instance = Instantiate(CardPrefab, transform, false);
            RectTransform rect = instance.transform as RectTransform;
            if (rect == null)
            {
                Destroy(instance);
                Debug.LogError("CardPrefab은 UI용 RectTransform을 가진 오브젝트여야 합니다.", this);
                break;
            }
            _layoutCards.Add(rect);
        }

        foreach (RectTransform rect in _layoutCards)
        {
            HandCardClick click = rect.GetComponent<HandCardClick>();
            if (click == null)
                click = rect.gameObject.AddComponent<HandCardClick>();
            click.Bind(this, rect);
        }

        ArrangeCards();
    }

    private void ArrangeCards()
    {
        int count = _layoutCards.Count;
        if (count == 0)
            return;

        float cardWidth = GetCardWidth();
        float visibleWidth = count <= 1
            ? cardWidth
            : Mathf.Clamp(cardWidth / (count - 1), _minimumVisibleWidth, _maximumVisibleWidth);
        visibleWidth = Mathf.Min(visibleWidth, cardWidth);
        float step = count <= 1 ? 0f : cardWidth - visibleWidth;

        // 인덱스가 홀수일 때 중앙에 카드가 놓이고, 짝수일 때 중앙선을 기준으로 대칭됩니다.
        float center = (count - 1) * 0.5f;
        for (int i = 0; i < count; i++)
        {
            RectTransform rect = _layoutCards[i];
            if (rect == null)
                continue;

            rect.SetParent(transform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            float x = (i - center) * step;
            float angle = count <= 1 ? 0f : (i - center) * _sideTiltDegrees;
            rect.anchoredPosition = new Vector2(x, _normalHeight);
            rect.localRotation = Quaternion.Euler(0f, 0f, -angle);

            HandCardClick click = rect.GetComponent<HandCardClick>();
            if (click == null)
                click = rect.gameObject.AddComponent<HandCardClick>();
            click.Bind(this, rect);

            // 뒤에 있는 카드를 나중에 그려 앞 카드의 오른쪽 가장자리를 덮습니다.
            rect.SetSiblingIndex(i);
        }
    }

    internal void SelectCard(RectTransform selected)
    {
        if (selected == null)
            return;

        for (int i = 0; i < _layoutCards.Count; i++)
        {
            RectTransform rect = _layoutCards[i];
            if (rect == null)
                continue;

            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x,
                rect == selected ? _normalHeight + _selectedHeight : _normalHeight);
        }

        // 선택 카드는 겹친 카드 위에 보이도록 맨 앞으로 올립니다.
        selected.SetAsLastSibling();
    }

    private float GetCardWidth()
    {
        foreach (RectTransform rect in _layoutCards)
        {
            if (rect == null)
                continue;

            float width = rect.rect.width;
            if (width > 0f)
                return width;
        }

        return 160f;
    }
}
