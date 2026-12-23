using TMPro;
using UnityEngine;

namespace Eden.Room
{
    public sealed class ChatMessageItem : MonoBehaviour
    {
        [SerializeField] private TMP_Text _name;
        [SerializeField] private TMP_Text _message;

        public void Show(string nickname, string message)
        {
            _name.text = nickname;
            _message.text = message;
        }
    }
}
