using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace Eden.Game
{
    [DisallowMultipleComponent]
    public sealed class DayNightVisualController : MonoBehaviour
    {
        [Serializable]
        private struct LightingPreset
        {
            [Min(0)] public float environmentIntensity;
            [Tooltip("저녁에는 설정값과 관계없이 랜턴이 소등됩니다.")]
            [Min(0)] public float lanternIntensity;
            public Color backgroundColor;

            [Tooltip("플레이어 RGB의 감광 비율 (0 = 원본, 0.9 = 원본의 10%)")]
            [Range(0, 1)] public float playerDarkness;
            [Tooltip("화면 가장자리 비네트의 최대 불투명도")]
            [Range(0, 1)] public float vignetteIntensity;
        }

        [Header("Scene")]
        [SerializeField] private Camera sceneCamera;
        [SerializeField] private Canvas backgroundCanvas;
        [SerializeField] private SpriteRenderer tableSurface;
        [SerializeField] private Light2D environmentLight;
        [SerializeField] private Light2D lanternLight;
        [SerializeField] private SpriteRenderer unlitGlass;
        [SerializeField] private Image vignette;

        [Header("Lantern")]
        [SerializeField] private Color lanternColor = new Color32(255, 187, 100, 255);
        [SerializeField] private Color emberColor = new Color32(255, 101, 38, 255);
        [SerializeField, Min(0.01f)] private float lanternRadius = 6.6f;
        [SerializeField, Range(0, 1)] private float lanternFalloff = 0.5f;

        [Header("Lantern Flicker")]
        [SerializeField] private bool flickerEnabled = true;
        [Tooltip("기준 밝기 대비 최대 변동 비율 (0.1 = ±10%)")]
        [SerializeField, Range(0f, 1f)] private float flickerStrength = 0.1f;
        [SerializeField, Min(0f)] private float flickerSpeed = 2f;

        [Header("Lantern Switch Flicker")]
        [Tooltip("점등·소등할 때의 깜빡임 횟수. 0이면 바로 밝기를 보간합니다.")]
        [SerializeField, Range(0, 4)] private int switchFlickerCount = 2;
        [Tooltip("한 번 깜빡이는 주기(초). 전환 시간의 절반 안에 들어가는 횟수만 재생합니다.")]
        [SerializeField, Min(0.2f)] private float switchFlickerInterval = 0.30f;
        [Tooltip("현재 밝기에서 목표 밝기 쪽으로 깜빡이는 비율. 평상시 불꽃 흔들림과 별개입니다.")]
        [SerializeField, Range(0f, 0.8f)] private float switchFlickerStrength = 0.70f;

        [Header("Presets")]
        [SerializeField] private LightingPreset morning = new LightingPreset
        {
            environmentIntensity = 0.5f,
            lanternIntensity = 1.5f,
            backgroundColor = new Color32(27, 36, 54, 255),
            playerDarkness = 0f,
            vignetteIntensity = 0.25f
        };
        [SerializeField] private LightingPreset evening = new LightingPreset
        {
            environmentIntensity = 0.15f,
            lanternIntensity = 0f,
            backgroundColor = new Color32(12, 17, 29, 255),
            playerDarkness = 0.9f,
            vignetteIntensity = 0.4f
        };

        [Header("Transitions")]
        [SerializeField, Min(0)] private float morningTransitionSeconds = 2f;
        [FormerlySerializedAs("<TransitionSeconds>k__BackingField")]
        [SerializeField, Min(0)] private float eveningTransitionSeconds = 2f;
        [SerializeField] private Color twilightBackground = new Color32(28, 26, 39, 255);

        private bool _isMorning = true;
        private float _eveningProgress;
        private float _baseLanternIntensity;
        private float _switchStartProgress;
        private float _switchStartLevel;
        private float _flickerTime;
        private PlayerVisualTint _playerTint;
        private GameFlowController _flow;

        private bool IsIdle => _flow && !_flow.State.IsPlaying;
        private float TargetProgress => _isMorning ? 0f : 1f;
        public bool IsTransitioning => _eveningProgress != TargetProgress;
        public float TransitionSeconds => _isMorning ? morningTransitionSeconds : eveningTransitionSeconds;

        private void OnEnable()
        {
            if (backgroundCanvas) backgroundCanvas.sortingLayerID = SortingLayer.layers[0].id;
            // 이전 레이어 설정에서는 뒷줄(2~14)과 앞줄(16~24) 사이에 상판을 그린다.
            if (tableSurface && unlitGlass &&
                (SortingLayer.NameToID("TableTop") == 0 || SortingLayer.NameToID("TableFrontPlayers") == 0))
            {
                tableSurface.sortingLayerID = unlitGlass.sortingLayerID = SortingLayer.NameToID("TablePlayers");
                tableSurface.sortingOrder = 15;
                unlitGlass.sortingOrder = 16;
                Debug.LogWarning("테이블 정렬 레이어가 누락됐습니다. ProjectSettings/TagManager.asset을 동기화하고 Unity를 다시 열어 주세요.", this);
            }
            BindFlow(GameFlowController.Instance);
        }

        private void BindFlow(GameFlowController flow)
        {
            UnbindFlow();
            _flow = flow;
            if (!_flow)
            {
                Apply(_isMorning);
                return;
            }

            // 씬 로딩 중 이미 처리된 시작 이벤트를 기다리지 않는다.
            _flow.StateChanged += OnStateChanged;
            if (IsIdle) ResetPresentation();
            else Apply(_flow.State.Phase != GamePhase.Night);
        }

        private void UnbindFlow()
        {
            if (_flow) _flow.StateChanged -= OnStateChanged;
            _flow = null;
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if (!isActiveAndEnabled || !_flow) return;
            const GameChange reset = GameChange.GameEnded | GameChange.ReturnedToRoom |
                                     GameChange.Disconnected | GameChange.Session;
            if ((changes & reset) != 0 || (state.Phase == GamePhase.Waiting && (changes & GameChange.Phase) != 0))
            {
                ResetPresentation();
                return;
            }
            if ((changes & GameChange.GameStarted) != 0)
            {
                // 대기 중 해제했던 플레이어 보정을 새 게임의 초기 설정으로 복원한다.
                Apply(isMorning: true);
                return;
            }

            // 턴, 타이머 및 정산 변경은 진행 중인 전환을 재시작하지 않는다.
            if ((changes & GameChange.MorningStarted) != 0 && state.Phase == GamePhase.Morning)
                BeginTransition(isMorning: true);
            else if ((changes & GameChange.NightStarted) != 0 && state.Phase == GamePhase.Night)
                BeginTransition(isMorning: false);
        }

        private void ResetPresentation()
        {
            _flickerTime = 0f;
            Apply(isMorning: true);
            _playerTint?.Restore();
        }

        private void OnDisable()
        {
            UnbindFlow();
            _eveningProgress = TargetProgress;
            _flickerTime = 0f;
            _playerTint?.Restore();
            if (lanternLight) lanternLight.intensity = _baseLanternIntensity;
        }

        // Inspector의 독립 미리보기는 서버 상태를 구독하지 않는 씬에서만 허용한다.
        [ContextMenu("Apply Morning", true)]
        [ContextMenu("Apply Evening", true)]
        [ContextMenu("Transition To Morning (Play Mode)", true)]
        [ContextMenu("Transition To Evening (Play Mode)", true)]
        private bool CanPreview() => !Application.isPlaying || !GameFlowController.Instance;

        [ContextMenu("Apply Morning")]
        public void ApplyMorning() { if (CanPreview()) Apply(isMorning: true); }

        [ContextMenu("Apply Evening")]
        public void ApplyEvening() { if (CanPreview()) Apply(isMorning: false); }

        [ContextMenu("Transition To Morning (Play Mode)")]
        public void TransitionToMorning() { if (CanPreview()) BeginTransition(isMorning: true); }

        [ContextMenu("Transition To Evening (Play Mode)")]
        public void TransitionToEvening() { if (CanPreview()) BeginTransition(isMorning: false); }

        private void BeginTransition(bool isMorning)
        {
            if (!Application.isPlaying || !isActiveAndEnabled || _isMorning == isMorning) return;
            if (!HasReferences()) return;

            // 역전환은 직전 프레임의 점등 수준에서 시작한다. 불꽃 노이즈는 다시 곱하지 않는다.
            _switchStartProgress = _eveningProgress;
            _switchStartLevel = Mathf.InverseLerp(0f, morning.lanternIntensity, _baseLanternIntensity);
            _isMorning = isMorning;
            if (TransitionSeconds <= 0f) Apply(isMorning);
        }

        // 전환 연출에서도 같은 기준으로 0~1 사이의 밝기를 직접 지정할 수 있다.
        public void SetPlayerBrightness(float multiplier)
        {
            _playerTint ??= new PlayerVisualTint(gameObject.scene);
            _playerTint.SetBrightness(multiplier);
        }

        private bool HasReferences()
        {
            if (sceneCamera && environmentLight && lanternLight && unlitGlass && vignette) return true;
            Debug.LogError("낮·밤 연출의 카메라, 조명, 소등 덮개와 비네트 연결을 확인하세요.", this);
            return false;
        }

        private void Apply(bool isMorning)
        {
            if (!HasReferences()) return;
#if UNITY_EDITOR
            if (!Application.isPlaying)
                UnityEditor.Undo.RecordObjects(new UnityEngine.Object[]
                    { sceneCamera, environmentLight, lanternLight, unlitGlass, vignette }, "Preview Day/Night");
#endif
            _isMorning = isMorning;
            _eveningProgress = TargetProgress;
            ApplyVisuals();
            RenderLantern(0f);
        }

        private void ApplyVisuals()
        {
            float t = Mathf.SmoothStep(0f, 1f, _eveningProgress);
            // 중간 하늘색은 연출에만 사용하며 별도의 게임 페이즈를 만들지 않는다.
            var sky = Color.Lerp(morning.backgroundColor, evening.backgroundColor, t);
            sceneCamera.backgroundColor = Color.Lerp(sky, twilightBackground, 4f * t * (1f - t));
            environmentLight.intensity = Mathf.Lerp(morning.environmentIntensity, evening.environmentIntensity, t);
            lanternLight.color = Color.Lerp(lanternColor, emberColor, t);
            lanternLight.pointLightOuterRadius = lanternRadius;
            lanternLight.falloffIntensity = lanternFalloff;
            float lanternLevel = GetLanternLevel();
            _baseLanternIntensity = Mathf.Max(0f, morning.lanternIntensity * lanternLevel);
            SetPlayerBrightness(1f - Mathf.Lerp(morning.playerDarkness, evening.playerDarkness, t));

            var shade = vignette.color;
            shade.a = Mathf.Lerp(morning.vignetteIntensity, evening.vignetteIntensity, t);
            vignette.color = shade;

            // 선형 공간에서 덮개가 합성될 때도 화면에 남는 불꽃 밝기가 점등 비율을 따르게 한다.
            float visibleFlame = QualitySettings.activeColorSpace == ColorSpace.Linear
                ? Mathf.GammaToLinearSpace(lanternLevel) : lanternLevel;
            var glass = unlitGlass.color;
            glass.a = _baseLanternIntensity <= 0f ? 1f : 1f - visibleFlame;
            unlitGlass.color = glass;
            unlitGlass.enabled = glass.a > 0f;
        }

        private float GetLanternLevel()
        {
            float target = _isMorning ? 1f : 0f;
            if (!IsTransitioning) return target;

            // 기존 전환 시계를 공유하되 랜턴에만 짧은 점멸 구간을 둔다.
            float duration = Mathf.Abs(TargetProgress - _switchStartProgress) * TransitionSeconds;
            float elapsed = Mathf.Abs(_eveningProgress - _switchStartProgress) * TransitionSeconds;
            float interval = Mathf.Max(0.2f, switchFlickerInterval);
            int count = Mathf.Min(switchFlickerCount, Mathf.FloorToInt(duration * 0.5f / interval));
            float blinkTime = switchFlickerStrength > 0f ? count * interval : 0f;
            if (elapsed < blinkTime)
            {
                // 주기의 30%씩 부드럽게 진입·복귀하고 가운데 40%는 점멸 밝기를 유지한다.
                float phase = Mathf.Repeat(elapsed / interval, 1f);
                float pulse = Mathf.SmoothStep(0f, 1f, Mathf.Min(phase, 1f - phase) / 0.3f);
                return Mathf.Lerp(_switchStartLevel, target, switchFlickerStrength * pulse);
            }

            float fade = Mathf.InverseLerp(blinkTime, duration, elapsed);
            return Mathf.SmoothStep(_switchStartLevel, target, fade);
        }

        private void LateUpdate()
        {
            // ServerNetwork가 뒤늦게 생성되거나 교체될 때만 구독을 갱신한다.
            if (!ReferenceEquals(_flow, GameFlowController.Instance))
            {
                _isMorning = true;
                BindFlow(GameFlowController.Instance);
            }
            if (IsIdle) return;

            // Inspector 메뉴 대기나 프레임 정지 시간이 첫 점멸과 전환 전체를 건너뛰지 않게 한다.
            // 서버 시계와 분리된 연출에만 한 프레임당 최대 50ms를 반영한다.
            float delta = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (IsTransitioning)
            {
                _eveningProgress = TransitionSeconds <= 0f ? TargetProgress
                    : Mathf.MoveTowards(_eveningProgress, TargetProgress, delta / TransitionSeconds);
                ApplyVisuals();
            }
            else _playerTint?.Refresh();
            RenderLantern(delta);
        }

        private void RenderLantern(float delta)
        {
            if (!lanternLight) return;
            if (_baseLanternIntensity <= 0f)
            {
                lanternLight.intensity = 0f;
                lanternLight.enabled = false;
                return;
            }

            float offset = 0f;
            if (!IsIdle && flickerEnabled && flickerStrength > 0f && flickerSpeed > 0f)
            {
                _flickerTime += delta * flickerSpeed;
                float noise = Mathf.PerlinNoise(_flickerTime, _flickerTime * 0.43f);
                offset = Mathf.Clamp(noise * 2f - 1f, -1f, 1f) * flickerStrength;
            }

            lanternLight.enabled = true;
            lanternLight.intensity = _baseLanternIntensity * (1f + offset);
        }
    }
}
