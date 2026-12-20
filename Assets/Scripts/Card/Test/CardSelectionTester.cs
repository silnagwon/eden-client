using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>게임의 행동 시스템 없이 다섯 종류의 카드 선택을 실행합니다.</summary>
public sealed class CardSelectionTester : MonoBehaviour
{
    [SerializeField] private AttackCard _card;
    [SerializeField] private CardFactory _factory;
    [SerializeField] private Transform _cardParent;
    [SerializeField] private uint _cardInstanceId = 1001;
    [SerializeField] private uint[] _playerIds = { 101, 202, 303 };
    [SerializeField] private Button _startButton;
    [SerializeField] private Text _status;

    [Header("회복 카드 테스트")]
    [SerializeField] private HealCard _healCard;
    [SerializeField] private Transform _healCardParent;
    [SerializeField] private uint _healCardInstanceId = 1002;
    [SerializeField] private uint _userPlayerId = 404;
    [SerializeField] private Button _healStartButton;

    [Header("보급 카드 테스트")]
    [SerializeField] private SupplyCard _supplyCard;
    [SerializeField] private Transform _supplyCardParent;
    [SerializeField] private uint _supplyCardInstanceId = 1003;
    [SerializeField] private Button _supplyStartButton;

    [Header("방어 카드 테스트")]
    [SerializeField] private DefenseCard _defenseCard;
    [SerializeField] private Transform _defenseCardParent;
    [SerializeField] private uint _defenseCardInstanceId = 1004;
    [SerializeField] private Button _defenseStartButton;
    [SerializeField] private Button _nightDefenseStartButton;

    [Serializable]
    private struct LootTestOptions
    {
        public uint PlayerId;
        public uint[] CardIds;
    }

    [Header("약탈 카드 테스트")]
    [SerializeField] private LootCard _lootCard;
    [SerializeField] private Transform _lootCardParent;
    [SerializeField] private uint _lootCardInstanceId = 1005;
    [SerializeField] private Button _lootStartButton;
    [SerializeField, Min(0)] private int _lookupDelayMs;
    [SerializeField] private LootTestOptions[] _lootOptions =
    {
        new() { PlayerId = 101, CardIds = new uint[] { 4107, 4133 } },
        new() { PlayerId = 202, CardIds = new uint[] { 8201, 8247, 8293 } },
        new() { PlayerId = 303, CardIds = new uint[] { 9311 } }
    };

    [Header("Mock 전송 테스트")]
    [SerializeField] private MockCardRequestSender.Mode _sendMode;

    public MockCardRequestSender MockSender { get; } = new();

    private CancellationTokenSource _optionsLifetime;
    private CancellationTokenSource _request;

    private void OnEnable()
    {
        if (_startButton != null)
            _startButton.onClick.AddListener(StartSelection);
        if (_healStartButton != null)
            _healStartButton.onClick.AddListener(StartHealSelection);
        if (_supplyStartButton != null)
            _supplyStartButton.onClick.AddListener(StartSupplySelection);
        if (_defenseStartButton != null)
            _defenseStartButton.onClick.AddListener(StartDefenseSelection);
        if (_nightDefenseStartButton != null)
            _nightDefenseStartButton.onClick.AddListener(StartNightDefenseSelection);
        if (_lootStartButton != null)
            _lootStartButton.onClick.AddListener(StartLootSelection);
    }

    private void Start()
    {
        if (_startButton != null)
            PrepareCard(CardType.Attack);
        if (_healStartButton != null)
            PrepareCard(CardType.Heal);
        if (_supplyStartButton != null)
            PrepareCard(CardType.Supply);
        if (_defenseStartButton != null || _nightDefenseStartButton != null)
            PrepareCard(CardType.Defense);
        if (_lootStartButton != null)
            PrepareCard(CardType.Loot);
    }

