using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>한 행동 기회에 사용할 본인 카드의 선택을 모읍니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerCardAction : MonoBehaviour
{
    public enum SelectionMode { Morning, Night, MorningReaction, Discard, Investigate }

    private PlayerRegistry _players;
    private PlayerInfo _owner;
    private PlayerHandManager _hand;
    private readonly List<CardSelectionResult> _selections = new();
    private IReadOnlyList<CardSelectionResult> _readOnlySelections;

    private HashSet<uint> _usableIds;
    private Func<CardType, IReadOnlyList<uint>> _targetsFor;
    private Func<bool> _isAllowed;
    private Card _selectingCard;
    private CancellationTokenSource _selection;
    private SelectionMode _mode;
    private uint _discardLimit;

    public bool IsBusy => IsSelecting;
    public bool IsSelecting => _selection != null;
    public bool IsWindowOpen => _usableIds != null;
    public bool IsReady => HasLocalHand();
    public IReadOnlyList<CardSelectionResult> Selections => _readOnlySelections ??= _selections.AsReadOnly();
    internal bool IsConfigured => _players != null;
    internal SelectionMode Mode => _mode;
    // 대상 없이 카드만 고르는 창에서는 다시 눌러 선택을 해제한다.
    private bool PicksCardOnly => _mode is SelectionMode.Discard or SelectionMode.Investigate;
    internal event Action Ready;
    internal event Action SelectionsChanged;
    internal event Action<bool, uint?> GuardDecided;

    public void Initialize(PlayerRegistry players, PlayerHandManager hand)
    {
        if (IsConfigured)
            throw new InvalidOperationException("이미 초기화된 카드 행동입니다.");
        if (players == null || !players.TryGetLocalPlayer(out var owner) || owner.gameObject != gameObject ||
            hand == null || hand.gameObject != gameObject || hand.PlayerHands != owner.PlayerHands)
            throw new InvalidOperationException("등록된 로컬 플레이어와 본인 손패가 필요합니다.");

        _players = players;
        _owner = owner;
        _hand = hand;
        if (IsReady) Ready?.Invoke();
    }

    private void OnEnable()
    {
        if (IsReady) Ready?.Invoke();
    }

    public void OpenWindow(SelectionMode mode, IReadOnlyList<uint> usableCardIds,
        Func<CardType, IReadOnlyList<uint>> targetsFor = null, Func<bool> isAllowed = null, uint discardLimit = 0)
    {
        if (!HasLocalHand())
            throw new InvalidOperationException("활성 로컬 플레이어의 손패가 필요합니다.");
        if (usableCardIds == null)
            throw new ArgumentNullException(nameof(usableCardIds));

        CloseWindow();
        _mode = mode;
        _discardLimit = discardLimit;
        _usableIds = new HashSet<uint>(usableCardIds);
        _targetsFor = targetsFor;
        _isAllowed = isAllowed;
        _players.PlayerChanged += OnPlayerChanged;
        _hand.CardClicked += OnCardClicked;
    }

    internal bool IsOpenFor(SelectionMode mode) => IsWindowOpen && _mode == mode;

    internal void UpdateUsableCards(IEnumerable<uint> ids, uint discardLimit)
    {
        _discardLimit = discardLimit;
        _usableIds.Clear();
        _usableIds.UnionWith(ids);
        PruneSelections();
        if (IsSelecting && (_selectingCard == null || !TryGetUsableCard(_selectingCard.CardInstanceId, out var held) ||
            held != _selectingCard))
            CancelSelection();
    }

    private async void OnCardClicked(Card card)
    {
        if (card == null || !_hand.TryGetCard(card.CardInstanceId, out var held) || held != card)
            return;
        if (PicksCardOnly)
        {
            ToggleDiscardSelection(card.CardInstanceId);
            return;
        }
        // 공용 카드 시험 씬에는 드롭 입력이 없다.
        if (card.TryGetComponent<HandCardClick>(out var input) && input.UsesDrops)
            return;
        if (card == _selectingCard)
        {
            CancelSelection();
            return;
        }
        if (RemoveSelection(card.CardInstanceId)) return;
        try
        {
            await SelectCardAsync(card.CardInstanceId, default, replaceNightSelection: true);
        }
        catch (OperationCanceledException) { }
        catch (PlayerTargetSelection.InvalidatedException exception) { Debug.Log(exception.Message, this); }
        catch (Exception exception) { Debug.LogException(exception, this); }
    }

    /// <summary>대상을 고르는 중이거나 이미 고른 카드입니다.</summary>
    internal bool IsChosen(Card card) => card != null && (card == _selectingCard ||
        _selections.Any(selection => selection.CardInstanceId == card.CardInstanceId));

    private bool HasLocalHand() =>
        this != null && isActiveAndEnabled && _players != null && _players.TryGetLocalPlayer(out var current) &&
        current == _owner && current.isActiveAndEnabled && _hand != null && _hand.isActiveAndEnabled && _hand.IsInitialized;

    private bool CanSelect => HasLocalHand() && IsWindowOpen && _isAllowed?.Invoke() != false;

    private bool TryGetUsableCard(uint id, out Card card)
    {
        card = null;
        if (!CanSelect || !_usableIds.Contains(id) || !_hand.TryGetCard(id, out card) ||
            !card.isActiveAndEnabled || !card.IsInitialized)
            return false;

        return _mode switch
        {
            SelectionMode.Morning => card is not DefenseCard,
            SelectionMode.Night or SelectionMode.Investigate => true,
            SelectionMode.MorningReaction => card is DefenseCard,
            SelectionMode.Discard => true,
            _ => false
        };
    }

    private bool IsAllowedTarget(CardType type, uint id) =>
        _targetsFor?.Invoke(type)?.Contains(id) == true &&
        PlayerTargetSelection.IsEligible(_players, _owner, type, id);

    // 손패와 행동 창을 조회만 한다. 대상 선택 UI는 열지 않는다.
    internal bool CanDrag(Card card)
    {
        if (card == null || _mode is not (SelectionMode.Morning or SelectionMode.Night) ||
            IsSelecting || !TryGetUsableCard(card.CardInstanceId, out var held) || held != card)
            return false;
        foreach (var current in _hand.PlayerHands)
            if (current != null && current.IsSelecting) return false;
        return true;
    }

    internal bool CanDropOn(CardType type, uint id) => PlayerTargetSelection.RequiresTarget(type)
        ? IsAllowedTarget(type, id)
        : id == _owner.PlayerId && type is CardType.Supply or CardType.Defense;

    internal bool TryCreateMorningUse(Card card, uint id, out CardSelectionResult use)
    {
        use = null;
        if (_mode != SelectionMode.Morning || !CanDrag(card) || !CanDropOn(card.CardType, id)) return false;
        use = new CardSelectionResult(card.CardType, card.CardInstanceId,
            PlayerTargetSelection.RequiresTarget(card.CardType) ? id : null);
        return true;
    }

    // 요청 예약으로 선택 창이 닫힌 뒤에도 실제 손패와 대상은 바뀔 수 있다.
    internal bool CanSendMorningUse(Card card, uint target) =>
        HasLocalHand() && card != null && card.isActiveAndEnabled && card.IsInitialized && !card.IsSelecting &&
        _hand.TryGetCard(card.CardInstanceId, out var held) && held == card && card is not DefenseCard &&
        (card.CardType == CardType.Supply ? target == _owner.PlayerId :
            PlayerTargetSelection.IsEligible(_players, _owner, card.CardType, target));

    internal bool TrySelectNightDrop(Card card, uint id)
    {
        if (_mode != SelectionMode.Night || !CanDrag(card) || !CanDropOn(card.CardType, id)) return false;
        uint? target = PlayerTargetSelection.RequiresTarget(card.CardType) ? id : null;
        _selections.Clear();
        _selections.Add(new CardSelectionResult(card.CardType, card.CardInstanceId, target));
        SelectionsChanged?.Invoke();
        return true;
    }

    private bool IsValidSelection(CardSelectionResult selection) =>
        TryGetUsableCard(selection.CardInstanceId, out var card) && card.CardType == selection.CardType &&
        (!PicksCardOnly && PlayerTargetSelection.RequiresTarget(selection.CardType)
            ? selection.TargetPlayerId is uint id && IsAllowedTarget(selection.CardType, id)
            : !selection.TargetPlayerId.HasValue);

    private int PruneSelections()
    {
        int removed = _selections.RemoveAll(selection => !IsValidSelection(selection));
        if (removed > 0) SelectionsChanged?.Invoke();
        return removed;
    }

    private void OnPlayerChanged(uint id)
    {
        if (!HasLocalHand())
            CloseWindow();
        else
            PruneSelections();
    }

    public bool RemoveSelection(uint id)
    {
        if (_selections.RemoveAll(selection => selection.CardInstanceId == id) == 0) return false;
        SelectionsChanged?.Invoke();
        return true;
    }

    /// <summary>서버가 요구한 초과 장수 안에서 버릴 카드를 선택하거나 선택을 해제합니다.</summary>
    public bool ToggleDiscardSelection(uint id)
    {
        if (!PicksCardOnly || !TryGetUsableCard(id, out var card)) return false;
        if (RemoveSelection(id)) return true;
        if (_mode == SelectionMode.Investigate) _selections.Clear();
        if (_selections.Count >= _discardLimit) return false;
        _selections.Add(new CardSelectionResult(card.CardType, id));
        SelectionsChanged?.Invoke();
        return true;
    }

    public void CancelSelection() => _selection?.Cancel();

    public void ClearSelections()
    {
        if (_selections.Count > 0)
        {
            _selections.Clear();
            SelectionsChanged?.Invoke();
        }
        CancelSelection();
    }

    public void CloseWindow()
    {
        if (IsWindowOpen)
        {
            if (_players != null) _players.PlayerChanged -= OnPlayerChanged;
            if (_hand != null) _hand.CardClicked -= OnCardClicked;
        }
        _usableIds = null;
        _targetsFor = null;
        _isAllowed = null;
        ClearSelections();
    }

    private void OnDisable() => CloseWindow();

    /// <summary>카드 선택만 끝냅니다. 요청을 보내거나 손패를 제거하지 않습니다.</summary>
    public Task<CardSelectionResult> TrySelectCardAsync(uint id, CancellationToken token = default) =>
        SelectCardAsync(id, token, replaceNightSelection: false);

    private async Task<CardSelectionResult> SelectCardAsync(uint id, CancellationToken token, bool replaceNightSelection)
    {
        await Awaitable.MainThreadAsync();
        token.ThrowIfCancellationRequested();
        if (PicksCardOnly || IsSelecting || _selections.Any(selection => selection.CardInstanceId == id) ||
            (_mode is SelectionMode.Morning or SelectionMode.MorningReaction && _selections.Count > 0) ||
            !TryGetUsableCard(id, out var card))
            return null;

        foreach (Card held in _hand.PlayerHands)
            if (held != null && held.IsSelecting)
                return null;

        using var selection = CancellationTokenSource.CreateLinkedTokenSource(token);
        _selection = selection;
        _selectingCard = card;
        CardSelectionResult completed;
        try
        {
            CardSelectionResult result;
            if (PlayerTargetSelection.RequiresTarget(card.CardType))
            {
                var targets = _targetsFor?.Invoke(card.CardType);
                if (targets == null) return null;
                result = await PlayerTargetSelection.SelectAsync(card, _players, targets, selection.Token,
                    target => IsAllowedTarget(card.CardType, target));
            }
            else
            {
                if (card is DefenseCard defense)
                    defense.SetTiming(_mode == SelectionMode.MorningReaction
                        ? DefenseCard.Timing.MorningReaction : DefenseCard.Timing.NightSubmission);
                result = await card.SelectAsync(selection.Token);
            }

            selection.Token.ThrowIfCancellationRequested();
            if (!IsValidSelection(result) || !_hand.TryGetCard(id, out var current) || current != card)
                return null;

            if (replaceNightSelection && _mode == SelectionMode.Night) _selections.Clear();
            _selections.Add(result);
            SelectionsChanged?.Invoke();
            completed = result;
        }
        finally
        {
            _selectingCard = null;
            _selection = null;
        }
        // 방어 요청 예약은 타깃 선택의 IsBusy가 해제된 뒤 시작한다.
        if (completed.UseDefense is bool defend)
            GuardDecided?.Invoke(defend, defend ? (uint?)completed.CardInstanceId : null);
        return completed;
    }

    internal bool TryGetSubmission(SelectionMode mode, out CardSelectionResult[] cards)
    {
        cards = null;
        if (mode != _mode || !CanSelect || IsSelecting || PruneSelections() > 0 || _selections.Count == 0)
            return false;

        bool validCount = mode switch
        {
            SelectionMode.Night or SelectionMode.MorningReaction or SelectionMode.Investigate => _selections.Count == 1,
            SelectionMode.Discard => _selections.Count <= _discardLimit,
            _ => false,
        };
        if (!validCount) return false;
        cards = _selections.ToArray();
        return true;
    }
}
