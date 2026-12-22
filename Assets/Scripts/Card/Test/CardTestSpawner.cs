using System;
using UnityEngine;

/// <summary>지정한 순서대로 카드를 한 번 생성하는 독립 실행용 테스트입니다.</summary>
public sealed class CardTestSpawner : MonoBehaviour
{
    [SerializeField] private CardFactory _factory;
    [SerializeField] private Transform _parent;
    [SerializeField] private uint _firstInstanceId = 1;
    [SerializeField] private CardType[] _cardTypes =
    {
        CardType.Attack, CardType.Heal, CardType.Defense,
        CardType.Loot, CardType.Supply, CardType.Attack
    };

    private void Start()
    {
        if (_factory == null || _parent == null)
        {
            Debug.LogError("테스트용 CardFactory와 부모 Transform을 연결해주세요.", this);
            return;
        }

        if (_cardTypes.Length > 0 && (uint)(_cardTypes.Length - 1) > uint.MaxValue - _firstInstanceId)
        {
            Debug.LogError("테스트 카드 ID가 uint 범위를 초과합니다.", this);
            return;
        }

        for (int i = 0; i < _cardTypes.Length; i++)
        {
            try
            {
                Card card = _factory.CreateCard(_cardTypes[i], _firstInstanceId + (uint)i, _parent);
                Debug.Log($"테스트 카드 생성: {card.CardType} (ID {card.CardInstanceId})", card);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
        }
    }
}
