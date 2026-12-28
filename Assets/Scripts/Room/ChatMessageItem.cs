using Eden.Network.Protocol;
using TMPro;
using UnityEngine;

namespace Eden.Room
{
    public sealed class ChatMessageItem : MonoBehaviour
    {
        [SerializeField] private TMP_Text _name;
        [SerializeField] private TMP_Text _message;

        private int _prefixLength;
        private Color32 _prefixColor;

        private void Awake()
        {
            // 대기실은 이름과 본문을 따로 표시한다.
            if (_name == null) _message.OnPreRenderText += TintPrefix;
        }

        internal static string ChannelName(ChatChannel channel) => channel switch
        {
            ChatChannel.All => "전체",
            ChatChannel.Fainted => "기절자",
            ChatChannel.Mafia => "마피아",
            _ => "기타",
        };

        public void Show(ChatNotification chat) => Show(chat.nickname, chat.message, chat.channel);

        public void Show(string nickname, string message) => Show(nickname, message, ChatChannel.All);

        private void Show(string nickname, string message, ChatChannel channel)
        {
            if (_name != null)
            {
                _name.text = nickname;
                _message.text = message;
                return;
            }

            string prefix = channel == ChatChannel.All
                ? $"{nickname}:"
                : $"[{ChannelName(channel)}] {nickname}:";
            _prefixLength = prefix.Length;
            _prefixColor = channel switch
            {
                ChatChannel.Mafia => new Color32(255, 158, 139, 255),
                ChatChannel.Fainted => new Color32(207, 184, 255, 255),
                _ => new Color32(230, 213, 183, 255),
            };
            _message.text = $"{prefix} {message}";
        }

        // 사용자 입력은 리치 텍스트로 해석하지 않고 발신자 부분만 색칠한다.
        private void TintPrefix(TMP_TextInfo info)
        {
            for (int i = 0; i < info.characterCount; i++)
            {
                var c = info.characterInfo[i];
                if (c.index >= _prefixLength) break;
                if (!c.isVisible) continue;
                var colors = info.meshInfo[c.materialReferenceIndex].colors32;
                for (int j = 0; j < 4; j++) colors[c.vertexIndex + j] = _prefixColor;
            }
        }
    }
}
