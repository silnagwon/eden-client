using System;
using System.Collections.Generic;
using Eden.Game;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Eden.Room
{
    /// <summary>대기실에서는 여닫고, 게임 중에는 현재 채널과 함께 항상 표시한다.</summary>
    public sealed class ChatPanel : MonoBehaviour
    {
        // 서버 Room.ChatMaxLength와 같은 값입니다.
        private const int MaxLength = 200;
        private const int MaxMessages = 100;

        [SerializeField] private GameObject _panel;
        [SerializeField] private Button _openButton;
        [SerializeField] private Button _closeButton;
        [SerializeField] private GameObject _unread;
        [SerializeField] private TMP_Text _unreadCount;
        [SerializeField] private ScrollRect _scroll;
        [SerializeField] private ChatMessageItem _messageTemplate;
        [SerializeField] private TMP_InputField _input;
        [SerializeField] private bool _openOnStart = true;
        [Header("인게임 전용")]
        [SerializeField] private bool _inGame;
        [SerializeField] private TMP_Text _channelLabel;
        [SerializeField] private TMP_Text _inputStateText;

        private readonly Queue<ChatMessageItem> _messages = new();
        private int _unreadMessages;
        private RoomClient _client;
        private GameFlowController _flow;
        private uint? _roomId;
        private int _clearVersion;

        private void Awake()
        {
            _messageTemplate.gameObject.SetActive(false);
            _input.characterLimit = MaxLength;
            _input.onSubmit.AddListener(Send);
            if (_inGame) return;
            _openButton.onClick.AddListener(() => SetOpen(true));
            _closeButton.onClick.AddListener(() => SetOpen(false));
            SetOpen(_openOnStart);
        }

        private void OnEnable() => Bind(RoomClient.Instance, _inGame ? GameFlowController.Instance : null);

        private void Update()
        {
            // GameScene을 먼저 연 경우에도 나중에 생성된 연결을 사용한다.
            if (_inGame && (!ReferenceEquals(_client, RoomClient.Instance) ||
                            !ReferenceEquals(_flow, GameFlowController.Instance)))
                Bind(RoomClient.Instance, GameFlowController.Instance);
        }

        private void Bind(RoomClient client, GameFlowController flow)
        {
            Unbind();
            _client = client;
            _flow = flow;
            if (_client != null) _client.ChatReceived += Add;
            if (!_inGame) return;
            if (_client != null)
            {
                _client.RoomChanged += OnRoomChanged;
                _client.RoomLeft += OnRoomLeft;
            }
            if (_flow != null) _flow.StateChanged += OnStateChanged;
            OnRoomChanged(_client != null ? _client.CurrentRoom : null);
        }

        private void OnDisable() => Unbind();

        private void Unbind()
        {
            if (_client != null)
            {
                _client.ChatReceived -= Add;
                _client.RoomChanged -= OnRoomChanged;
                _client.RoomLeft -= OnRoomLeft;
            }
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
            _client = null;
            _flow = null;
        }

        private void OnRoomLeft(string reason) => OnRoomChanged(null);

        private void OnRoomChanged(RoomStateNotification room)
        {
            if (_roomId != room?.roomId)
            {
                Clear();
                _roomId = room?.roomId;
            }
            RefreshInput();
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if ((changes & GameChange.Disconnected) != 0) OnRoomLeft(null);
            else if (changes != GameChange.Timer) RefreshInput();
        }

        // 서버가 발신 채널을 결정한다. 화면에서는 현재 상태로 예상한 채널만 안내한다.
        private ChatChannel? ExpectedChannel()
        {
            var state = _flow != null ? _flow.State : null;
            if (_client == null || !_roomId.HasValue || state == null || state.RoomId != _roomId ||
                !state.IsPlaying || !state.IsLocalParticipant) return null;
            if (state.IsFainted(state.LocalPlayerId.Value)) return ChatChannel.Fainted;
            if (state.Phase != GamePhase.Night || state.IsCurrentNightResolved) return ChatChannel.All;
            return state.Job == PlayerJob.MAFIA ? ChatChannel.Mafia : null;
        }

        private bool RequiresAction => _flow != null &&
            (_flow.State.GuardResponseDeadline.HasValue || _flow.State.DiscardRequired > 0);

        private void RefreshInput()
        {
            var channel = ExpectedChannel();
            bool canSend = channel.HasValue && !RequiresAction;
            _channelLabel.text = channel.HasValue && channel != ChatChannel.All
                ? ChatMessageItem.ChannelName(channel.Value) + " 채팅"
                : string.Empty;
            if (!canSend)
            {
                if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == _input.gameObject)
                    EventSystem.current.SetSelectedGameObject(null);
                _input.DeactivateInputField();
                _inputStateText.text = RequiresAction ? "카드 선택 후 입력 가능" : "지금은 채팅할 수 없습니다";
            }
            _input.interactable = canSend;
            _input.gameObject.SetActive(canSend);
            _inputStateText.gameObject.SetActive(!canSend);
        }

        public void Clear()
        {
            _clearVersion++;
            while (_messages.Count > 0)
            {
                var row = _messages.Dequeue().gameObject;
                row.SetActive(false);
                Destroy(row);
            }
            _input.text = string.Empty;
            if (!_inGame) SetUnread(0);
        }

        private void SetOpen(bool open)
        {
            _panel.SetActive(open);
            _openButton.gameObject.SetActive(!open);
            if (!open) return;
            SetUnread(0);
            ScrollToBottom();
        }

        private void Add(ChatNotification chat)
        {
            // 지난 메시지를 읽는 중이면 스크롤을 옮기지 않습니다.
            if (_inGame && !_roomId.HasValue) return;
            bool follow = (!_inGame && chat.playerId == _client.LocalPlayerId) || IsAtBottom();
            bool recycle = _messages.Count >= MaxMessages;
            var item = !recycle
                ? Instantiate(_messageTemplate, _scroll.content)
                : _messages.Dequeue();
            // 맨 위 항목을 재사용하면 제거된 높이만큼 스크롤 기준점도 옮긴다.
            if (_inGame && recycle && !follow)
            {
                var first = (RectTransform)item.transform;
                var next = (RectTransform)_messages.Peek().transform;
                var offset = _scroll.content.anchoredPosition;
                offset.y = Mathf.Max(0, offset.y - (first.anchoredPosition.y - next.anchoredPosition.y));
                _scroll.content.anchoredPosition = offset;
            }
            item.transform.SetAsLastSibling();
            item.gameObject.SetActive(true);
            item.Show(chat);
            _messages.Enqueue(item);

            if (!_inGame && !_panel.activeInHierarchy) SetUnread(_unreadMessages + 1);
            else if (follow) ScrollToBottom();
            else if (_inGame) LayoutRebuilder.ForceRebuildLayoutImmediate(_scroll.content);
        }

        private bool IsAtBottom() =>
            _scroll.content.rect.height <= _scroll.viewport.rect.height ||
            (_inGame ? _scroll.content.rect.height - _scroll.viewport.rect.height -
                       _scroll.content.anchoredPosition.y <= 1f : _scroll.verticalNormalizedPosition < 0.01f);

        private void ScrollToBottom()
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(_scroll.content);
            _scroll.verticalNormalizedPosition = 0f;
        }

        private void SetUnread(int count)
        {
            _unreadMessages = count;
            _unread.SetActive(count > 0);
            _unreadCount.text = count > 99 ? "99+" : count.ToString();
        }

        private async void Send(string text)
        {
            if (_inGame && (!_input.IsInteractable() || !ExpectedChannel().HasValue || RequiresAction)) return;
            if (_client == null) return;
            string message = text.Trim();
            if (message.Length > MaxLength) return;
            int version = _clearVersion;
            _input.text = string.Empty;
            _input.ActivateInputField();
            if (message.Length == 0) return;
            try
            {
                await _client.SendChatAsync(message);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"채팅 전송 실패: {error}");
                if (this != null && version == _clearVersion && _input.text.Length == 0) _input.text = message;
            }
        }
    }
}
