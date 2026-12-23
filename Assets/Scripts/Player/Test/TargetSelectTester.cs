using System.Collections.Generic;
using UnityEngine;

/// <summary>임시 플레이어를 등록해 손패 클릭과 대상 선택을 시험합니다.</summary>
public sealed class TargetSelectTester : MonoBehaviour
{
    [SerializeField] private PlayerRegistry _players;
    [SerializeField] private CardFactory _factory;
    [SerializeField] private PlayerHandView _handView;
    [Tooltip("자리 순서대로 1번부터 임시 ID를 받습니다.")]
    [SerializeField] private PlayerInfo[] _seats;
    [SerializeField] private PlayerInfo _localSeat;
    [Tooltip("기절 등으로 지목할 수 없는 상태를 시험할 자리")]
    [SerializeField] private PlayerInfo[] _untargetableSeats;
    [SerializeField] private CardType[] _cards = { CardType.Attack, CardType.Heal, CardType.Loot };

    private readonly List<uint> _cardIds = new();
    private PlayerCardAction _action;

    private void Start()
    {
        for (int i = 0; i < _seats.Length; i++)
        {
            _seats[i].Initialize((uint)i + 1);
            _players.TryRegister(_seats[i], _seats[i] == _localSeat);
        }
        foreach (var seat in _untargetableSeats)
            seat.SetTargetable(false);

        var hand = _localSeat.GetComponent<PlayerHandManager>();
        hand.Initialize(_factory, _handView.transform);
        for (int i = 0; i < _cards.Length; i++)
        {
            _cardIds.Add((uint)(1001 + i));
            hand.AddCard(_cards[i], _cardIds[i]);
        }
        _handView.PlayerHandInfoInput(new List<Card>(hand.PlayerHands));

        _action = _localSeat.gameObject.AddComponent<PlayerCardAction>();
        _action.Initialize(_players, hand);
        _action.OpenWindow(PlayerCardAction.SelectionMode.Morning, _cardIds, _ => _players.GetPlayerIds());
    }

    [ContextMenu("Clear Selected Cards")]
    public void ClearSelectedCards() => _action?.ClearSelections();
}
