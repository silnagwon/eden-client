using System;
using UnityEngine;

/// <summary>지정한 순서대로 카드를 한 번 생성하는 독립 실행용 테스트입니다.</summary>
public sealed class CardTestSpawner : MonoBehaviour
{
    [SerializeField] private CardFactory _factory;
    [SerializeField] private Transform _parent;
    [SerializeField] private PlayerHandView _handView;
    [SerializeField] private uint _firstInstanceId = 1;
    [SerializeField] private CardType[] _cardTypes =
    {
        CardType.Attack, CardType.Heal, CardType.Defense,
        CardType.Loot, CardType.Supply, CardType.Attack
    };

    private void Start()
    {
        if (_parent == null)
        {
            Debug.LogError("테스트용 부모 Transform을 연결해주세요.", this);
            return;
        }

        if (_handView == null)
            _handView = _parent.GetComponent<PlayerHandView>();
        if (_handView == null)
            _handView = _parent.gameObject.AddComponent<PlayerHandView>();

        if (_factory == null && _handView.CardPrefab == null)
        {
            Debug.LogError("CardFactory 또는 PlayerHandView의 CardPrefab을 연결해주세요.", this);
            return;
        }

        // GridLayoutGroup이 카드 위치를 다시 덮어쓰지 않도록 테스트 컨테이너에서는 끕니다.
        var grid = _parent.GetComponent<UnityEngine.UI.GridLayoutGroup>();
        if (grid != null)
            grid.enabled = false;

        SpawnHand(3);
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Alpha1) || Input.GetKeyDown(KeyCode.Keypad1))
            SpawnHand(1);
        else if (Input.GetKeyDown(KeyCode.Alpha2) || Input.GetKeyDown(KeyCode.Keypad2))
            SpawnHand(2);
        else if (Input.GetKeyDown(KeyCode.Alpha3) || Input.GetKeyDown(KeyCode.Keypad3))
            SpawnHand(3);
    }

    private void SpawnHand(int count)
    {
        if (count > _cardTypes.Length)
        {
            Debug.LogError($"테스트용 카드 종류가 {count}개 필요하지만 {_cardTypes.Length}개만 설정되어 있습니다.", this);
            return;
        }

        if ((uint)(count - 1) > uint.MaxValue - _firstInstanceId)
        {
            Debug.LogError("테스트 카드 ID가 uint 범위를 초과합니다.", this);
            return;
        }

        foreach (Card oldCard in _handView.PlayerHand)
        {
            if (oldCard == null)
                continue;
            oldCard.gameObject.SetActive(false);
            if (Application.isPlaying)
                Destroy(oldCard.gameObject);
        }

        var cards = new System.Collections.Generic.List<Card>(count);
        for (int i = 0; i < count; i++)
        {
            try
            {
                Card card;
                if (_factory != null)
                {
                    card = _factory.CreateCard(_cardTypes[i], _firstInstanceId + (uint)i, _parent);
                }
                else
                {
                    GameObject instance = Instantiate(_handView.CardPrefab, _parent, false);
                    card = instance.GetComponent<Card>();
                    if (card == null)
                    {
                        Destroy(instance);
                        throw new InvalidOperationException("CardPrefab 루트에 Card 컴포넌트가 없습니다.");
                    }
                    card.Initialize(_firstInstanceId + (uint)i);
                }
                cards.Add(card);
                Debug.Log($"테스트 카드 생성: {card.CardType} (ID {card.CardInstanceId})", card);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
                foreach (Card card in cards)
                {
                    card.gameObject.SetActive(false);
                    Destroy(card.gameObject);
                }
                return;
            }
        }

        _handView.PlayerHandInfoInput(cards);
        Debug.Log($"손패 테스트: {count}장 (키보드 1, 2, 3으로 변경)", this);
    }
}
