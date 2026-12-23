using System;
using UnityEngine;
using UnityEngine.UI;

/// <summary>테스트용 참가자와 손패로 카드 선택을 확인합니다.</summary>
public sealed class CardSelectionTester : MonoBehaviour
{
    [SerializeField] private CardFactory _factory;
    [SerializeField] private Transform _cardParent;
    [SerializeField] private uint _cardInstanceId = 1001;
    [SerializeField] private PlayerInfo _playerPrefab;
    [Tooltip("테스트 참가자 생성과 대상 허용 목록에 사용할 임시 ID")]
    [SerializeField] private uint[] _playerIds = { 101, 202, 303 };
    [SerializeField] private Button _startButton;
    [SerializeField] private Text _status;

    [Header("회복 카드 테스트")]
    [SerializeField] private Transform _healCardParent;
    [SerializeField] private uint _healCardInstanceId = 1002;
    [SerializeField] private uint _userPlayerId = 404;
    [SerializeField] private Button _healStartButton;

    [Header("보급 카드 테스트")]
    [SerializeField] private Transform _supplyCardParent;
    [SerializeField] private uint _supplyCardInstanceId = 1003;
    [SerializeField] private Button _supplyStartButton;

    [Header("방어 카드 테스트")]
    [SerializeField] private Transform _defenseCardParent;
    [SerializeField] private uint _defenseCardInstanceId = 1004;
    [SerializeField] private Button _defenseStartButton;
    [SerializeField] private Button _nightDefenseStartButton;

    [Header("약탈 카드 테스트")]
    [SerializeField] private Transform _lootCardParent;
    [SerializeField] private uint _lootCardInstanceId = 1005;
    [SerializeField] private Button _lootStartButton;
    public PlayerRegistry TestPlayers { get; private set; }
    public PlayerCardAction TestAction { get; private set; }
    private PlayerCardAction.SelectionMode _mode;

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
        CreateTestPlayers();
        if (TestPlayers == null || !TestPlayers.TryGetLocalPlayer(out var local))
            return;

        var hand = local.GetComponent<PlayerHandManager>();
        hand.Initialize(_factory, transform);
        TestAction = local.TryGetComponent<PlayerCardAction>(out var action)
            ? action : local.gameObject.AddComponent<PlayerCardAction>();
        TestAction.Initialize(TestPlayers, hand);

        if (_startButton != null)
            PrepareCard(hand, CardType.Attack, _cardInstanceId, _cardParent);
        if (_healStartButton != null)
            PrepareCard(hand, CardType.Heal, _healCardInstanceId, _healCardParent);
        if (_supplyStartButton != null)
            PrepareCard(hand, CardType.Supply, _supplyCardInstanceId, _supplyCardParent);
        if (_defenseStartButton != null || _nightDefenseStartButton != null)
            PrepareCard(hand, CardType.Defense, _defenseCardInstanceId, _defenseCardParent);
        if (_lootStartButton != null)
            PrepareCard(hand, CardType.Loot, _lootCardInstanceId, _lootCardParent);
    }

    private void CreateTestPlayers()
    {
        if (_playerPrefab == null)
        {
            Debug.LogError("테스트용 PlayerInfo 프리팹을 연결하세요.", this);
            return;
        }

        var group = new GameObject("Test Players");
        group.transform.SetParent(transform, false);
        TestPlayers = group.AddComponent<PlayerRegistry>();
        AddTestPlayer(_userPlayerId, true);
        foreach (uint id in _playerIds)
        {
            if (!TestPlayers.TryGetPlayer(id, out _))
                AddTestPlayer(id, false);
        }
    }

    private void AddTestPlayer(uint id, bool isLocal)
    {
        var player = Instantiate(_playerPrefab, TestPlayers.transform, false);
        player.name = $"Test Player {id}";
        foreach (var sprite in player.GetComponentsInChildren<SpriteRenderer>(true))
            sprite.enabled = false;
        player.Initialize(id);
        if (!TestPlayers.TryRegister(player, isLocal))
        {
            Destroy(player.gameObject);
            throw new InvalidOperationException($"테스트 플레이어 {id} 등록에 실패했습니다.");
        }
    }

    private void PrepareCard(PlayerHandManager hand, CardType type, uint id, Transform slot)
    {
        try
        {
            if (slot == null)
                throw new InvalidOperationException($"{type} 테스트 슬롯이 없습니다.");
            hand.AddCard(type, id).transform.SetParent(slot, false);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
        }
    }

    [ContextMenu("Start Selection")]
    public void StartSelection() => StartSelectionAsync(_cardInstanceId, "공격");

    [ContextMenu("Start Heal Selection")]
    public void StartHealSelection() => StartSelectionAsync(_healCardInstanceId, "회복");

    [ContextMenu("Start Supply Selection")]
    public void StartSupplySelection() => StartSelectionAsync(_supplyCardInstanceId, "보급");

    [ContextMenu("Start Morning Defense")]
    public void StartDefenseSelection() =>
        StartSelectionAsync(_defenseCardInstanceId, "아침 방어", PlayerCardAction.SelectionMode.MorningReaction);

    [ContextMenu("Start Night Defense")]
    public void StartNightDefenseSelection() =>
        StartSelectionAsync(_defenseCardInstanceId, "밤 방어", PlayerCardAction.SelectionMode.Night);

    [ContextMenu("Start Loot Selection")]
    public void StartLootSelection() => StartSelectionAsync(_lootCardInstanceId, "약탈");

    private async void StartSelectionAsync(uint id, string label,
        PlayerCardAction.SelectionMode mode = PlayerCardAction.SelectionMode.Morning)
    {
        if (!Application.isPlaying || !isActiveAndEnabled || TestAction == null || TestAction.IsBusy)
            return;

        try
        {
            if (!TestAction.IsWindowOpen || _mode != mode)
            {
                _mode = mode;
                TestAction.OpenWindow(mode, new[] { _cardInstanceId, _healCardInstanceId, _supplyCardInstanceId,
                    _defenseCardInstanceId, _lootCardInstanceId }, _ => TestPlayers.GetPlayerIds());
            }
            if (mode == PlayerCardAction.SelectionMode.Morning && id != _supplyCardInstanceId)
                SetStatus($"{label} 대상을 선택하세요");
            else if (mode == PlayerCardAction.SelectionMode.MorningReaction)
                SetStatus("방어 카드 사용 여부를 선택하세요");

            var result = await TestAction.TrySelectCardAsync(id);
            if (result == null)
            {
                SetStatus("카드를 선택할 수 없습니다");
                return;
            }

            string message = $"{label} 카드 {result.CardInstanceId}, 대상 {result.TargetPlayerId?.ToString() ?? "없음"}\n" +
                $"선택한 카드 {TestAction.Selections.Count}장";
            SetStatus(message);
            Debug.Log(message, this);
        }
        catch (PlayerTargetSelection.InvalidatedException exception)
        {
            SetStatus(exception.Message);
            Debug.Log($"{label} 대상 무효화", this);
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
    }

    [ContextMenu("Cancel Selection")]
    public void CancelSelection()
    {
        if (TestAction != null)
            TestAction.CancelSelection();
    }

    [ContextMenu("Clear Selected Cards")]
    public void ClearSelectedCards() => TestAction?.ClearSelections();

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
        if (TestAction != null)
            TestAction.CloseWindow();
    }
}
