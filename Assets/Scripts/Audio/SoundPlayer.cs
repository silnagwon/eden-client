using System.Collections.Generic;
using System.Linq;
using Eden.Game;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Eden.Audio
{
    /// <summary>게임 시작 시 스스로 생성되어 씬이 바뀌어도 유지됩니다. 씬에 따로 배치하지 않습니다.</summary>
    public sealed class SoundPlayer : MonoBehaviour
    {
        private const string BgmKey = "Eden.BgmVolume";
        private const string SfxKey = "Eden.SfxVolume";
        private const string GameScene = "GameScene";
        private const float FadeSeconds = 0.8f;
        private const uint TickFrom = 5;

        public static SoundPlayer Instance { get; private set; }

        private readonly List<RaycastResult> _hits = new();
        private SoundTable _table;
        private AudioSource _bgm;
        private AudioSource _sfx;
        private GameFlowController _flow;
        private float _bgmVolume;
        private float _sfxVolume;
        private float _fade;
        private int _handCount;
        private uint _lastTick;
        private bool _previewing;
        private AudioClip _preview;

        public SoundTable Table => _table;

        public float BgmVolume
        {
            get => _bgmVolume;
            set => PlayerPrefs.SetFloat(BgmKey, _bgmVolume = Mathf.Clamp01(value));
        }

        public float SfxVolume
        {
            get => _sfxVolume;
            set => PlayerPrefs.SetFloat(SfxKey, _sfxVolume = Mathf.Clamp01(value));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Create()
        {
            var table = Resources.Load<SoundTable>("SoundTable");
            if (table == null)
            {
                Debug.LogWarning("Resources/SoundTable 에셋이 없어 소리를 재생하지 않습니다.");
                return;
            }

            var root = new GameObject(nameof(SoundPlayer));
            DontDestroyOnLoad(root);
            Instance = root.AddComponent<SoundPlayer>();
            Instance._table = table;
        }

        public static void Play(SoundId id)
        {
            if (Instance != null && Instance._table.TryGet(id, out var clip, out float volume))
                Instance._sfx.PlayOneShot(clip, volume * Instance._sfxVolume);
        }

        /// <summary>정지 컷처럼 짧은 순간 모든 소리를 끊습니다. 재생 위치는 계속 흐릅니다.</summary>
        internal static void SetMuted(bool muted)
        {
            if (Instance != null) Instance._bgm.mute = Instance._sfx.mute = muted;
        }

        /// <summary>SoundRoom에서 상황과 관계없이 BGM을 지정합니다. null이면 멈춥니다. 이 동안 클릭음은 나지 않습니다.</summary>
        public void Preview(AudioClip clip)
        {
            _previewing = true;
            _preview = clip;
        }

        public void StopEffects() => _sfx.Stop();

        public void EndPreview() => _previewing = false;

        private void Awake()
        {
            _bgm = gameObject.AddComponent<AudioSource>();
            _bgm.playOnAwake = false;
            _bgm.loop = true;
            _sfx = gameObject.AddComponent<AudioSource>();
            _sfx.playOnAwake = false;
            _bgmVolume = PlayerPrefs.GetFloat(BgmKey, 0.6f);
            _sfxVolume = PlayerPrefs.GetFloat(SfxKey, 1f);
        }

        private void Update()
        {
            BindFlow();
            PlayPointerSound();
            UpdateBgm();
        }

        private void OnDestroy()
        {
            if (_flow != null)
                _flow.StateChanged -= OnStateChanged;
        }

        // 서버 연결 오브젝트는 나중에 생기거나 교체될 수 있어 매 프레임 현재 인스턴스를 따라갑니다.
        private void BindFlow()
        {
            var current = GameFlowController.Instance;
            if (ReferenceEquals(_flow, current))
                return;
            if (_flow != null)
                _flow.StateChanged -= OnStateChanged;
            _flow = current;
            if (_flow == null)
                return;
            _handCount = _flow.State.Hand.Count;
            _flow.StateChanged += OnStateChanged;
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            bool Has(GameChange change) => (changes & change) != 0;

            if (Has(GameChange.GameStarted)) Play(SoundId.GameStart);
            if (Has(GameChange.MorningStarted)) Play(SoundId.Morning);
            if (Has(GameChange.NightStarted)) Play(SoundId.Night);
            if (Has(GameChange.Turn) && state.IsMyTurn) Play(SoundId.MyTurn);
            if (Has(GameChange.QuestCompleted)) Play(SoundId.QuestComplete);
            if (Has(GameChange.PlayerEliminated)) Play(SoundId.PlayerOut);
            if (Has(GameChange.RoundResult)) Play(SoundId.RoundResult);
            if (Has(GameChange.GameEnded))
                Play(state.LocalPlayerId is uint id && state.WinnerIds.Contains(id) ? SoundId.Win : SoundId.Lose);

            if (state.Hand.Count > _handCount) Play(SoundId.CardDraw);
            _handCount = state.Hand.Count;

            // 내가 행동할 수 있는 시간의 마지막 몇 초만 알립니다.
            bool counting = state.IsMyTurn || (state.Phase == GamePhase.Night && state.IsLocalParticipant);
            uint tick = counting && state.SecondsLeft <= TickFrom ? state.SecondsLeft : 0;
            if (tick != 0 && tick != _lastTick) Play(SoundId.TimerTick);
            _lastTick = tick;
        }

        // 버튼마다 소리를 연결하지 않아도 되도록 누른 UI의 종류로 구분합니다.
        private void PlayPointerSound()
        {
            var pointer = Pointer.current;
            var events = EventSystem.current;
            if (_previewing || pointer == null || events == null || !pointer.press.wasPressedThisFrame)
                return;

            events.RaycastAll(new PointerEventData(events) { position = pointer.position.ReadValue() }, _hits);
            if (_hits.Count > 0 && TryGetSound(_hits[0].gameObject, out var id))
                Play(id);
        }

        private static bool TryGetSound(GameObject hit, out SoundId id)
        {
            id = SoundId.ButtonClick;
            var target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hit);
            if (target == null)
                return false;
            if (target.TryGetComponent<Selectable>(out var selectable) && !selectable.IsInteractable())
                return false;

            if (target.TryGetComponent<TargetMarker>(out _))
                id = SoundId.TargetClick;
            else if (target.TryGetComponent<Card>(out _))
                id = SoundId.CardClick;
            else
                return selectable != null;
            return true;
        }

        private void UpdateBgm()
        {
            var next = SelectBgm();
            bool same = _bgm.clip == next;
            _fade = Mathf.MoveTowards(_fade, same && next != null ? 1f : 0f, Time.unscaledDeltaTime / FadeSeconds);
            if (!same && _fade <= 0f)
            {
                _bgm.clip = next;
                if (next != null)
                    _bgm.Play();
            }
            _bgm.volume = _fade * _bgmVolume;
        }

        private AudioClip SelectBgm()
        {
            if (_previewing)
                return _preview;

            var phase = _flow != null ? _flow.State.Phase : GamePhase.Waiting;
            switch (phase)
            {
                case GamePhase.Night: return _table.Night;
                case GamePhase.RoundResult:
                case GamePhase.Ended: return _table.Result;
                case GamePhase.Waiting:
                    return SceneManager.GetActiveScene().name == GameScene ? _table.Morning : _table.Lobby;
                default: return _table.Morning;
            }
        }
    }
}
