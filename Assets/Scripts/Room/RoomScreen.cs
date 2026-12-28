using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Eden.Exhibition;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    /// <summary>방에 들어가 있는 동안 보이는 대기 화면입니다.</summary>
    public sealed class RoomScreen : MonoBehaviour
    {
        private static RoomClient Client => RoomClient.Instance;

        [SerializeField] private GameObject _content;
        [SerializeField] private CanvasGroup _controls;
        [SerializeField] private CustomizePopup _customize;
        [SerializeField] private ChatPanel _chat;

        [Header("방 정보")]
        [SerializeField] private TMP_Text _roomName;
        [SerializeField] private TMP_Text _count;
        [SerializeField] private Image _lock;
        [SerializeField] private TMP_Text _status;

        [Header("자리")]
        [SerializeField] private RoomMemberSlot _slotTemplate;
        [SerializeField] private Transform _slotParent;

        [Header("버튼")]
        [SerializeField] private Button _exitButton;
        [SerializeField] private Button _customizeButton;
        [SerializeField] private Button _mainButton;
        [SerializeField] private TMP_Text _mainLabel;

        [Header("방에서 나온 이유")]
        [SerializeField] private GameObject _notice;
        [SerializeField] private TMP_Text _noticeText;
        [SerializeField] private Button _noticeButton;

        private readonly List<RoomMemberSlot> _slots = new();
        private RoomStateNotification _room;
        private bool _busy;
        private ExhibitionBotManager _bots;
        private ExhibitionLobby _lobby;
        private Button _retryBots;
        private double _errorUntil;

        private void Awake()
        {
            _exitButton.onClick.AddListener(() => Run(Client.ExitRoomAsync));
            _customizeButton.onClick.AddListener(_customize.Open);
            _mainButton.onClick.AddListener(OnMainButton);
            _noticeButton.onClick.AddListener(() => _notice.SetActive(false));
            _slotTemplate.gameObject.SetActive(false);
            _content.SetActive(false);
            _notice.SetActive(false);
        }

        private void OnEnable()
        {
            _bots = Client.GetComponent<ExhibitionBotManager>();
            Client.RoomChanged += Show;
            Client.RoomLeft += Hide;
            if (Client.CurrentRoom != null) Show(Client.CurrentRoom);
            else Hide(Client.PendingNotice);
        }

        private void LateUpdate()
        {
            if (_room == null || Client == null) return;
            _controls.interactable = !_busy && !Client.IsReconnecting;
            if (_bots != null && _bots.Manages(_room) && _content.activeInHierarchy)
            {
                _lobby ??= new ExhibitionLobby();
                bool error = Time.realtimeSinceStartupAsDouble < _errorUntil;
                bool start = _lobby.ShouldStart(_bots, _room, error || _busy || _customize.gameObject.activeInHierarchy);
                if (!error) _status.text = _lobby.Status;
                ShowRetry(_lobby.ShowRetry);
                if (start) OnMainButton();
            }
            else if (_lobby != null)
            {
                ClearExhibition();
                if (!_room.isPlaying) _status.text = string.Empty;
            }
            if (Client.IsReconnecting) _status.text = "서버에 다시 연결하는 중입니다.";
        }

        private void ShowRetry(bool visible)
        {
            if (visible && _retryBots == null)
            {
                // 대기실 하단의 꾸미기와 게임 시작 버튼 사이에 같은 모양의 버튼을 배치한다.
                _retryBots = Instantiate(_mainButton, _mainButton.transform.parent);
                _retryBots.name = "RetryBots";
                var rect = (RectTransform)_retryBots.transform;
                rect.anchoredPosition = (((RectTransform)_mainButton.transform).anchoredPosition +
                    ((RectTransform)_customizeButton.transform).anchoredPosition) / 2;
                _retryBots.GetComponentInChildren<TMP_Text>().text = "봇 재시도";
                _retryBots.onClick = new Button.ButtonClickedEvent();
                _retryBots.onClick.AddListener(() =>
                {
                    if (!_busy && _bots != null) _bots.Retry();
                    ShowRetry(false);
                });
            }
            if (_retryBots != null && _retryBots.gameObject.activeSelf != visible)
                _retryBots.gameObject.SetActive(visible);
        }

        private void ClearExhibition()
        {
            _lobby = null;
            _errorUntil = 0;
            ShowRetry(false);
        }

        private void OnDisable()
        {
            ClearExhibition();
            if (Client == null) return;
            Client.RoomChanged -= Show;
            Client.RoomLeft -= Hide;
        }

        private void Show(RoomStateNotification room)
        {
            _lobby?.OnRoomChanged(_room, room);
            _errorUntil = 0;
            bool entered = _room == null;
            _room = room;
            if (entered)
            {
                _content.SetActive(true);
                _notice.SetActive(false);
                _chat.Clear();
            }
            _status.text = room.isPlaying ? "게임이 진행 중입니다." : string.Empty;
            if (room.isPlaying) _customize.Close();

            _roomName.text = room.roomName;
            _count.text = $"{room.members.Length}/{room.maxPlayers}";
            _lock.enabled = room.hasPassword;
            ShowSlots(room);
            ShowButtons(room);
        }

        private void ShowSlots(RoomStateNotification room)
        {
            while (_slots.Count < room.maxPlayers) _slots.Add(Instantiate(_slotTemplate, _slotParent));
            for (int i = 0; i < _slots.Count; i++)
            {
                _slots[i].gameObject.SetActive(i < room.maxPlayers);
                if (i >= room.maxPlayers) continue;
                if (i >= room.members.Length)
                {
                    _slots[i].ShowEmpty();
                    continue;
                }

                var member = room.members[i];
                bool isLocal = member.playerId == Client.LocalPlayerId;
                bool canKick = Client.IsOwner && !isLocal && !room.isPlaying;
                _slots[i].Show(member, member.playerId == room.ownerId, isLocal,
                    canKick ? () => Run(() => Client.KickAsync(member.playerId)) : null);
            }
        }

        private void ShowButtons(RoomStateNotification room)
        {
            if (Client.IsOwner) _mainLabel.text = "게임 시작";
            else _mainLabel.text = IsReady(room) ? "준비 취소" : "준비";
            _mainButton.interactable = !room.isPlaying;
            _customizeButton.interactable = !room.isPlaying;
        }

        private bool IsReady(RoomStateNotification room) =>
            Array.Exists(room.members, member => member.playerId == Client.LocalPlayerId && member.isReady);

        private void Hide(string reason)
        {
            ClearExhibition();
            _room = null;
            _customize.Close();
            _content.SetActive(false);
            Client.PendingNotice = null;
            if (reason == null) return;
            _noticeText.text = reason;
            _notice.SetActive(true);
        }

        private void OnMainButton()
        {
            if (Client.IsOwner)
            {
                _lobby?.StartRequested();
                Run(Client.StartGameAsync);
            }
            else Run(() => Client.SetReadyAsync(!IsReady(_room)));
        }

        private async void Run(Func<Task<Result>> request)
        {
            if (_busy || Client.IsReconnecting) return;
            _busy = true;
            _controls.interactable = false;
            try
            {
                var result = await request();
                if (this != null && _room is { isPlaying: false })
                {
                    _status.text = result == Result.Ok ? string.Empty : RoomPopup.Describe(result);
                    if (result != Result.Ok) _errorUntil = Time.realtimeSinceStartupAsDouble + 3;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                Debug.LogWarning($"방 요청 실패: {error}");
                _errorUntil = Time.realtimeSinceStartupAsDouble + 3;
                if (this != null) _status.text = "서버에 연결할 수 없습니다. 잠시 후 다시 시도해 주세요.";
            }
            finally
            {
                _busy = false;
                if (this != null) _controls.interactable = true;
            }
        }
    }
}
