using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

/// <summary>버튼 생성과 단일 입력 대기, 취소 및 리스너 정리를 공유합니다.</summary>
public abstract class SelectionButtonList : MonoBehaviour
{
    [SerializeField] private Button _buttonTemplate;

    private readonly List<(Button button, GameObject instance, UnityAction click)> _buttons = new();
    private TaskCompletionSource<uint> _pending;

    protected virtual void ConfigureButton(Button button, uint id) { }

    protected async Task<uint> SelectButtonAsync(IReadOnlyList<uint> ids, CancellationToken cancellationToken)
    {
        await Awaitable.MainThreadAsync();
        cancellationToken.ThrowIfCancellationRequested();
        if (_pending != null)
            throw new InvalidOperationException("이미 선택이 진행 중입니다.");
        if (ids == null || ids.Count == 0)
            throw new InvalidOperationException("선택 가능한 대상이 없습니다.");
        if (!isActiveAndEnabled || _buttonTemplate == null || _buttonTemplate.gameObject.activeSelf ||
            !_buttonTemplate.transform.IsChildOf(transform) || !_buttonTemplate.enabled ||
            !_buttonTemplate.interactable)
            throw new InvalidOperationException("선택기 아래에 비활성 버튼 원본을 연결하세요.");

        var pending = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending = pending;
        try
        {
            var scroll = _buttonTemplate.GetComponentInParent<ScrollRect>(true);
            if (scroll != null && scroll.content == _buttonTemplate.transform.parent)
            {
                scroll.StopMovement();
                scroll.verticalNormalizedPosition = 1f;
            }

            // 외부 토큰의 콜백에서는 Unity 오브젝트에 접근하지 않습니다.
            using var registration = cancellationToken.Register(() => pending.TrySetCanceled(cancellationToken));
            var seen = new HashSet<uint>();
            foreach (uint id in ids)
            {
                if (!seen.Add(id))
                    continue;

                var button = Instantiate(_buttonTemplate, _buttonTemplate.transform.parent, false);
                UnityAction click = () => pending.TrySetResult(id);
                _buttons.Add((button, button.gameObject, click));
                ConfigureButton(button, id);
                button.onClick.AddListener(click);
                button.gameObject.SetActive(true);
                if (!button.isActiveAndEnabled || !button.IsInteractable())
                    throw new InvalidOperationException("대상 버튼을 선택할 수 없습니다.");
            }

            uint selected = await pending.Task;
            cancellationToken.ThrowIfCancellationRequested();
            if (this == null || !isActiveAndEnabled)
                throw new OperationCanceledException();
            return selected;
        }
        finally
        {
            foreach (var (button, instance, click) in _buttons)
            {
                if (button != null)
                    button.onClick.RemoveListener(click);
                if (instance != null)
                {
                    instance.SetActive(false);
                    Destroy(instance);
                }
            }
            _buttons.Clear();
            _pending = null;
        }
    }

    protected void LateUpdate()
    {
        if (_pending == null || _pending.Task.IsCompleted)
            return;

        bool hasTarget = false;
        foreach (var (button, _, _) in _buttons)
        {
            if (button == null || !button.isActiveAndEnabled)
            {
                _pending.TrySetCanceled();
                return;
            }

            if (button.IsInteractable())
                hasTarget = true;
        }

        // 버튼이 활성 상태여도 모두 선택 불가능해지면 입력을 계속 기다리지 않습니다.
        if (!hasTarget)
            _pending.TrySetCanceled();
    }

    protected void OnDisable()
    {
        _pending?.TrySetCanceled();
    }
}
