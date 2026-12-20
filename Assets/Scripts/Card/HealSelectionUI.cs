using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>회복 대상 패널과 녹색 테두리 연출을 제어합니다. 루트는 항상 활성 상태로 둡니다.</summary>
[DisallowMultipleComponent]
public sealed class HealSelectionUI : MonoBehaviour
{
    [SerializeField] private CanvasGroup _panel;
    [SerializeField] private PlayerSelector _selector;
    [SerializeField] private Button _cancelButton;
    [SerializeField] private Graphic _border;
    [SerializeField] private Color _edgeColor = new(0.08f, 0.85f, 0.43f, 0.85f);
    [SerializeField] private Color _pulseColor = new(0.36f, 1f, 0.76f, 0.55f);
    [SerializeField, Min(0)] private float _fadeIn = 0.18f;
    [SerializeField, Min(0)] private float _fadeOut = 0.12f;
    [SerializeField, Min(0.1f)] private float _pulsePeriod = 2f;

    private readonly PlayerSelectionInput _input = new();
    private Coroutine _animation;
    private GameObject _panelObject;

    private bool IsReady => _input.IsAvailable && _panel != null && _panel.isActiveAndEnabled &&
        _selector != null && _selector.isActiveAndEnabled && _border != null && _border.isActiveAndEnabled;

    private void Awake() => ResetPanel();

    internal PlayerSelector Show(HealCard owner)
    {
        if (!isActiveAndEnabled || _panel == null || _selector == null || _cancelButton == null ||
            _border == null || _panel.transform == transform || !_panel.transform.IsChildOf(transform) ||
            !_selector.transform.IsChildOf(_panel.transform) || !_cancelButton.transform.IsChildOf(_panel.transform) ||
            !_border.transform.IsChildOf(_panel.transform))
            throw new InvalidOperationException("회복 선택 UI의 패널, 선택기, 취소 버튼과 테두리를 확인하세요.");

        _input.Acquire(owner, this, _cancelButton);
        StopAnimation();
        _panelObject = _panel.gameObject;
        _panel.alpha = 0f;
        _panel.interactable = true;
        _panel.blocksRaycasts = true;
        _panelObject.SetActive(true);
        if (!IsReady)
            throw new InvalidOperationException("회복 선택 UI의 비활성 컴포넌트를 확인하세요.");

        _animation = StartCoroutine(ShowAndPulse());
        return _selector;
    }

    internal void Hide(HealCard owner)
    {
        if (!_input.Release(owner))
            return;

        StopAnimation();
        if (_panel == null || !_panel.isActiveAndEnabled || _panel.alpha <= 0f || _fadeOut <= 0f)
        {
            ResetPanel();
            return;
        }

        _panel.interactable = false;
        _panel.blocksRaycasts = false;
        _animation = StartCoroutine(FadeOut());
    }

    private IEnumerator ShowAndPulse()
    {
        float elapsed = 0f;
        while (IsReady)
        {
            _panel.alpha = _fadeIn <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, elapsed / _fadeIn);
            float phase = 2f * Mathf.PI * elapsed / Mathf.Max(0.1f, _pulsePeriod);
            _border.color = Color.Lerp(_edgeColor, _pulseColor, 0.5f - 0.5f * Mathf.Cos(phase));
            yield return null;
            elapsed += Time.unscaledDeltaTime;
        }

        _input.Cancel();
    }

    private IEnumerator FadeOut()
    {
        float start = _panel.alpha;
        for (float elapsed = 0f; elapsed < _fadeOut && _panel != null; elapsed += Time.unscaledDeltaTime)
        {
            _panel.alpha = Mathf.SmoothStep(start, 0f, elapsed / _fadeOut);
            yield return null;
        }

        _animation = null;
        ResetPanel();
    }

    private void StopAnimation()
    {
        if (_animation != null)
            StopCoroutine(_animation);
        _animation = null;
    }

    private void ResetPanel()
    {
        if (_border != null)
            _border.color = Color.clear;
        if (_panel != null && _panel.transform != transform && _panel.transform.IsChildOf(transform))
        {
            _panel.alpha = 0f;
            _panel.interactable = false;
            _panel.blocksRaycasts = false;
            _panelObject = _panel.gameObject;
        }

        // CanvasGroup 컴포넌트만 제거된 경우에도 패널과 레이캐스트를 끕니다.
        if (_panelObject != null)
            _panelObject.SetActive(false);
    }

    private void OnDisable()
    {
        _input.CancelAndRelease();
        StopAnimation();
        ResetPanel();
    }
}
