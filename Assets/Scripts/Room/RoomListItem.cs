using System;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    public sealed class RoomListItem : MonoBehaviour
    {
        [SerializeField] private Button _button;
        [SerializeField] private Image _background;
        [SerializeField] private TMP_Text _name;
        [SerializeField] private TMP_Text _count;
        [SerializeField] private Image _lock;
        [SerializeField] private Color _normalColor = new(0.65f, 0.63f, 0.55f);
        [SerializeField] private Color _selectedColor = new(1f, 0.98f, 0.88f);

        private Action<RoomSummary> _onSelected;

        public RoomSummary Room { get; private set; }

        private void Awake() => _button.onClick.AddListener(() => _onSelected?.Invoke(Room));

        public void Show(RoomSummary room, Action<RoomSummary> onSelected)
        {
            Room = room;
            _onSelected = onSelected;
            _name.text = room.roomName;
            _count.text = $"{room.memberCount}/{room.maxPlayers}";
            _lock.enabled = room.hasPassword;
            gameObject.SetActive(true);
        }

        public void SetSelected(bool selected) => _background.color = selected ? _selectedColor : _normalColor;
    }
}
