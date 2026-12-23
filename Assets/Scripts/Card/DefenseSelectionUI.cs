using System;
using System.Collections;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

/// <summary>외부에서 아침 방어 응답을 요청한 동안에만 사용 여부를 묻습니다.</summary>
[DisallowMultipleComponent]
public sealed class DefenseSelectionUI : MonoBehaviour
{
    [SerializeField] private CanvasGroup _panel;
    [SerializeField] private Button _confirmButton;
    [SerializeField] private Button _cancelButton;
    [SerializeField] private Graphic _border;
    [SerializeField] private Color _edgeColor = new(0.2f, 0.55f, 1f, 0.85f);
    [SerializeField, Min(0)] private float _fadeIn = 0.12f;
    [SerializeField, Min(0.1f)] private float _pulsePeriod = 1.4f;

    private readonly PlayerSelectionInput _input = new();
    private TaskCompletionSource<bool> _pending;
    private GameObject _panelObject;
    private Coroutine _animation;

    private bool IsReady => _input.IsAvailable && _panel != null && _panel.isActiveAndEnabled &&
        _panel.blocksRaycasts && _confirmButton != null && _confirmButton.isActiveAndEnabled &&
        _confirmButton.IsInteractable() && _border != null && _border.isActiveAndEnabled;

    private void Awake()
    {
        if (_panel != null && _panel.transform != transform && _panel.transform.IsChildOf(transform))
        {
            _panelObject = _panel.gameObject;
            ResetPanel();
        }
    }

    internal async Task<bool> ShowAsync(DefenseCard owner, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!isActiveAndEnabled || _panel == null || _panel.transform == transform ||
            !_panel.transform.IsChildOf(transform) || _confirmButton == null || _cancelButton == null ||
            _confirmButton == _cancelButton || _border == null ||
            !_confirmButton.transform.IsChildOf(_panel.transform) ||
            !_cancelButton.transform.IsChildOf(_panel.transform) || !_border.transform.IsChildOf(_panel.transform))
            throw new InvalidOperationException("방어 선택 UI의 패널, 방어 버튼, 취소 버튼과 테두리를 확인하세요.");

        _input.Acquire(owner, this, _cancelButton, Decline);
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = pending;
        // 외부 취소 콜백은 Unity 오브젝트에 접근하지 않습니다.
        using var registration = cancellationToken.Register(() => pending.TrySetCanceled(cancellationToken));
        _panelObject = _panel.gameObject;
        _panel.alpha = 0f;
        _panel.interactable = true;
        _panel.blocksRaycasts = true;
        _panelObject.SetActive(true);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsReady)
            throw new InvalidOperationException("방어 선택 UI의 비활성 컴포넌트를 확인하세요.");

        _confirmButton.onClick.AddListener(Confirm);
        _animation = StartCoroutine(ShowAndPulse());
        bool confirmed = await pending.Task;
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsReady)
            throw new OperationCanceledException();
        return confirmed;
    }

    private void Confirm() => _pending?.TrySetResult(true);
    private void Decline() => _pending?.TrySetResult(false);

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

    internal void Hide(DefenseCard owner)
    {
        if (_input.Release(owner))
            ResetPanel();
    }

    private void ResetPanel()
    {
        if (_animation != null)
            StopCoroutine(_animation);
        _animation = null;
        if (_confirmButton != null)
            _confirmButton.onClick.RemoveListener(Confirm);
        _pending = null;
        if (_border != null)
            _border.color = Color.clear;
        if (_panel != null && _panel.gameObject == _panelObject)
        {
            _panel.interactable = false;
            _panel.blocksRaycasts = false;
            _panel.alpha = 0f;
        }
        if (_panelObject != null)
            _panelObject.SetActive(false);
    }

    private void OnDisable()
    {
        _input.CancelAndRelease();
        ResetPanel();
    }
}
