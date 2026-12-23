using System;
using System.Collections.Generic;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    /// <summary>방 채팅창입니다. 닫아 둔 동안 온 메시지는 열기 버튼에 개수로 표시합니다.</summary>
    public sealed class ChatPanel : MonoBehaviour
    {
        // 서버 Room.ChatMaxLength와 같은 값입니다.
        private const int MaxLength = 200;
        private const int MaxMessages = 100;

        private static RoomClient Client => RoomClient.Instance;

        [SerializeField] private GameObject _panel;
        [SerializeField] private Button _openButton;
        [SerializeField] private Button _closeButton;
        [SerializeField] private GameObject _unread;
        [SerializeField] private TMP_Text _unreadCount;
        [SerializeField] private ScrollRect _scroll;
        [SerializeField] private ChatMessageItem _messageTemplate;
        [SerializeField] private TMP_InputField _input;
        [SerializeField] private bool _openOnStart = true;

        private readonly Queue<ChatMessageItem> _messages = new();
        private int _unreadMessages;

        private void Awake()
        {
            _messageTemplate.gameObject.SetActive(false);
            _input.characterLimit = MaxLength;
            _input.onSubmit.AddListener(Send);
            _openButton.onClick.AddListener(() => SetOpen(true));
            _closeButton.onClick.AddListener(() => SetOpen(false));
            SetOpen(_openOnStart);
        }

        private void OnEnable()
        {
            if (Client != null) Client.ChatReceived += Add;
        }

        private void OnDisable()
        {
            if (Client != null) Client.ChatReceived -= Add;
        }

        public void Clear()
        {
            while (_messages.Count > 0) Destroy(_messages.Dequeue().gameObject);
            _input.text = string.Empty;
            SetUnread(0);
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
            bool follow = chat.playerId == Client.LocalPlayerId || IsAtBottom();
            var item = _messages.Count < MaxMessages
                ? Instantiate(_messageTemplate, _scroll.content)
                : _messages.Dequeue();
            item.transform.SetAsLastSibling();
            item.gameObject.SetActive(true);
            item.Show(chat.nickname, chat.message);
            _messages.Enqueue(item);

            if (!_panel.activeInHierarchy) SetUnread(_unreadMessages + 1);
            else if (follow) ScrollToBottom();
        }

        private bool IsAtBottom() =>
            _scroll.content.rect.height <= _scroll.viewport.rect.height || _scroll.verticalNormalizedPosition < 0.01f;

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
            string message = text.Trim();
            _input.text = string.Empty;
            _input.ActivateInputField();
            if (message.Length == 0) return;
            try
            {
                await Client.SendChatAsync(message);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"채팅 전송 실패: {error}");
                if (this != null && _input.text.Length == 0) _input.text = message;
            }
        }
    }
}
