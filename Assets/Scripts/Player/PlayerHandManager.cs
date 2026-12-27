using System;
using System.Collections.Generic;
using Eden.Network.Protocol;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class PlayerHandManager : MonoBehaviour
{
    private readonly List<Card> _playerHands = new();
    private IReadOnlyList<Card> _readOnlyHands;
    private CardFactory _factory;
    private Transform _handRoot;
    private readonly Dictionary<Card, (Button button, UnityAction click, Image image, bool raycast)> _inputs = new();
    private Action<Card> _cardClicked;

    // 로컬 행동이 입력을 받는 동안에만 손패 인스턴스의 클릭을 연결한다.
    public event Action<Card> CardClicked
    {
        add
        {
            _cardClicked += value;
            foreach (var card in _playerHands)
                BindClick(card);
        }
        remove
        {
            _cardClicked -= value;
            if (_cardClicked == null)
                foreach (var card in _playerHands)
                    UnbindClick(card);
        }
    }

    private void BindClick(Card card)
    {
        if (_cardClicked == null || card == null || _inputs.ContainsKey(card) ||
            !card.TryGetComponent<Image>(out var image))
            return;

        if (!card.TryGetComponent<Button>(out var button))
        {
            button = card.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
        }

        UnityAction click = () => _cardClicked?.Invoke(card);
        _inputs.Add(card, (button, click, image, image.raycastTarget));
        image.raycastTarget = true;
        button.onClick.AddListener(click);
    }

    private void UnbindClick(Card card)
    {
        if (!_inputs.Remove(card, out var input))
            return;
        if (input.button != null)
            input.button.onClick.RemoveListener(input.click);
        if (input.image != null)
            input.image.raycastTarget = input.raycast;
    }

    public bool IsInitialized => _factory != null && _handRoot != null;
    public IReadOnlyList<Card> PlayerHands => _readOnlyHands ??= _playerHands.AsReadOnly();

    public void Initialize(CardFactory factory, Transform handRoot)
    {
        if (factory == null)
            throw new ArgumentNullException(nameof(factory));
        if (handRoot == null)
            throw new ArgumentNullException(nameof(handRoot));

        // Unity 참조가 파괴된 뒤에도 기존 손패를 다른 생성 환경에 재연결하지 않는다.
        if (_factory is not null)
            throw new InvalidOperationException("이미 초기화된 손패입니다.");

        _factory = factory;
        _handRoot = handRoot;
    }

    public Card AddCard(CardType type, uint id)
    {
        if (!IsInitialized)
            throw new InvalidOperationException("카드 생성에 필요한 CardFactory와 손패 부모를 확인하세요.");
        if (TryGetCard(id, out _))
            throw new InvalidOperationException($"이미 손패에 등록된 카드 인스턴스 ID입니다. ({id})");

        Card card = _factory.CreateCard(type, id, _handRoot);
        _playerHands.Add(card);
        TrackCard(card);
        return card;
    }

    private void TrackCard(Card card)
    {
        // 부모 등 외부 오브젝트가 먼저 파괴되어도 기존 읽기 전용 목록에 잘못된 참조를 남기지 않는다.
        card.destroyCancellationToken.Register(() =>
        {
            UnbindClick(card);
            _playerHands.Remove(card);
        });
        BindClick(card);
    }

    internal bool ApplySnapshot(IReadOnlyList<(uint CardInstanceId, CardId CardId)> snapshot,
        out IReadOnlyList<Card> created)
    {
        created = Array.Empty<Card>();
        if (!IsInitialized)
            throw new InvalidOperationException("손패가 초기화되지 않았습니다.");

        var ids = new HashSet<uint>();
        var cards = new Card[snapshot.Count];
        var types = new CardType[snapshot.Count];
        bool changed = _playerHands.Count != snapshot.Count;
        for (int i = 0; i < snapshot.Count; i++)
        {
            var (id, cardId) = snapshot[i];
            if (!ids.Add(id))
                throw new InvalidOperationException($"손패 인스턴스 ID가 중복되었습니다. ({id})");
            types[i] = CardIdMapping.ToCardType(cardId)
                ?? throw new InvalidOperationException($"지원하지 않는 카드 ID입니다. ({(short)cardId})");
            if (TryGetCard(id, out var card) && card.CardType != types[i])
                throw new InvalidOperationException($"기존 카드의 종류가 변경되었습니다. ({id})");
            cards[i] = card;
            changed |= card == null || i >= _playerHands.Count || _playerHands[i] != card;
        }
        if (!changed) return false;

        // 생성 중에는 새 카드를 비활성 부모에 둔다. 모두 생성된 뒤에만 기존 손패를 변경한다.
        GameObject staging = null;
        var added = new List<Card>();
        try
        {
            for (int i = 0; i < cards.Length; i++)
            {
                if (cards[i] != null) continue;
                if (staging == null)
                {
                    staging = new GameObject("Hand snapshot", typeof(RectTransform));
                    staging.SetActive(false);
                }
                var card = _factory.CreateCard(types[i], snapshot[i].CardInstanceId, staging.transform);
                cards[i] = card;
                added.Add(card);
            }

            var removed = new List<Card>();
            foreach (var card in _playerHands)
                if (card != null && !ids.Contains(card.CardInstanceId)) removed.Add(card);
            _playerHands.Clear();
            _playerHands.AddRange(cards);

            foreach (var card in removed) ReleaseCard(card);
            foreach (var card in added)
            {
                card.transform.SetParent(_handRoot, false);
                TrackCard(card);
            }
            created = added;
            return true;
        }
        finally
        {
            if (staging != null) DestroyObject(staging);
        }
    }

    internal void ReleaseSceneBinding()
    {
        ClearHand();
        _factory = null;
        _handRoot = null;
    }

    public bool TryGetCard(uint id, out Card card)
    {
        foreach (Card current in _playerHands)
        {
            if (current != null && current.CardInstanceId == id)
            {
                card = current;
                return true;
            }
        }

        card = null;
        return false;
    }

    public bool RemoveCard(uint id)
    {
        if (!TryGetCard(id, out Card card))
            return false;

        _playerHands.Remove(card);
        ReleaseCard(card);
        return true;
    }

    public void ClearHand()
    {
        while (_playerHands.Count > 0)
        {
            int last = _playerHands.Count - 1;
            Card card = _playerHands[last];
            _playerHands.RemoveAt(last);
            ReleaseCard(card);
        }
    }

    private void ReleaseCard(Card card)
    {
        UnbindClick(card);
        if (card == null)
            return;

        card.CancelSelection();
        GameObject instance = card.gameObject;
        instance.SetActive(false);
        // 씬이 내려가거나 부모가 꺼지는 중에는 떼어낼 수 없다. 이때는 부모와 함께 정리된다.
        Transform parent = instance.transform.parent;
        if (parent != null && parent.gameObject.activeInHierarchy && parent.gameObject.scene.isLoaded)
            instance.transform.SetParent(null, false);
        DestroyObject(instance);
    }

    private static void DestroyObject(GameObject instance)
    {
        if (Application.isPlaying)
            Destroy(instance);
        else
            DestroyImmediate(instance);
    }

    private void OnDestroy() => ClearHand();
}
