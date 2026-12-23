using UnityEngine;

namespace Eden.Game
{
    public enum PresentationState { Idle, Showing, Animating, Holding, Hiding }

    [DefaultExecutionOrder(-800)] // GameFlowController 초기화 이후, NetworkManager.Update 이전에 연결
    [DisallowMultipleComponent, RequireComponent(typeof(Canvas), typeof(RoundResultView))]
    public sealed class RoundResultController : MonoBehaviour
    {
        [SerializeField] private RoundResultView _view;

        [Header("연출 시간 (초)")]
        [SerializeField, Min(0)] private float _showDuration = 0.25f;
        [SerializeField, Min(0)] private float _scoreDuration = RoundResultAnimator.DefaultDuration;
        [SerializeField, Min(0)] private float _holdDuration = 1.2f;
        [SerializeField, Min(0)] private float _hideDuration = 0.25f;

        [Header("점수 표시")]
        [SerializeField, Min(0)] private uint _minimumBarScore = RoundResultSnapshot.DefaultMinimumScore;
        [SerializeField] private bool _highlightTopScores = true;

        private readonly RoundResultAnimator _animator = new();
        private Canvas _canvas;
        private GameFlowController _flow;
        private uint? _lastProcessedRound;
        private RoundResultSnapshot _pending;
        private RoundResultSnapshot _snapshot;
        private double _elapsed;

        public PresentationState State { get; private set; }
        // 표시 기준은 Snapshot을 만들 때 한 번만 사용합니다.
        public uint MinimumBarScore => _minimumBarScore;

        private void Awake()
        {
            _canvas = GetComponent<Canvas>();
            if (!_view) Debug.LogError("RoundResultController에 RoundResultView를 연결하세요.", this);
            ResetPresentation();
        }

        private void OnEnable() => BindFlow(GameFlowController.Instance);

        private void OnDisable()
        {
            UnbindFlow();
            CancelPresentation();
        }

        private void BindFlow(GameFlowController flow)
        {
            if (ReferenceEquals(_flow, flow)) return;
            UnbindFlow();
            CancelPresentation(); // 독립 미리보기나 이전 연결의 연출은 넘겨받지 않습니다.
            if (!flow) return;

            _flow = flow;
            // 재진입 시 이미 지나간 정산은 다시 재생하지 않습니다.
            _lastProcessedRound = flow.State.LastRoundResult?.Round;
            _flow.StateChanged += OnStateChanged;
        }

        private void UnbindFlow()
        {
            if (_flow) _flow.StateChanged -= OnStateChanged;
            _flow = null;
            _lastProcessedRound = null;
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            // 다른 구독자가 같은 이벤트를 처리하던 중 씬이나 Canvas를 닫을 수 있습니다.
            if (!_flow || !isActiveAndEnabled) return;

            const GameChange reset = GameChange.Disconnected | GameChange.Session |
                                     GameChange.ReturnedToRoom | GameChange.GameStarted;
            if ((changes & reset) != 0 || state.Phase == GamePhase.Waiting)
            {
                _lastProcessedRound = null;
                if (_pending != null || _snapshot != null) CancelPresentation();
                return;
            }

            // 이 이벤트의 명단과 점수를 즉시 고정합니다. 다음 패킷이 같은 프레임에 도착할 수 있습니다.
            if ((changes & GameChange.RoundResult) != 0 &&
                (!_lastProcessedRound.HasValue || state.Round > _lastProcessedRound.Value))
            {
                // 새 정산을 표시할 수 없을 때 이전 라운드가 대신 표시되면 안 됩니다.
                if (state.LastRoundResult?.Round != state.Round ||
                    !RoundResultSnapshot.TryCreate(state, MinimumBarScore, out var snapshot))
                {
                    CancelPresentation();
                    return;
                }

                _lastProcessedRound = snapshot.Round; // 입력 우선으로 생략한 정산도 처리된 것으로 봅니다.
                _pending = snapshot;
            }

            if (_pending == null && _snapshot == null) return;
            if ((changes & GameChange.GameEnded) != 0)
            {
                // 정상 종료는 같은 라운드의 정산만 계속합니다. 종료 점수로 새 연출을 만들지 않습니다.
                if (state.FinalResult == null || state.FinalResult.IsInterrupted ||
                    (_pending ?? _snapshot).Round != state.FinalResult.Round)
                    CancelPresentation();
                return;
            }

            if (RequiresImmediateInput(state)) CancelPresentation();
        }

        private static bool RequiresImmediateInput(GameState state)
        {
            if (!state.IsLocalParticipant || state.IsFainted(state.LocalPlayerId.Value)) return false;
            if (state.DiscardRequired > 0 || state.IsMyTurn) return true;
            if (state.GuardResponseDeadline is double deadline && deadline > Time.realtimeSinceStartupAsDouble)
                return true;

            return state.Phase == GamePhase.Night && !state.IsCurrentNightResolved &&
                   state.NightSubmission == NightSubmission.None && !state.IsRequestPending &&
                   state.RemainingSeconds(Time.realtimeSinceStartupAsDouble) > 0;
        }

