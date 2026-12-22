using System.Collections.Generic;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    public sealed class JoinRoomPopup : RoomPopup
    {
        [Header("방 목록")]
        [SerializeField] private ScrollRect _scroll;
        [SerializeField] private RoomListItem _itemTemplate;
        [SerializeField] private TMP_Text _emptyText;
        [SerializeField] private Button _refreshButton;

        [Header("선택한 방")]
        [SerializeField] private TMP_Text _roomName;
        [SerializeField] private TMP_Text _roomInfo;
        [SerializeField] private TMP_InputField _password;
        [SerializeField] private Button _joinButton;

        private readonly List<RoomListItem> _items = new();
        private RoomSummary _selected;

        protected override void Awake()
        {
            base.Awake();
            _itemTemplate.gameObject.SetActive(false);
            _refreshButton.onClick.AddListener(Refresh);
            _joinButton.onClick.AddListener(Join);
        }

        protected override void OnOpened() => Refresh();

        private async void Refresh() => await Run(LoadRooms, lockClose: false);

        private async void Join()
        {
            if (_selected == null) return;
            if (_selected.hasPassword && _password.text.Length == 0)
            {
                ShowError("비밀번호를 입력해 주세요.");
                return;
            }
            await Run(() => Send(_selected), lockClose: true);
        }

        private async Task LoadRooms()
        {
            SetRooms(new List<RoomSummary>());
            _emptyText.text = "불러오는 중...";
            ShowInfo(string.Empty);
            try
            {
                var rooms = await _client.GetRoomsAsync();
                if (this == null) return;
                _emptyText.text = "열린 방이 없습니다";
                SetRooms(rooms);
            }
            catch
            {
                if (this != null) _emptyText.text = "목록을 불러오지 못했습니다";
                throw;
            }
        }

        private async Task Send(RoomSummary room)
        {
            ShowInfo("참가하는 중입니다...");
            var result = await _client.JoinRoomAsync(room.roomId, room.hasPassword ? _password.text : null);
            if (result == Result.Ok) ShowInfo("방에 참가했습니다.");
            else ShowError(Describe(result));
        }

        private void SetRooms(List<RoomSummary> rooms)
        {
            for (int i = 0; i < rooms.Count; i++)
            {
                if (i == _items.Count) _items.Add(Instantiate(_itemTemplate, _itemTemplate.transform.parent));
                _items[i].Show(rooms[i], Select);
            }
            for (int i = rooms.Count; i < _items.Count; i++) _items[i].gameObject.SetActive(false);

            _emptyText.gameObject.SetActive(rooms.Count == 0);
            _scroll.verticalNormalizedPosition = 1f;
            Select(null);
        }

        private void Select(RoomSummary room)
        {
            _selected = room;
            foreach (var item in _items) item.SetSelected(room != null && item.Room == room);

            _password.text = string.Empty;
            _password.gameObject.SetActive(room?.hasPassword == true);
            _joinButton.interactable = room != null && !room.isPlaying && room.memberCount < room.maxPlayers;
            _roomName.text = room?.roomName ?? "방을 선택하세요";
            _roomInfo.text = room == null ? string.Empty
                : $"방장  {room.ownerNickname}\n인원  {room.memberCount}/{room.maxPlayers}\n상태  {GetState(room)}";
            ShowInfo(string.Empty);
        }

        private static string GetState(RoomSummary room) =>
            room.isPlaying ? "게임 중" : room.memberCount >= room.maxPlayers ? "가득 참" : "대기 중";
    }
}
