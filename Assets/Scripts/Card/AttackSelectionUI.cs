using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Canvas에 한 번 배치합니다. 컨트롤러는 유지하고 하위 패널만 켜고 끕니다.</summary>
[DisallowMultipleComponent]
public sealed class AttackSelectionUI : MonoBehaviour
{
    [SerializeField] private CanvasGroup _panel;
    [SerializeField] private PlayerSelector _selector;
    [SerializeField] private Button _cancelButton;
    [SerializeField] private AttackSelectionBorder _border;
    [SerializeField] private Color _edgeColor = new(1f, 0.08f, 0.13f, 0.85f);
    [SerializeField, Min(0)] private float _fadeIn = 0.16f;
    [SerializeField, Min(0)] private float _fadeOut = 0.12f;
    [SerializeField, Min(0.1f)] private float _pulsePeriod = 1.6f;

    private readonly PlayerSelectionInput _input = new();
    private Coroutine _animation;

    private void Awake() => ResetPanel();

    internal PlayerSelector Show(AttackCard owner)
    {
        if (!isActiveAndEnabled || _panel == null || _selector == null || _cancelButton == null ||
            _border == null || _panel.transform == transform || !_panel.transform.IsChildOf(transform))
            throw new InvalidOperationException("공격 선택 UI의 패널, 선택기, 취소 버튼과 테두리를 확인하세요.");

        _input.Acquire(owner, this, _cancelButton);

        // 이전 선택의 퇴장 중에도 새 선택을 즉시 시작할 수 있습니다.
        StopAnimation();
        _panel.alpha = 0f;
        _panel.interactable = true;
        _panel.blocksRaycasts = true;
        _panel.gameObject.SetActive(true);
        if (!_panel.isActiveAndEnabled || !_input.IsAvailable || !_border.isActiveAndEnabled || !_selector.isActiveAndEnabled)
            throw new InvalidOperationException("공격 선택 UI의 비활성 컴포넌트를 확인하세요.");

        _animation = StartCoroutine(ShowAndPulse());
        return _selector;
    }

    internal void Hide(AttackCard owner)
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
        while (true)
        {
            if (!_input.IsAvailable || _panel == null || !_panel.isActiveAndEnabled ||
                _border == null || !_border.isActiveAndEnabled || _selector == null || !_selector.isActiveAndEnabled)
            {
                _input.Cancel();
                yield break;
            }

            _panel.alpha = _fadeIn <= 0f ? 1f : Mathf.Clamp01(elapsed / _fadeIn);
            Color tint = _edgeColor;
            tint.a *= 0.75f + 0.25f * Mathf.Cos(2f * Mathf.PI * elapsed / Mathf.Max(0.1f, _pulsePeriod));
            _border.color = tint;
            yield return null;
            elapsed += Time.unscaledDeltaTime;
        }
    }

    private IEnumerator FadeOut()
    {
        float start = _panel.alpha;
        for (float elapsed = 0f; elapsed < _fadeOut && _panel != null; elapsed += Time.unscaledDeltaTime)
        {
            _panel.alpha = start * (1f - elapsed / _fadeOut);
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
        if (_panel == null)
        {
            // 패널 오브젝트에서 CanvasGroup만 제거된 경우에도 입력을 가로막지 않습니다.
            if (_selector != null && _selector.transform != transform && _selector.transform.IsChildOf(transform))
                _selector.gameObject.SetActive(false);
            return;
        }
        if (_panel.transform == transform || !_panel.transform.IsChildOf(transform))
            return;

        _panel.alpha = 0f;
        _panel.interactable = false;
        _panel.blocksRaycasts = false;
        _panel.gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        _input.CancelAndRelease();
        StopAnimation();
        ResetPanel();
    }
}
