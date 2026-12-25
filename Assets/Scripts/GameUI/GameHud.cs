using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using Eden.Room;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>시간, 직업, 퀘스트를 표시하고 지금 할 수 있는 행동 버튼만 보여 줍니다.</summary>
    [DisallowMultipleComponent]
    public sealed class GameHud : MonoBehaviour
    {
        [Header("진행")]
        [SerializeField] private TMP_Text _phase;
        [SerializeField] private TMP_Text _timer;
        [SerializeField] private TMP_Text _turn;
        [SerializeField] private Color _ink = new(0.09f, 0.08f, 0.07f);
        [SerializeField] private Color _urgent = new(0.7f, 0.11f, 0.09f);

        [Header("내 정보")]
        [SerializeField] private TMP_Text _job;
        [SerializeField] private TMP_Text _jobInfo;
        [SerializeField] private TMP_Text _quest;
        [SerializeField] private TMP_Text _questBonus;
        [SerializeField] private GameObject _questDone;

        [Header("행동")]
        [SerializeField] private Button _useButton;
        [SerializeField] private TMP_Text _useLabel;
        [SerializeField] private Button _skipButton;
        [SerializeField] private TMP_Text _skipLabel;
        [SerializeField] private Button _investigateButton;
        [SerializeField] private TMP_Text _investigateLabel;
        [SerializeField] private GameObject _hintBox;
        [SerializeField] private TMP_Text _hint;
        [SerializeField] private PlayerSelector _investigationTargets;

        [Header("카드 설명")]
        [SerializeField] private PlayerHandView _hand;
        [SerializeField] private CardDatabase _cardDatabase;

        [Header("나가기")]
        [SerializeField] private Button _exitButton;
        [SerializeField] private GameObject _exitConfirm;
        [SerializeField] private Button _exitYes;
        [SerializeField] private Button _exitNo;

        private GameFlowController _flow;
        private CancellationTokenSource _picking;
        private bool _guardAsked;

        private void Awake()
        {
            _useButton.onClick.AddListener(() => Run(Use));
            _skipButton.onClick.AddListener(() => Run(Skip));
            _investigateButton.onClick.AddListener(ToggleInvestigation);
            _exitButton.onClick.AddListener(() => _exitConfirm.SetActive(true));
            _exitNo.onClick.AddListener(() => _exitConfirm.SetActive(false));
            _exitYes.onClick.AddListener(() => Run(Exit));
            _exitConfirm.SetActive(false);
        }

        private void OnEnable()
        {
            _flow = GameFlowController.Instance;
            if (_flow == null) return;
            _flow.StateChanged += OnStateChanged;
            Show(_flow.State);
        }

        private void OnDisable()
        {
            _picking?.Cancel();
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
        }

        private void OnStateChanged(GameChange changes, GameState state) => Show(state);

        private void Show(GameState state)
        {
            bool timed = state.StartedAt.HasValue;
            _timer.text = timed ? state.SecondsLeft.ToString() : "-";
            _timer.color = timed && state.SecondsLeft <= 5 ? _urgent : _ink;
            _phase.text = state.Phase switch
            {
                GamePhase.Morning => $"{state.Round}라운드  {state.Cycle}일차 낮",
                GamePhase.Night => $"{state.Round}라운드  {state.Cycle}일차 밤",
                GamePhase.RoundResult => $"{state.Round}라운드 정산",
                GamePhase.Preparing when state.Round > 0 => $"{state.Round}라운드",
                _ => "잠시만 기다려 주세요",
            };
            _turn.text = state.IsMyTurn ? "내 차례"
                : state.TurnPlayerId is uint id ? $"{state.NicknameOf(id)} 차례" : string.Empty;

            _job.text = state.Job is PlayerJob job ? GameText.Name(job) : "?";
            _job.color = state.Job == PlayerJob.MAFIA ? _urgent : _ink;
            _jobInfo.text = state.Job is PlayerJob own ? GameText.Describe(own) : string.Empty;
            _quest.text = state.Quest is { } quest
                ? GameText.Describe(quest.Type, state.NicknameOf(quest.TargetPlayerId)) : "없음";
            _questBonus.text = state.CompletedQuest is { } done ? $"+{done.BonusScore}점" : string.Empty;
            _questDone.SetActive(state.IsQuestCompleted);
        }

        // 고른 카드는 상태 알림 없이 바뀌므로 버튼과 안내는 매 프레임 맞춥니다.
        private void LateUpdate()
        {
            if (_flow == null)
            {
                SetButton(_useButton, false);
                SetButton(_skipButton, false);
                SetButton(_investigateButton, false);
                _hintBox.SetActive(false);
                return;
            }

            var state = _flow.State;
            var cards = _flow.Cards;
            int chosen = cards != null ? cards.Selections.Count : 0;
            bool selecting = cards != null && cards.IsSelecting;
            bool night = state.Phase == GamePhase.Night && !state.IsCurrentNightResolved;
            bool participating = state.IsLocalParticipant && !state.IsFainted(state.LocalPlayerId.Value);
            bool discarding = participating && state.IsMyTurn && state.DiscardRequired > 0;
            bool acting = participating && (state.IsMyTurn || night) && !discarding;
            bool investigating = _flow.IsInvestigating;

            SetButton(_useButton, discarding || (acting && !investigating),
                chosen > 0 && !selecting && !state.IsRequestPending && (!discarding || chosen == state.DiscardRequired));
            _useLabel.text = discarding ? $"버리기 {chosen}/{state.DiscardRequired}" : night ? "카드 내기"
                : chosen > 1 ? $"카드 사용 ({chosen})" : "카드 사용";
            SetButton(_skipButton, acting && !investigating, night ? _flow.CanSubmitNight : _flow.CanEndTurn);
            _skipLabel.text = night ? "내지 않기" : "턴 종료";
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
            if (_hand.HoveredCard is { } card && _cardDatabase.TryGetCardData(card.CardType, out var data)) return data.Description.Replace(". ", ".\n");
            if (!participating) return string.Empty;
            if (discarding) return $"손패가 넘쳤습니다.\n{state.DiscardRequired}장을 골라 버리세요.";
            if (night && state.NightSubmission != NightSubmission.None) return "다른 사람을 기다리는 중입니다.";
            if (investigating) return "조사에 쓸 카드 1장을\n고르세요. 카드는 버려집니다.";
            return string.Empty;
        }

        private static void SetButton(Button button, bool visible, bool interactable = false)
        {
            if (button.gameObject.activeSelf != visible) button.gameObject.SetActive(visible);
            button.interactable = interactable;
        }

        private async Task Use()
        {
            var state = _flow.State;
            var result = state.DiscardRequired > 0 ? await _flow.TrySendDiscardAsync()
                : state.Phase == GamePhase.Night ? await _flow.TrySendNightCardsAsync()
                : await _flow.TrySendMorningCardsAsync();
            if (result.Error != null) throw result.Error;
        }

        private Task Skip() => _flow.State.Phase == GamePhase.Night
            ? _flow.TryUseNoCardNightAsync() : _flow.TryEndTurnAsync();

        private void ToggleInvestigation()
        {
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

        private static async Task Exit()
        {
            // 방에서 나가면 GameSceneFlow가 방 화면으로 돌려보냅니다.
            if (RoomClient.Instance != null) await RoomClient.Instance.ExitRoomAsync();
        }

        private async void Run(Func<Task> action)
        {
            try { await action(); }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogWarning($"요청 실패: {error}", this); }
        }
    }
}
