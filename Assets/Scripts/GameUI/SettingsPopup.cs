using System;
using Eden.Audio;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>Popups의 전면 차단막을 유지한 채 설정 본문과 퇴장 확인을 전환한다.</summary>
    [DisallowMultipleComponent]
    public sealed class SettingsPopup : MonoBehaviour
    {
        [SerializeField] private GameObject _panel;
        [SerializeField] private Button _close;
        [SerializeField] private Button _exit;
        [SerializeField] private Slider _bgm;
        [SerializeField] private Slider _sfx;
        [SerializeField] private TMP_Text _bgmValue;
        [SerializeField] private TMP_Text _sfxValue;

        private CanvasGroup _hudInput;
        private bool _wasInteractable;
        private bool _dirty;

        public bool IsOpen => gameObject.activeSelf;
        public event Action ExitRequested;

        private void Awake()
        {
            _close.onClick.AddListener(Close);
            _exit.onClick.AddListener(() => ExitRequested?.Invoke());
            _bgm.onValueChanged.AddListener(value => SetVolume(value, true));
            _sfx.onValueChanged.AddListener(value => SetVolume(value, false));
        }

        public void Open(CanvasGroup hudInput)
        {
            if (IsOpen) return;
            // 채팅 포커스를 해제하고, 게임 상태를 갱신하는 개별 버튼은 그대로 둔다.
            EventSystem.current?.SetSelectedGameObject(null);
            _hudInput = hudInput;
            _wasInteractable = hudInput.interactable;
            _hudInput.interactable = false;
            _panel.SetActive(true);
            gameObject.SetActive(true);
            var sound = SoundPlayer.Instance;
            _bgm.interactable = _sfx.interactable = sound != null;
            _bgm.SetValueWithoutNotify(sound != null ? sound.BgmVolume : 0f);
            _sfx.SetValueWithoutNotify(sound != null ? sound.SfxVolume : 0f);
            _bgmValue.text = sound != null ? Percent(_bgm.value) : "-";
            _sfxValue.text = sound != null ? Percent(_sfx.value) : "-";
        }

        private static string Percent(float volume) => $"{Mathf.RoundToInt(volume * 100f)}%";

        private void SetVolume(float value, bool bgm)
        {
            var sound = SoundPlayer.Instance;
            if (!IsOpen || sound == null) return;
            if (bgm)
            {
                sound.BgmVolume = value;
                _bgmValue.text = Percent(sound.BgmVolume);
            }
            else
            {
                sound.SfxVolume = value;
                _sfxValue.text = Percent(sound.SfxVolume);
            }
            _dirty = true;
        }

        public void ShowPanel(bool visible) => _panel.SetActive(visible);
        public void Close() => gameObject.SetActive(false);

        private void OnDisable()
        {
            if (_hudInput != null) _hudInput.interactable = _wasInteractable;
            _hudInput = null;
            if (!_dirty) return;
            PlayerPrefs.Save();
            _dirty = false;
        }
    }
}
