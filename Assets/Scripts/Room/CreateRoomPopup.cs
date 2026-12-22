using System;
using System.Linq;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    public sealed class CreateRoomPopup : RoomPopup
    {
        // 서버 Room.MinPlayers, Room.MaxPlayersLimit과 같은 값입니다.
        private const int MinPlayers = 6;
        private const int MaxPlayers = 12;

        [Serializable]
        private struct RolePreset
        {
            [Tooltip("이 인원 이상일 때 적용합니다.")] public int fromPlayers;
            public uint mafia;
            public uint police;
            public uint doctor;
        }

        [SerializeField] private TMP_InputField _roomName;
        [SerializeField] private TMP_InputField _password;
        [SerializeField] private TMP_Text _passwordLabel;
        [SerializeField] private Toggle _private;
        [SerializeField] private TMP_Text _privateLabel;
        [SerializeField] private TMP_Dropdown _playerCount;
        [SerializeField] private Button _createButton;

        [Tooltip("인원이 적은 순서로 둡니다.")]
        [SerializeField] private RolePreset[] _rolePresets =
        {
            new() { fromPlayers = 6, mafia = 1, police = 1, doctor = 1 },
            new() { fromPlayers = 9, mafia = 2, police = 1, doctor = 1 },
        };

        protected override void Awake()
        {
            base.Awake();
            _playerCount.ClearOptions();
            _playerCount.AddOptions(Enumerable.Range(MinPlayers, MaxPlayers - MinPlayers + 1)
                .Select(count => count.ToString()).ToList());
            _private.onValueChanged.AddListener(OnPrivateChanged);
            _createButton.onClick.AddListener(Create);
        }

        protected override void OnOpened()
        {
            _roomName.text = string.Empty;
            _private.isOn = false;
            OnPrivateChanged(false);
            _playerCount.value = 0;
            ShowInfo(string.Empty);
        }

        private void OnPrivateChanged(bool isPrivate)
        {
            _privateLabel.text = isPrivate ? "비공개" : "공개";
            _password.interactable = isPrivate;
            _passwordLabel.alpha = isPrivate ? 1f : 0.4f;
            if (!isPrivate) _password.text = string.Empty;
        }

        private async void Create()
        {
            string roomName = _roomName.text.Trim();
            if (roomName.Length == 0)
            {
                ShowError("방 이름을 입력해 주세요.");
                return;
            }
            if (_private.isOn && _password.text.Length == 0)
            {
                ShowError("비공개 방은 비밀번호가 필요합니다.");
                return;
            }

            int maxPlayers = MinPlayers + _playerCount.value;
            var request = new CreateRoomRequest
            {
                roomName = roomName,
                maxPlayers = (uint)maxPlayers,
                specialRole = GetRoles(maxPlayers),
                password = _private.isOn ? _password.text : null,
            };
            await Run(() => Send(request), lockClose: true);
        }

        private async Task Send(CreateRoomRequest request)
        {
            ShowInfo("방을 만드는 중입니다...");
            var result = await _client.CreateRoomAsync(request);
            if (result == Result.Ok) ShowInfo("방을 만들었습니다.");
            else ShowError(Describe(result));
        }

        private SpecialRole GetRoles(int maxPlayers)
        {
            var preset = Array.FindLast(_rolePresets, item => item.fromPlayers <= maxPlayers);
            return new SpecialRole
            {
                mafiaCount = preset.mafia,
                policeCount = preset.police,
                doctorCount = preset.doctor,
            };
        }
    }
}
