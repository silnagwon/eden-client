using System.Collections.Generic;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    /// <summary>모자, 얼굴, 목도리 색을 고르고 저장합니다.</summary>
    public sealed class CustomizePopup : RoomPopup
    {
        private enum Tab { Hat, Face, Scarf }

        [SerializeField] private CharacterView _preview;
        [Tooltip("모자, 얼굴, 목도리 순서")]
        [SerializeField] private Button[] _tabs;
        [SerializeField] private CustomizeOption _optionTemplate;
        [SerializeField] private Transform _optionParent;
        [SerializeField] private Button _randomButton;
        [SerializeField] private Button _saveButton;
        [SerializeField] private Color _tabColor = new(0.65f, 0.63f, 0.55f);
        [SerializeField] private Color _selectedTabColor = new(1f, 0.98f, 0.88f);

        private readonly List<CustomizeOption> _options = new();
        private CharacterLook _look;
        private Tab _tab;

        protected override void Awake()
        {
            base.Awake();
            _optionTemplate.gameObject.SetActive(false);
            for (int i = 0; i < _tabs.Length; i++)
            {
                var tab = (Tab)i;
                _tabs[i].onClick.AddListener(() => ShowTab(tab));
            }
            _randomButton.onClick.AddListener(() => SetLook(CharacterLook.Random()));
            _saveButton.onClick.AddListener(() => _ = Run(Save, lockClose: true));
        }

        protected override void OnOpened()
        {
            ShowInfo(string.Empty);
            _look = PlayerProfile.Look;
            _preview.Show(_look);
            ShowTab(Tab.Hat);
        }

        private void ShowTab(Tab tab)
        {
            _tab = tab;
            for (int i = 0; i < _tabs.Length; i++)
                _tabs[i].image.color = i == (int)tab ? _selectedTabColor : _tabColor;

            uint first = tab == Tab.Hat ? 0u : 1u;
            uint last = tab switch
            {
                Tab.Hat => CharacterLook.HatCount,
                Tab.Face => CharacterLook.FaceCount,
                _ => CharacterLook.ColorCount,
            };
            int count = (int)(last - first + 1);
            while (_options.Count < count) _options.Add(Instantiate(_optionTemplate, _optionParent));
            for (int i = 0; i < _options.Count; i++)
            {
                _options[i].gameObject.SetActive(i < count);
                if (i < count) ShowOption(_options[i], first + (uint)i);
            }
            ShowSelection();
        }

        private void ShowOption(CustomizeOption option, uint id)
        {
            var parts = _preview.Parts;
            switch (_tab)
            {
                case Tab.Hat:
                    option.Show(id, parts.TryGetHat(id, out var hat) ? hat.Sprite : null, Color.white, Select);
                    break;
                case Tab.Face:
                    option.Show(id, parts.TryGetFace(id, out var face) ? face.Sprite : null, Color.white, Select);
                    break;
                default:
                    parts.TryGetColor(id, out var color);
                    option.Show(id, parts.Scarf.Sprite, color, Select);
                    break;
            }
        }

        private void Select(uint id) => SetLook(_tab switch
        {
            Tab.Hat => new CharacterLook(id, _look.FaceId, _look.ColorId),
            Tab.Face => new CharacterLook(_look.HatId, id, _look.ColorId),
            _ => new CharacterLook(_look.HatId, _look.FaceId, id),
        });

        private void SetLook(CharacterLook look)
        {
            _look = look;
            _preview.Show(look);
            ShowSelection();
        }

        private void ShowSelection()
        {
            uint selected = _tab switch { Tab.Hat => _look.HatId, Tab.Face => _look.FaceId, _ => _look.ColorId };
            foreach (var option in _options) option.SetSelected(option.Id == selected);
        }

        private async Task Save()
        {
            var look = _look;
            ShowInfo("저장하는 중입니다...");
            var result = await _client.CustomizeAsync(look);
            if (result != Result.Ok)
            {
                ShowError(Describe(result));
                return;
            }
            PlayerProfile.Look = look;
            Close();
        }
    }
}
