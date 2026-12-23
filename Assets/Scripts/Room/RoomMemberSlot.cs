using System;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    /// <summary>방 화면의 자리 하나입니다.</summary>
    public sealed class RoomMemberSlot : MonoBehaviour
    {
        [SerializeField] private Image _background;
        [SerializeField] private CharacterView _character;
        [SerializeField] private TMP_Text _name;
        [SerializeField] private GameObject _crown;
        [SerializeField] private GameObject _ready;
        [SerializeField] private Button _kickButton;
        [SerializeField] private Color _emptyColor = new(1f, 1f, 1f, 0.12f);
        [SerializeField] private Color _memberColor = new(0.8f, 0.78f, 0.7f);
        [SerializeField] private Color _localColor = new(1f, 0.98f, 0.88f);

        private Action _onKick;

        private void Awake() => _kickButton.onClick.AddListener(() => _onKick?.Invoke());

        /// <param name="onKick">강퇴할 수 없으면 null입니다.</param>
        public void Show(RoomMemberInfo member, bool isOwner, bool isLocal, Action onKick)
        {
            _background.color = isLocal ? _localColor : _memberColor;
            _character.gameObject.SetActive(true);
            _character.Show(new CharacterLook(member.hatId, member.faceId, member.colorId));
            _name.text = member.nickname;
            _crown.SetActive(isOwner);
            _ready.SetActive(!isOwner && member.isReady);
            _onKick = onKick;
            _kickButton.gameObject.SetActive(onKick != null);
        }

        public void ShowEmpty()
        {
            _background.color = _emptyColor;
            _character.gameObject.SetActive(false);
            _name.text = string.Empty;
            _crown.SetActive(false);
            _ready.SetActive(false);
            _onKick = null;
            _kickButton.gameObject.SetActive(false);
        }
    }
}
