using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using Eden.Room;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>시간, 직업, 퀘스트를 표시하고 지금 할 수 있는 행동 버튼만 보여 줍니다.</summary>
    [DisallowMultipleComponent]
    public sealed class GameHud : MonoBehaviour
    {
        [Header("진행")]
        [SerializeField] private RectTransform _safeArea;
        [FormerlySerializedAs("_phase")]
        [SerializeField] private TMP_Text _round;
        [SerializeField] private TMP_Text _cycle;
        [SerializeField] private TMP_Text _timer;
        [SerializeField] private TMP_Text _turn;
        [SerializeField] private Color _timerWarning = new(1f, 0.36f, 0.25f);

        [Header("내 정보")]
        [SerializeField] private ProfileCardView _profile;
        [SerializeField] private HealthView _localHealth;
        [SerializeField] private SeatBoard _board;
        [SerializeField] private TurnSpotlightController _spotlight;
        [SerializeField] private ScrollRect _investigationHistory;
        [SerializeField] private TMP_Text _investigationList;

        [Header("행동")]
        [SerializeField] private Button _discardConfirm;
        [SerializeField] private TMP_Text _discardLabel;
        [SerializeField] private Image _planBadge;
        [SerializeField] private Button _skipButton;
        [SerializeField] private TMP_Text _skipLabel;
        [SerializeField] private Button _investigateButton;
        [SerializeField] private TMP_Text _investigateLabel;
        [SerializeField] private GameObject _hintBox;
        [SerializeField] private TMP_Text _hint;
        [SerializeField] private PlayerSelector _investigationTargets;

        [Header("카드 설명")]
        [SerializeField] private PlayerHandView _hand;
        [SerializeField] private CardDropResolver _drops;
        [SerializeField] private CardDatabase _cardDatabase;
        [SerializeField] private GameObject _description;
        [SerializeField] private TMP_Text _cardTitle;
        [SerializeField] private TMP_Text _cardBody;

        [Header("설정 및 나가기")]
        [SerializeField] private CanvasGroup _hudInput;
        [FormerlySerializedAs("_exitButton")]
        [SerializeField] private Button _settingsButton;
        [SerializeField] private SettingsPopup _settings;
        [SerializeField] private GameObject _exitConfirm;
        [SerializeField] private Button _exitYes;
        [SerializeField] private Button _exitNo;

        private GameFlowController _flow;
        private CancellationTokenSource _picking;
        private bool _guardAsked;
        private bool _exiting;
        private RoundResultController _roundResult;
        private Color _timerColor;
        private Card _preview;
        private PlayerCardAction _actions;
        private bool _plansDirty;
        private bool _planPruned;
        private string _notice;
        private float _noticeUntil;

        private void Awake()
        {
            _drops.Bind(this, _hand, _profile, _board);
            _timerColor = _timer.color;
            FitSafeArea();
            _discardConfirm.onClick.AddListener(() => Run(ConfirmDiscard));
            _skipButton.onClick.AddListener(() => Run(FinishPhase));
            _investigateButton.onClick.AddListener(ToggleInvestigation);
            _settingsButton.onClick.AddListener(OpenSettings);
            _settings.ExitRequested += ConfirmExit;
            _exitNo.onClick.AddListener(CancelExit);
            _exitYes.onClick.AddListener(() => Run(Exit));
            CloseSettings();
        }

        // ResultHost.Awake가 생성하는 정산 연출은 다음 라운드에도 잠시 남을 수 있다.
        private void Start() => _roundResult = GetComponentInChildren<RoundResultController>(true);

        private void OnEnable() => BindFlow(GameFlowController.Instance);

        private void BindFlow(GameFlowController flow)
        {
            _drops.CancelDrag();
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
            _flow = flow;
            BindActions(_flow != null ? _flow.Cards : null);
            _notice = null;
            _profile.SetBlocked(true);
            ShowPreview(null);
            ShowLocalHealth(_flow != null ? _flow.State : null);
            _spotlight.ApplyTurn(_flow != null ? _flow.State : null);
            if (_flow == null)
            {
                _profile.Show(null, null);
                return;
            }
            _flow.StateChanged += OnStateChanged;
            Show(_flow.State);
            _profile.Show(_flow.State, _flow.GetComponent<PlayerRegistry>());
            ShowInvestigations(_flow.State);
        }

        private void OnDisable()
        {
            BindActions(null);
            if (_hand != null) _hand.ShowPlans(_planBadge, null, null);
            _drops.CancelDrag();
            _spotlight.Clear();
            ShowPreview(null);
            _profile.SetBlocked(true);
            CloseSettings();
            _picking?.Cancel();
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            const GameChange reset = GameChange.Disconnected | GameChange.Session | GameChange.ReturnedToRoom |
                                     GameChange.GameStarted | GameChange.RoundResult | GameChange.GameEnded;
            BindActions(_flow.Cards);
            if ((changes & (reset | GameChange.Round | GameChange.Cycle | GameChange.Turn | GameChange.Phase)) != 0)
                _notice = null;
            if ((changes & (GameChange.Hand | GameChange.Participants)) != 0) _plansDirty = true;
            if (_drops.IsDragging && ((changes & (reset | GameChange.Round | GameChange.Cycle | GameChange.Turn |
                GameChange.Phase | GameChange.Hand | GameChange.Participants | GameChange.Health)) != 0 ||
                !CanDragCard)) _drops.CancelDrag();
            if (_settings.IsOpen && ((changes & reset) != 0 || HasPriority(state))) CloseSettings();
            if ((changes & (reset | GameChange.Round | GameChange.Turn | GameChange.Phase |
                            GameChange.Participants | GameChange.Health)) != 0)
                _spotlight.ApplyTurn(state);
            Show(state);
            if ((changes & (reset | GameChange.Round | GameChange.Health | GameChange.Participants)) != 0)
                ShowLocalHealth(state);
            if ((changes & (reset | GameChange.Job | GameChange.Round | GameChange.Participants |
                            GameChange.Quest | GameChange.QuestCompleted)) != 0)
                _profile.Show(state, _flow.GetComponent<PlayerRegistry>());
            if ((changes & (reset | GameChange.Job | GameChange.Round | GameChange.Participants |
                            GameChange.PoliceResult)) != 0) ShowInvestigations(state);
        }

        private static bool HasPriority(GameState state) =>
            state.Phase is GamePhase.RoundResult or GamePhase.Ended ||
            state.GuardResponseDeadline.HasValue || state.DiscardRequired > 0;

        private void BindActions(PlayerCardAction action)
        {
            if (ReferenceEquals(action, _actions)) return;
            if (_actions != null) _actions.SelectionsChanged -= OnSelectionsChanged;
            _actions = action;
            if (_actions != null) _actions.SelectionsChanged += OnSelectionsChanged;
            _plansDirty = true;
        }

        private void OnSelectionsChanged(bool pruned)
        {
            _plansDirty = true;
            if (pruned && _actions.IsOpenFor(PlayerCardAction.SelectionMode.Morning))
            {
                // 변경 전 문구를 보고 누른 버튼이 빈 턴 종료나 일부 카드 제출로 바뀌지 않게 한다.
                _planPruned = true;
                Notify("사용할 수 없는 카드를\n계획에서 제외했습니다.");
            }
            else _notice = null;
        }

        private void Notify(string message)
        {
            _notice = message;
            _noticeUntil = Time.unscaledTime + 2.5f;
        }

        private bool CanOpenSettings => !_exiting && (_flow == null || !HasPriority(_flow.State)) &&
            (_roundResult == null || _roundResult.State == PresentationState.Idle);

        internal bool CanDragCard => isActiveAndEnabled && _flow != null && _flow == GameFlowController.Instance &&
            CanOpenSettings && !_settings.IsOpen && _picking == null && !_flow.IsInvestigating &&
            !_flow.State.IsRequestPending && !_flow.State.IsHandSnapshotRejected && _flow.Cards != null;

        internal bool CoversDropPoint(Vector2 point, Camera camera)
        {
            bool Contains(Transform t) => t.gameObject.activeInHierarchy &&
                RectTransformUtility.RectangleContainsScreenPoint((RectTransform)t, point, camera);
            return Contains(_localHealth.transform.parent) || Contains(_description.transform) ||
                   Contains(_hintBox.transform) || Contains(_investigationHistory.transform) ||
                   _board.ContainsHealth(point, camera);
        }

        private void OpenSettings()
        {
            if (!isActiveAndEnabled || !CanOpenSettings) return;
            _drops.CancelDrag();
            _settings.Open(_hudInput);
        }

        private void ConfirmExit()
        {
            if (!_settings.IsOpen || _exiting || _exitConfirm.activeSelf) return;
            _settings.ShowPanel(false);
            _exitConfirm.SetActive(true);
        }

        private void CancelExit()
        {
            if (!_exitConfirm.activeSelf || _exiting) return;
            _exitConfirm.SetActive(false);
            _settings.ShowPanel(true);
        }

        private void CloseSettings()
        {
            if (_exitConfirm != null) _exitConfirm.SetActive(false);
            if (_settings != null) _settings.Close();
        }

        private void Update()
        {
            if (!ReferenceEquals(_flow, GameFlowController.Instance)) BindFlow(GameFlowController.Instance);
            if (!_settings.IsOpen || Keyboard.current?.escapeKey.wasPressedThisFrame != true) return;
            if (_exitConfirm.activeSelf) CancelExit();
            else CloseSettings();
        }

        private void Show(GameState state)
        {
            bool timed = state.StartedAt.HasValue;
            _timer.text = timed ? state.SecondsLeft.ToString() : "-";
            bool urgent = timed && state.SecondsLeft <= 5;
            _timer.color = urgent ? _timerWarning : _timerColor;
            _timer.fontStyle = urgent ? FontStyles.Bold : FontStyles.Normal;

            _round.text = state.Round > 0 ? $"{state.Round}라운드" : string.Empty;
            // 서버는 최종 결과를 닫기 전에도 대기실 상태를 보낸다.
            _cycle.text = state.FinalResult != null ? "게임 종료" : state.Phase switch
            {
                GamePhase.Morning => state.Cycle > 0 ? $"{state.Cycle}번째 낮" : "낮",
                GamePhase.Night => state.Cycle > 0 ? $"{state.Cycle}번째 밤" : "밤",
                GamePhase.RoundResult => "라운드 정산",
                GamePhase.Ended => "게임 종료",
                GamePhase.Preparing => "준비 중",
                _ => "대기 중",
            };
            string turn = state.Phase switch
            {
                GamePhase.Night when state.IsCurrentNightResolved => "밤 결과",
                GamePhase.Night when state.NightSubmission != NightSubmission.None => "제출 대기 중",
                GamePhase.Night when state.LocalPlayerId is uint local && state.IsFainted(local) => "기절",
                GamePhase.Night => "밤 제출",
                GamePhase.Morning when state.IsMyTurn => "내 차례",
                GamePhase.Morning when state.TurnPlayerId is uint id => $"{state.NicknameOf(id)} 차례",
                _ => string.Empty,
            };
            if (_turn.text != turn || !timed)
            {
                // 숫자 폭은 고정하고 턴 문구가 바뀔 때만 두 텍스트를 함께 중앙에 맞춘다.
                _turn.text = turn;
                var label = _turn.rectTransform;
                float unused = Mathf.Max(0f, label.rect.width - _turn.preferredWidth);
                float offset = turn.Length == 0 ? -label.parent.GetComponent<RectTransform>().rect.width * 0.5f
                    + _timer.rectTransform.rect.width * 0.5f : -unused * 0.5f;
                label.anchoredPosition = _timer.rectTransform.anchoredPosition = new Vector2(offset, 0f);
            }
        }

        private void ShowInvestigations(GameState state)
        {
            bool visible = state.Job == PlayerJob.POLICE && state.IsLocalParticipant && state.IsPlaying;
            _investigationHistory.gameObject.SetActive(visible);
            if (!visible)
            {
                _investigationList.text = string.Empty;
                return;
            }

            var results = state.PoliceResults;
            var lines = new string[results.Count];
            for (int i = 0; i < lines.Length; i++)
            {
                var (id, mafia) = results[results.Count - 1 - i];
                lines[i] = $"{state.NicknameOf(id)} · {(mafia ? "마피아" : "마피아 아님")}";
            }
            string text = lines.Length == 0 ? "아직 조사한 사람이 없습니다." : string.Join("\n", lines);
            if (_investigationList.text == text) return;
            _investigationList.text = text;
            _investigationHistory.StopMovement();
            _investigationHistory.content.anchoredPosition = Vector2.zero;
        }

        private void ShowLocalHealth(GameState state)
        {
            _localHealth.Show(state?.LocalPlayerId is uint id && state.TryGetHp(id, out uint hp) ? hp : null);
        }

        private void ShowPreview(Card card)
        {
            if (ReferenceEquals(_preview, card)) return;
            _preview = card;
            _board.SetOpponentHealthVisible(card != null);
            if (card == null || _cardDatabase == null || !_cardDatabase.TryGetCardData(card.CardType, out var data)
                || string.IsNullOrWhiteSpace(data.Description))
            {
                _description.SetActive(false);
                return;
            }

            // 현재 CardDatabase는 이름과 설명을 "이름: 효과" 형식으로 저장한다.
            string text = data.Description;
            int split = text.IndexOf(':');
            _cardTitle.text = split > 0 ? text[..split].Trim() : card.CardType.ToString();
            _cardBody.text = (split > 0 ? text[(split + 1)..] : text).Trim().Replace(". ", ".\n");
            _description.SetActive(true);
        }

        // Hud, Tags, 손패는 같은 전체 화면을 서로 다른 루트 Canvas로 그린다.
        internal static Rect NormalizedSafeArea
        {
            get
            {
                var safe = Screen.safeArea;
                int width = Screen.width, height = Screen.height;
                if (width <= 0 || height <= 0 || safe.width <= 0 || safe.height <= 0)
                    return new Rect(0f, 0f, 1f, 1f);
                return new Rect(safe.x / width, safe.y / height, safe.width / width, safe.height / height);
            }
        }

        private void FitSafeArea()
        {
            var safe = NormalizedSafeArea;
            if (_safeArea.anchorMin != safe.min) _safeArea.anchorMin = safe.min;
            if (_safeArea.anchorMax != safe.max) _safeArea.anchorMax = safe.max;
        }

        // 계획 변경은 한 프레임에 한 번 손패와 버튼에 함께 반영한다.
        private void LateUpdate()
        {
            FitSafeArea();
            _settingsButton.interactable = CanOpenSettings;
            if (_settings.IsOpen && _roundResult != null && _roundResult.State != PresentationState.Idle)
                CloseSettings();
            _profile.SetBlocked(_settings.IsOpen || !CanOpenSettings || _flow == null ||
                                !_flow.State.IsPlaying || !_flow.State.IsLocalParticipant);
            if (_flow == null)
            {
                ShowPreview(null);
                SetButton(_discardConfirm, false);
                SetButton(_skipButton, false);
                SetButton(_investigateButton, false);
                _hintBox.SetActive(false);
                return;
            }

            var state = _flow.State;
            // 버리기·조사 중에도 행동 안내와 카드 설명은 함께 볼 수 있다.
            bool canPreview = _hand != null && !_settings.IsOpen && !_exiting &&
                state.IsPlaying && state.IsLocalParticipant && state.Phase != GamePhase.RoundResult &&
                !state.GuardResponseDeadline.HasValue && !state.IsHandSnapshotRejected &&
                (_roundResult == null || _roundResult.State == PresentationState.Idle);
            ShowPreview(canPreview ? _hand.PreviewCard : null);
            var cards = _flow.Cards;
            BindActions(cards);
            if (_plansDirty && _hand != null)
            {
                _hand.ShowPlans(_planBadge, cards, state);
                _plansDirty = false;
            }
            int chosen = cards != null ? cards.Selections.Count : 0;
            bool selecting = cards != null && cards.IsSelecting;
            bool night = state.Phase == GamePhase.Night && !state.IsCurrentNightResolved;
            bool participating = state.IsLocalParticipant && !state.IsFainted(state.LocalPlayerId.Value);
            bool discarding = participating && state.IsMyTurn && state.DiscardRequired > 0;
            bool acting = participating && (state.IsMyTurn || night) && !discarding;
            bool investigating = _flow.IsInvestigating;

            SetButton(_discardConfirm, discarding, discarding && CanConfirmDiscard);
            if (discarding) _discardLabel.text = $"버리기 확정 {chosen}/{state.DiscardRequired}";
            _planPruned = false;
            SetButton(_skipButton, acting && !investigating, acting && CanFinishPhase);
            _skipLabel.text = night ? "내지 않기" : chosen > 0 ? $"{chosen}장 사용 후 턴 종료" : "턴 종료";
            SetButton(_investigateButton, acting && night && state.Job == PlayerJob.POLICE,
                investigating || _flow.CanStartInvestigation);
            _investigateLabel.text = investigating ? "조사 취소" : "조사하기";

            string hint = Hint(state, participating, discarding, night, investigating, selecting);
            _hintBox.SetActive(hint.Length > 0);
            _hint.text = hint;

            if (investigating && chosen == 1 && _picking == null) Run(PickSuspect);
            if (!investigating || chosen == 0) _picking?.Cancel();
            AskGuard(state, cards);
        }

        private string Hint(GameState state, bool participating, bool discarding, bool night, bool investigating,
            bool selecting)
        {
            if (_flow.IsReconnecting) return "서버에 다시 연결하는 중입니다.";
            if (state.IsPlaying && state.IsLocalParticipant && !participating) return "기절했습니다.\n다음 라운드에 일어납니다.";
            if (selecting) return "대상을 고르세요.\n빈 곳을 누르면 취소합니다.";
            if (_picking != null) return "조사할 사람을 고르세요.";
            if (!participating) return string.Empty;
            if (discarding) return $"손패가 넘쳤습니다.\n{state.DiscardRequired}장을 골라 버리세요.";
            if (night && state.NightSubmission != NightSubmission.None) return "다른 사람을 기다리는 중입니다.";
            if (investigating) return "조사에 쓸 카드 1장을\n고르세요. 카드는 버려집니다.";
            if (_notice != null && Time.unscaledTime < _noticeUntil) return _notice;
            // 겹치거나 말줄임된 배지도 호버하면 순서와 대상 이름을 끝까지 읽을 수 있다.
            if (state.IsMyTurn && !_drops.IsDragging && _preview != null &&
                _preview.TryGetComponent<HandCardClick>(out var input)) return input.PlanLabel ?? string.Empty;
            return string.Empty;
        }

        private static void SetButton(Button button, bool visible, bool interactable = false)
        {
            if (button.gameObject.activeSelf != visible) button.gameObject.SetActive(visible);
            button.interactable = interactable;
        }

        internal void ApplyDrop(Card card, uint target)
        {
            if (!CanDragCard || !_flow.Cards.TryPlanDrop(card, target)) return;
            if (_flow.State.Phase == GamePhase.Night) Run(() => SendCards(_flow.TrySendNightCardsAsync()));
        }

        private bool CanConfirmDiscard => isActiveAndEnabled && _flow != null && !_settings.IsOpen &&
            !_exiting && !_drops.IsDragging && _flow.CanDiscard && _flow.Cards != null &&
            _flow.Cards.IsOpenFor(PlayerCardAction.SelectionMode.Discard) &&
            _flow.Cards.Selections.Count == _flow.State.DiscardRequired;

        private Task ConfirmDiscard() => CanConfirmDiscard
            ? SendCards(_flow.TrySendDiscardAsync()) : Task.CompletedTask;

        private bool CanFinishPhase => isActiveAndEnabled && _flow != null && CanOpenSettings &&
            !_settings.IsOpen && !_drops.IsDragging && !_flow.IsInvestigating && _picking == null &&
            (_flow.State.Phase == GamePhase.Night ? _flow.CanSubmitNight : _flow.CanEndTurn);

        private async Task FinishPhase()
        {
            if (_planPruned || !CanFinishPhase) return;
            if (_flow.State.Phase == GamePhase.Night) await _flow.TryUseNoCardNightAsync();
            else if (_flow.Cards != null && _flow.Cards.Selections.Count > 0)
                await SendCards(_flow.TrySendMorningCardsAsync());
            else await _flow.TryEndTurnAsync();
        }

        private async Task SendCards(Task<CardSendResult> sending)
        {
            var flow = _flow;
            var state = flow.State;
            var result = await sending;
            if (this == null || !isActiveAndEnabled || flow == null || _flow != flow ||
                flow.State.Round != state.Round || flow.State.Cycle != state.Cycle ||
                flow.State.Phase != state.Phase || flow.State.TurnPlayerId != state.TurnPlayerId) return;
            if (result.Status == CardSendStatus.InvalidRequest) Notify("카드와 대상을 다시 확인하세요.");
            else if (result.Status != CardSendStatus.Sent) Notify("카드를 전송하지 못했습니다.");
            if (result.Error != null) throw result.Error;
        }

        private void ToggleInvestigation()
        {
            _drops.CancelDrag();
            _picking?.Cancel();
            _flow.SetInvestigating(!_flow.IsInvestigating);
        }

        private async Task PickSuspect()
        {
            using var picking = new CancellationTokenSource();
            _picking = picking;
            try
            {
                var suspects = _flow.State.PlayerIds.Where(_flow.CanInvestigate).ToArray();
                _investigationTargets.gameObject.SetActive(true);
                uint target = await _investigationTargets.SelectAsync(suspects, picking.Token);
                var result = await _flow.TrySendInvestigationAsync(target);
                if (result.Error != null) throw result.Error;
            }
            finally
            {
                _picking = null;
                if (_investigationTargets != null) _investigationTargets.gameObject.SetActive(false);
            }
        }

        // 반응 시간이 3초뿐이므로 카드를 찾아 누르게 하지 않고 바로 묻습니다.
        private void AskGuard(GameState state, PlayerCardAction cards)
        {
            if (_flow.IsReconnecting || !state.GuardResponseDeadline.HasValue)
            {
                _guardAsked = false;
                return;
            }
            if (_guardAsked || cards == null || cards.IsSelecting ||
                !cards.IsOpenFor(PlayerCardAction.SelectionMode.MorningReaction)) return;
            foreach (var (id, card) in state.Hand)
            {
                if (card != CardId.DefenseCard) continue;
                _guardAsked = true;
                Run(() => cards.TrySelectCardAsync(id));
                return;
            }
        }

        private async Task Exit()
        {
            if (_exiting || !_exitConfirm.activeSelf || RoomClient.Instance == null) return;
            _exiting = true;
            _exitYes.interactable = _exitNo.interactable = false;
            try
            {
                // 방을 떠난 뒤의 씬 전환은 기존 GameSceneFlow가 담당한다.
                var result = await RoomClient.Instance.ExitRoomAsync();
                if (result is Result.Ok or Result.NotInRoom)
                {
                    if (this != null) CloseSettings();
                }
                else Debug.LogWarning($"나가기 실패: {result}", this);
            }
            finally
            {
                _exiting = false;
                if (this != null) _exitYes.interactable = _exitNo.interactable = true;
            }
        }

        private async void Run(Func<Task> action)
        {
            try { await action(); }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogWarning($"요청 실패: {error}", this); }
        }
    }
}