    private void PrepareCard(CardType type)
    {
        try
        {
            EnsureCard(type);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    private Card EnsureCard(CardType type)
    {
        switch (type)
        {
            case CardType.Attack:
                return GetOrCreate(ref _card, type, _cardInstanceId, _cardParent);
            case CardType.Heal:
                return GetOrCreate(ref _healCard, type, _healCardInstanceId, _healCardParent);
            case CardType.Supply:
                return GetOrCreate(ref _supplyCard, type, _supplyCardInstanceId, _supplyCardParent);
            case CardType.Defense:
                return GetOrCreate(ref _defenseCard, type, _defenseCardInstanceId, _defenseCardParent);
            case CardType.Loot:
                return GetOrCreate(ref _lootCard, type, _lootCardInstanceId, _lootCardParent);
            default:
                throw new ArgumentOutOfRangeException(nameof(type));
        }
    }

    private T GetOrCreate<T>(ref T card, CardType type, uint id, Transform parent) where T : Card
    {
        if (card != null)
            return card;
        if (_factory == null || parent == null)
            throw new InvalidOperationException($"초기화된 {type} 카드 또는 테스트 팩토리와 부모를 연결하세요.");

        card = (T)_factory.CreateCard(type, id, parent);
        return card;
    }

    [ContextMenu("Start Selection")]
    public void StartSelection() => StartSelectionAsync(CardType.Attack, "공격");

    [ContextMenu("Start Heal Selection")]
    public void StartHealSelection() => StartSelectionAsync(CardType.Heal, "회복");

    [ContextMenu("Start Supply Selection")]
    public void StartSupplySelection() => StartSelectionAsync(CardType.Supply, "보급");

    [ContextMenu("Start Morning Defense")]
    public void StartDefenseSelection() =>
        StartSelectionAsync(CardType.Defense, "아침 방어", DefenseCard.Timing.MorningReaction);

    [ContextMenu("Start Night Defense")]
    public void StartNightDefenseSelection() =>
        StartSelectionAsync(CardType.Defense, "밤 방어", DefenseCard.Timing.NightSubmission);

    [ContextMenu("Start Loot Selection")]
    public void StartLootSelection() => StartSelectionAsync(CardType.Loot, "약탈");

    [ContextMenu("Invalidate Loot Options")]
    public void InvalidateLootOptions() => _optionsLifetime?.Cancel();

    private async Task<LootCardOptions> GetLootOptionsAsync(uint playerId, CancellationToken token)
    {
        if (_lookupDelayMs > 0)
            await Task.Delay(_lookupDelayMs, token);
        token.ThrowIfCancellationRequested();

        foreach (var entry in _lootOptions)
        {
            if (entry.PlayerId != playerId)
                continue;

            _optionsLifetime = new CancellationTokenSource();
            return new LootCardOptions(playerId, entry.CardIds, _optionsLifetime.Token);
        }

        throw new InvalidOperationException("선택한 플레이어의 테스트 카드 목록이 없습니다.");
    }

    private async void StartSelectionAsync(CardType type, string label, DefenseCard.Timing? timing = null)
    {
        if (!Application.isPlaying || !isActiveAndEnabled || _request != null)
            return;

        using var request = new CancellationTokenSource();
        _request = request;
        try
        {
            Card card = EnsureCard(type);
            if (card is HealCard heal)
                heal.SetTargets(_playerIds, _userPlayerId);
            else if (card is AttackCard attack)
                attack.SetTargets(_playerIds);
            else if (card is DefenseCard defense)
                defense.SetTiming(timing.Value);
            else if (card is LootCard loot)
                loot.SetTargets(_playerIds, GetLootOptionsAsync);

            if (type == CardType.Attack || type == CardType.Heal || type == CardType.Loot)
                SetStatus($"{label} 대상을 선택하세요");
            else if (timing == DefenseCard.Timing.MorningReaction)
                SetStatus("방어 카드 사용 여부를 선택하세요");

            uint instanceId = card.CardInstanceId;
            CardSelectionResult result = await card.SelectAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            MockSender.SendMode = _sendMode;
            CardSendResult send = await MockSender.SendAsync(result, instanceId, timing, request.Token);
            string message = type == CardType.Supply || type == CardType.Defense
                ? $"CardType = {result.CardType}   /   CardInstanceId = {result.CardInstanceId}\n" +
                  $"TargetPlayerId = {result.TargetPlayerId?.ToString() ?? "null"}   /   " +
                  $"TargetCardInstanceId = {result.TargetCardInstanceId?.ToString() ?? "null"}"
                : $"CardInstanceId = {result.CardInstanceId}   /   TargetPlayerId = {result.TargetPlayerId}";
            if (type == CardType.Loot)
                message += "\n약탈 대상 카드 선택 완료";
            SetStatus(message);
            Debug.Log($"{label} 선택 완료  {message}\nMock 전송 결과 = {send.Status}   /   시도 횟수 = {MockSender.AttemptCount}", this);
            if (send.Error != null)
                Debug.LogException(send.Error, this);
        }
        catch (OperationCanceledException)
        {
            SetStatus("선택을 취소했습니다");
            Debug.Log($"{label} 선택 취소", this);
        }
        catch (Exception exception)
        {
            SetStatus("선택 실패   /   Console을 확인하세요");
            Debug.LogException(exception, this);
        }
        finally
        {
            _optionsLifetime?.Dispose();
            _optionsLifetime = null;
            _request = null;
        }
    }

    [ContextMenu("Cancel Selection")]
    public void CancelSelection() => _request?.Cancel();

    private void SetStatus(string message)
    {
        if (_status != null)
            _status.text = message;
    }

    private void OnDisable()
    {
        if (_startButton != null)
            _startButton.onClick.RemoveListener(StartSelection);
        if (_healStartButton != null)
            _healStartButton.onClick.RemoveListener(StartHealSelection);
        if (_supplyStartButton != null)
            _supplyStartButton.onClick.RemoveListener(StartSupplySelection);
        if (_defenseStartButton != null)
            _defenseStartButton.onClick.RemoveListener(StartDefenseSelection);
        if (_nightDefenseStartButton != null)
            _nightDefenseStartButton.onClick.RemoveListener(StartNightDefenseSelection);
        if (_lootStartButton != null)
            _lootStartButton.onClick.RemoveListener(StartLootSelection);
        CancelSelection();
    }
}