        private void LateUpdate()
        {
            if (_pending == null) return;
            // 모든 Update 수신 처리 후 표시 여부만 결정합니다. 점수와 이름은 다시 읽지 않습니다.
            if (!_flow || !ReferenceEquals(_flow, GameFlowController.Instance) ||
                !CanPresent || RequiresImmediateInput(_flow.State))
            {
                CancelPresentation();
                return;
            }

            var snapshot = _pending;
            _pending = null;
            BeginResult(snapshot);
        }

        private void Update()
        {
            BindFlow(GameFlowController.Instance);
            if (State == PresentationState.Idle) return;
            if (!CanPresent || !_view.IsPanelVisible)
            {
                CancelPresentation();
                return;
            }
#if UNITY_EDITOR
            if (_staticPreview) return;
#endif
            UpdatePresentation(Time.unscaledDeltaTime);
        }

        private bool CanPresent => isActiveAndEnabled && _canvas && _canvas.isActiveAndEnabled &&
            _view && _view.isActiveAndEnabled;

        public void BeginResult(RoundResultSnapshot snapshot)
        {
            if (!PrepareResult(snapshot)) return;
            ChangeState(PresentationState.Showing);
            UpdatePresentation(0);
        }

        private bool PrepareResult(RoundResultSnapshot snapshot)
        {
            if (!CanPresent || snapshot == null || snapshot.Players.Count == 0)
            {
                Debug.LogError("결산을 시작할 수 없습니다. 활성 Canvas, View 참조와 정산 데이터를 확인하세요.", this);
                CancelPresentation();
                return false;
            }

            // Prepare가 이전 패널을 숨기고 모든 행을 0점으로 다시 연결합니다.
            _animator.Cancel();
            if (!_view.Prepare(snapshot))
            {
                ResetPresentation();
                return false;
            }

            _snapshot = snapshot;
#if UNITY_EDITOR
            _staticPreview = false;
#endif
            _view.SetAlpha(0f);
            _view.SetPanelVisible(true);
            return true;
        }

        private void ChangeState(PresentationState next)
        {
            State = next;
            _elapsed = 0;
            switch (next)
            {
                case PresentationState.Animating:
                    _view.SetAlpha(1f);
                    _animator.Begin(_scoreDuration);
                    break;
                case PresentationState.Holding:
                    _view.ApplyFinalScores();
                    if (_highlightTopScores && _snapshot.HighestScore > 0) _view.HighlightTopScores();
                    break;
                case PresentationState.Hiding:
                    _view.SetAlpha(1f);
                    break;
            }
        }

        private void UpdatePresentation(float deltaTime)
        {
            double remaining = ValidSeconds(deltaTime);
            // 각 단계는 시간을 모두 소비하거나 다음 단계로만 이동합니다. 0초 단계도 한 번만 통과합니다.
            while (State != PresentationState.Idle)
            {
                if (State == PresentationState.Animating)
                {
                    double progress = _animator.Tick(remaining, out remaining);
                    if (!_animator.IsCompleted)
                    {
                        _view.SetScoreProgress(progress);
                        return;
                    }
                    ChangeState(PresentationState.Holding);
                    continue;
                }

                double duration = State switch
                {
                    PresentationState.Showing => ValidSeconds(_showDuration),
                    PresentationState.Holding => ValidSeconds(_holdDuration),
                    _ => ValidSeconds(_hideDuration)
                };
                _elapsed += remaining;
                if (_elapsed < duration)
                {
                    if (State != PresentationState.Holding)
                    {
                        float alpha = Mathf.SmoothStep(0f, 1f, (float)(_elapsed / duration));
                        _view.SetAlpha(State == PresentationState.Showing ? alpha : 1f - alpha);
                    }
                    return;
                }

                remaining = _elapsed - duration;
                if (State == PresentationState.Showing) ChangeState(PresentationState.Animating);
                else if (State == PresentationState.Holding) ChangeState(PresentationState.Hiding);
                else ResetPresentation();
            }
        }

        private static double ValidSeconds(float seconds) =>
            seconds > 0 && !float.IsInfinity(seconds) ? seconds : 0;

        public void CompleteImmediately()
        {
            if (State != PresentationState.Showing && State != PresentationState.Animating) return;
            if (!CanPresent || !_view.IsPanelVisible)
            {
                CancelPresentation();
                return;
            }

            if (State == PresentationState.Showing) ChangeState(PresentationState.Animating);
            _animator.Complete();
            ChangeState(PresentationState.Holding);
            UpdatePresentation(0);
        }

        public void CancelPresentation()
        {
            _pending = null;
            ResetPresentation();
        }

        private void ResetPresentation()
        {
            _animator.Cancel();
            _snapshot = null;
            ChangeState(PresentationState.Idle);
#if UNITY_EDITOR
            _staticPreview = false;
#endif
            if (!_view) return;
            _view.ResetView();
            _view.SetAlpha(0f);
        }

#if UNITY_EDITOR
        private bool _staticPreview;

        internal void ShowStaticPreview(RoundResultSnapshot snapshot)
        {
            if (!PrepareResult(snapshot)) return;
            _staticPreview = true;
            _view.SetAlpha(1f);
            ChangeState(PresentationState.Holding);
        }
#endif
    }
}
