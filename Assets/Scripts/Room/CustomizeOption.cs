using System;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    public sealed class CustomizeOption : MonoBehaviour
    {
        [SerializeField] private Button _button;
        [SerializeField] private Image _icon;
        [SerializeField] private GameObject _none;
        [SerializeField] private GameObject _selected;

        private Action<uint> _onClick;

        public uint Id { get; private set; }

        private void Awake() => _button.onClick.AddListener(() => _onClick?.Invoke(Id));

        /// <param name="icon">null이면 "없음"으로 표시합니다.</param>
        public void Show(uint id, Sprite icon, Color color, Action<uint> onClick)
        {
            Id = id;
            _onClick = onClick;
            _icon.sprite = icon;
            _icon.color = color;
            _icon.enabled = icon != null;
            _none.SetActive(icon == null);
        }

        public void SetSelected(bool selected) => _selected.SetActive(selected);
    }
}
