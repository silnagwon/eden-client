using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>같은 EventSystem의 카드 선택 화면 중 한 곳만 입력을 받습니다. 메인 스레드에서 사용합니다.</summary>
internal sealed class PlayerSelectionInput
{
    private static PlayerSelectionInput _current;

    private Card _owner;
    private Canvas _canvas;
    private GraphicRaycaster _raycaster;
    private BaseInputModule _module;
    private Button _cancelButton;
    private UnityAction _cancelClick;

    private bool HasInput => _canvas != null && _canvas.isActiveAndEnabled &&
        _raycaster != null && _raycaster.isActiveAndEnabled &&
        _module != null && _module.isActiveAndEnabled && EventSystem.current != null &&
        _module.gameObject == EventSystem.current.gameObject;

    public bool IsAvailable => HasInput && _cancelButton != null &&
        _cancelButton.isActiveAndEnabled && _cancelButton.IsInteractable();

    public void Acquire(Card owner, Component view, Button cancelButton, UnityAction cancelClick = null)
    {
        // 패널을 켜기 전에 검사해야 거절된 요청이 기존 UI를 가리거나 입력을 가져가지 않습니다.
        if (_current != null)
            throw new InvalidOperationException("다른 카드가 이미 선택 입력을 사용하고 있습니다.");

        _canvas = view.GetComponentInParent<Canvas>();
        _raycaster = view.GetComponentInParent<GraphicRaycaster>();
        _module = EventSystem.current != null ? EventSystem.current.GetComponent<BaseInputModule>() : null;
        if (!HasInput)
            throw new InvalidOperationException("Canvas, GraphicRaycaster와 EventSystem이 필요합니다.");

        _current = this;
        _owner = owner;
        _cancelButton = cancelButton;
        _cancelClick = cancelClick ?? Cancel;
        _cancelButton.onClick.AddListener(_cancelClick);
    }

    public void Cancel()
    {
        if (_owner != null)
            _owner.CancelSelection();
    }

    public bool Release(Card owner)
    {
        if (_current != this || !ReferenceEquals(_owner, owner))
            return false;

        _current = null;
        _owner = null;
        if (_cancelButton != null)
            _cancelButton.onClick.RemoveListener(_cancelClick);
        _cancelButton = null;
        _cancelClick = null;
        _canvas = null;
        _raycaster = null;
        _module = null;
        return true;
    }

    public void CancelAndRelease()
    {
        Cancel();
        Release(_owner);
    }
}
