using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>플레이어 선택부터 카드 선택 종료까지 같은 입력 점유와 취소 버튼을 유지합니다.</summary>
[DisallowMultipleComponent]
public sealed class LootSelectionUI : MonoBehaviour
{
    [SerializeField] private CanvasGroup _panel;
    [SerializeField] private PlayerSelector _players;
    [SerializeField] private TargetCardSelector _cards;
    [SerializeField] private Text _step;
    [SerializeField] private Text _title;
    [SerializeField] private Button _cancelButton;
    [SerializeField] private Graphic _border;
    [SerializeField] private Color _edgeColor = new(0.64f, 0.3f, 1f, 0.85f);
    [SerializeField, Min(0)] private float _fadeIn = 0.15f;
    [SerializeField, Min(0.1f)] private float _pulsePeriod = 1.8f;

    private readonly PlayerSelectionInput _input = new();
    private Coroutine _animation;
    private GameObject _panelObject;
    private SelectionButtonList _activeSelector;

    private bool IsReady => _input.IsAvailable && _panel != null && _panel.isActiveAndEnabled &&
        _panel.blocksRaycasts && _border != null && _border.isActiveAndEnabled &&
        _step != null && _step.isActiveAndEnabled && _title != null && _title.isActiveAndEnabled &&
        _players != null && _players.enabled && _cards != null && _cards.enabled &&
        (ReferenceEquals(_activeSelector, null) || _activeSelector.isActiveAndEnabled);

    private void Awake()
    {
        if (_panel != null && _panel.transform != transform && _panel.transform.IsChildOf(transform))
        {
            _panelObject = _panel.gameObject;
            ResetPanel();
        }
    }

    internal PlayerSelector ShowPlayers(LootCard owner)
    {
        if (!isActiveAndEnabled || _panel == null || _panel.transform == transform ||
            !_panel.transform.IsChildOf(transform) || !InPanel(_players) || !InPanel(_cards) ||
            !InPanel(_cancelButton) || !InPanel(_step) || !InPanel(_title) || !InPanel(_border) ||
            _players.transform.IsChildOf(_cards.transform) || _cards.transform.IsChildOf(_players.transform))
            throw new InvalidOperationException("약탈 UI의 패널, 두 선택기, 안내 문구, 테두리와 취소 버튼을 확인하세요.");

        _input.Acquire(owner, this, _cancelButton);
        _panelObject = _panel.gameObject;
        _panel.alpha = 0f;
        _panel.interactable = true;
        _panel.blocksRaycasts = true;
        _panelObject.SetActive(true);
        SetStage(_players, "약탈   1 / 2", "플레이어를 선택하세요");
        _animation = StartCoroutine(ShowAndPulse());
        return _players;
    }

    internal void ShowLoading() => SetStage(null, "약탈", "선택 가능한 카드를 확인 중입니다");

    internal TargetCardSelector ShowCards()
    {
        SetStage(_cards, "약탈   2 / 2", "카드 한 장을 선택하세요");
        return _cards;
    }

    private bool InPanel(Component component) => component != null &&
        component.transform != _panel.transform && component.transform.IsChildOf(_panel.transform);

    private void SetStage(SelectionButtonList selector, string step, string title)
    {
        if (_players == null || _cards == null || _step == null || _title == null)
            throw new OperationCanceledException();

        _activeSelector = selector;
        _players.gameObject.SetActive(selector == _players);
        _cards.gameObject.SetActive(selector == _cards);
        _step.text = step;
        _title.text = title;
        if (!IsReady)
            throw new InvalidOperationException("약탈 선택 UI의 비활성 컴포넌트를 확인하세요.");
    }

    private IEnumerator ShowAndPulse()
    {
        float elapsed = 0f;
        while (IsReady)
        {
            _panel.alpha = _fadeIn <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, elapsed / _fadeIn);
            Color tint = _edgeColor;
            tint.a *= 0.75f + 0.25f * Mathf.Cos(2f * Mathf.PI * elapsed / Mathf.Max(0.1f, _pulsePeriod));
            _border.color = tint;
            yield return null;
            elapsed += Time.unscaledDeltaTime;
        }

        _input.Cancel();
    }

    internal void Hide(LootCard owner)
    {
        if (_input.Release(owner))
            ResetPanel();
    }

    private void ResetPanel()
    {
        if (_animation != null)
            StopCoroutine(_animation);
        _animation = null;
        _activeSelector = null;
        if (_border != null)
            _border.color = Color.clear;
        if (_panel != null && _panel.gameObject == _panelObject)
        {
            _panel.alpha = 0f;
            _panel.interactable = false;
            _panel.blocksRaycasts = false;
        }
        if (_panelObject != null)
        {
            _panelObject.SetActive(false);
            if (_players != null && _players.transform.IsChildOf(_panelObject.transform))
                _players.gameObject.SetActive(false);
            if (_cards != null && _cards.transform.IsChildOf(_panelObject.transform))
                _cards.gameObject.SetActive(false);
        }
        if (_step != null)
            _step.text = string.Empty;
        if (_title != null)
            _title.text = string.Empty;
    }

    private void OnDisable()
    {
        _input.CancelAndRelease();
        ResetPanel();
    }
}
