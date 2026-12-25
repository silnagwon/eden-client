using Eden.Network.Protocol;
using TMPro;
using UnityEngine;

namespace Eden.Room
{
    public sealed class ChatMessageItem : MonoBehaviour
    {
        [SerializeField] private TMP_Text _name;
        [SerializeField] private TMP_Text _message;
        [SerializeField] private TMP_Text _channel;

        internal static string ChannelName(ChatChannel channel) => channel switch
        {
            ChatChannel.All => "전체",
            ChatChannel.Fainted => "기절자",
            ChatChannel.Mafia => "마피아",
            _ => "기타",
        };

        public void Show(ChatNotification chat)
        {
            Show(chat.nickname, chat.message);
            if (_channel == null) return;
            _channel.text = ChannelName(chat.channel);
            _channel.color = chat.channel switch
            {
                ChatChannel.Mafia => new Color32(155, 39, 26, 255),
                ChatChannel.Fainted => new Color32(85, 58, 132, 255),
                _ => new Color32(27, 85, 110, 255),
            };
        }

        public void Show(string nickname, string message)
        {
            _name.text = nickname;
            _message.text = message;
        }
    }
}
