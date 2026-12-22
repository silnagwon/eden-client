using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>로컬 플레이어의 카드 선택과 전송 한 건을 관리한다. 서버 승인 및 효과 처리는 포함하지 않는다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerCardAction : MonoBehaviour
{
    private PlayerRegistry _players;
    private PlayerInfo _owner;
    private PlayerHandManager _hand;
    private ICardRequestSender _sender;

    private HashSet<uint> _usableIds;
    private Func<CardType, IReadOnlyList<uint>> _targetsFor;
    private DefenseCard.Timing? _timing;
    private LootCard.OptionsProvider _lootProvider;
    private Func<bool> _isAllowed;
    private CancellationTokenSource _request;

    public bool IsBusy => _request != null;
    public bool IsSelecting => IsBusy && !IsSending;
    public bool IsSending { get; private set; }
    public bool IsWindowOpen => _usableIds != null;
    public bool IsReady => _sender != null && HasLocalHand();
    internal event Action Ready;

    public void Initialize(PlayerRegistry players, PlayerHandManager hand, ICardRequestSender sender)
    {
        if (_sender != null)
            throw new InvalidOperationException("이미 초기화된 카드 행동입니다.");
        if (sender == null)
            throw new ArgumentNullException(nameof(sender));
        if (players == null || !players.TryGetLocalPlayer(out var owner) || owner.gameObject != gameObject ||
            hand == null || hand.gameObject != gameObject || hand.PlayerHands != owner.PlayerHands || !hand.IsInitialized)
            throw new InvalidOperationException("등록된 로컬 플레이어와 초기화된 본인 손패가 필요합니다.");

        _players = players;
        _owner = owner;
        _hand = hand;
        _sender = sender;
        if (IsReady) Ready?.Invoke();
    }

    private void OnEnable()
    {
        if (IsReady) Ready?.Invoke();
    }

    // 한 번의 제출 기회를 외부에서 지정한다. 한 턴의 횟수나 방어 시점은 여기서 결정하지 않는다.
    public void OpenWindow(IReadOnlyList<uint> usableCardIds,
        Func<CardType, IReadOnlyList<uint>> targetsFor = null,
        DefenseCard.Timing? timing = null, LootCard.OptionsProvider lootProvider = null,
        Func<bool> isAllowed = null)
    {
        if (!HasLocalHand())
            throw new InvalidOperationException("활성 로컬 플레이어의 손패가 필요합니다.");
        if (usableCardIds == null)
            throw new ArgumentNullException(nameof(usableCardIds));

        var ids = new HashSet<uint>(usableCardIds);
        CloseWindow();
        _usableIds = ids;
        _targetsFor = targetsFor;
        _timing = timing;
        _lootProvider = lootProvider;
        _isAllowed = isAllowed;
        _players.PlayerChanged += OnPlayerChanged;
        _hand.CardClicked += OnCardClicked;
    }

    private async void OnCardClicked(Card card)
    {
        if (card == null || _hand == null || !_hand.TryGetCard(card.CardInstanceId, out var held) || held != card)
            return;
        try
        {
            var send = await TryUseCardAsync(card.CardInstanceId);
            if (send?.Error != null)
                Debug.LogException(send.Value.Error, this);
            else if (send.HasValue && send.Value.Status != CardSendStatus.Sent)
                Debug.Log($"카드 요청 결과 = {send.Value.Status}", this);
        }
        catch (OperationCanceledException) { }
        catch (PlayerTargetSelection.InvalidatedException exception)
        {
            Debug.Log(exception.Message, this);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private bool HasLocalHand() =>
        this != null && isActiveAndEnabled && _players != null && _players.TryGetLocalPlayer(out var current) &&
        current == _owner && current.isActiveAndEnabled && _hand != null && _hand.isActiveAndEnabled && _hand.IsInitialized;

    private void OnPlayerChanged(uint id)
    {
        if (!HasLocalHand())
            CloseWindow();
    }

    public void CancelSelection()
    {
        if (IsSelecting)
            _request.Cancel();
    }

    public void CloseWindow()
    {
        if (_players != null)
            _players.PlayerChanged -= OnPlayerChanged;
        ResetWindow();
        _request?.Cancel();
    }

    private void ResetWindow()
    {
        if (IsWindowOpen && _hand != null)
            _hand.CardClicked -= OnCardClicked;
        _usableIds = null;
        _targetsFor = null;
        _timing = null;
        _lootProvider = null;
        _isAllowed = null;
    }

    private void OnDisable() => CloseWindow();

    /// <summary>시작 거부 또는 전송 전 보유 상태 변경은 null, 선택 취소·실패는 예외로 전달한다.</summary>
    public async Task<CardSendResult?> TryUseCardAsync(uint id, CancellationToken token = default)
    {
        await Awaitable.MainThreadAsync();
        token.ThrowIfCancellationRequested();
        if (IsBusy || !HasLocalHand() || !IsWindowOpen || _isAllowed?.Invoke() == false || !_usableIds.Contains(id) ||
            !_hand.TryGetCard(id, out var card) || !card.isActiveAndEnabled || !card.IsInitialized)
            return null;

        foreach (Card held in _hand.PlayerHands)
            if (held != null && held.IsSelecting)
                return null;

        using var request = CancellationTokenSource.CreateLinkedTokenSource(token);
        _request = request;
        try
        {
            var type = card.CardType;
            var timing = card is DefenseCard ? _timing : null;
            CardSelectionResult selection;
            if (card is AttackCard || card is HealCard || card is LootCard)
            {
                var targetsFor = _targetsFor;
                var provider = _lootProvider;
                if (targetsFor == null || (card is LootCard && provider == null))
                    return null;

                selection = await PlayerTargetSelection.SelectAsync(card, _players, targetsFor(type),
                    request.Token, provider, target => targetsFor(type)?.Contains(target) == true);
            }
            else
            {
                if (card is DefenseCard defense)
                {
                    if (!timing.HasValue)
                        return null;
                    defense.SetTiming(timing.Value);
                }
                selection = await card.SelectAsync(request.Token);
            }

            request.Token.ThrowIfCancellationRequested();
            if (!HasLocalHand() || !IsWindowOpen || _isAllowed?.Invoke() == false || !_hand.TryGetCard(id, out var current) ||
                current != card || !current.isActiveAndEnabled || selection == null ||
                selection.CardInstanceId != id || selection.CardType != type)
                return null;

            // 전송을 시작하면 같은 기회를 다시 제출하지 않는다. Sent 이후에도 손패는 그대로 둔다.
            ResetWindow();
            IsSending = true;
            try
            {
                return await _sender.SendAsync(selection, id, timing, request.Token);
            }
            catch (OperationCanceledException)
            {
                return new CardSendResult(CardSendStatus.Canceled);
            }
            catch (Exception exception)
            {
                return new CardSendResult(CardSendStatus.Failed, exception);
            }
        }
        finally
        {
            if (!IsWindowOpen && _players != null)
                _players.PlayerChanged -= OnPlayerChanged;
            IsSending = false;
            _request = null;
        }
    }

}
