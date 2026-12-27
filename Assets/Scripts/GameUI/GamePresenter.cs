using System.Collections;
using System.Collections.Generic;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>서버가 알린 사건을 순서대로 보여 줍니다. 입력과 제한 시간은 막지 않습니다.</summary>
    [DisallowMultipleComponent]
    public sealed class GamePresenter : MonoBehaviour
    {
        [SerializeField] private SeatBoard _board;
        [SerializeField] private CardDatabase _cards;

        [Header("가운데 띠")]
        [SerializeField] private CanvasGroup _banner;
        [SerializeField] private TMP_Text _bannerTitle;
        [SerializeField] private TMP_Text _bannerText;

        [Header("직업 공개")]
        [SerializeField] private CanvasGroup _jobCard;
        [SerializeField] private RectTransform _jobCardBody;
        [SerializeField] private TMP_Text _jobName;
        [SerializeField] private TMP_Text _jobInfo;
        [SerializeField] private TMP_Text _questTitle;
        [SerializeField] private TMP_Text _questInfo;

        [Header("카드와 숫자")]
        [SerializeField] private RectTransform _effects;
        [SerializeField] private Image _cardTemplate;
        [SerializeField] private TMP_Text _popTemplate;
        [SerializeField, Min(0.1f), Tooltip("카드 효과 텍스트의 기본 크기에 곱할 배율")]
        private float _popTextScale = 1.4f;
        [SerializeField] private Color _damage = new(0.86f, 0.2f, 0.17f);
        [SerializeField] private Color _heal = new(0.45f, 0.8f, 0.5f);
        [SerializeField] private Color _guard = new(0.55f, 0.75f, 1f);
        [SerializeField] private Color _loot = new(0.8f, 0.62f, 1f);

        [Header("기절 텍스트")]
        [SerializeField, Min(0.1f)] private float _faintTextScale = 1.4f;
        [SerializeField, ColorUsage(false)] private Color _faintColor = Color.red;

        // 밤 결과가 많아도 재생 시간을 제한한다.
        private const float NightEffectsSeconds = 3f;
        private const float PopSeconds = 0.8f;
        // 설명이 있을 때 제목을 올리는 높이
        private const float TitleOffset = 24f;

        private readonly Queue<IEnumerator> _steps = new();
        private GameFlowController _flow;
        private GameState _previousState;
        private TMP_Text _lastPop;
        private bool _playing;

        private void Awake()
        {
            _cardTemplate.gameObject.SetActive(false);
            _popTemplate.gameObject.SetActive(false);
            Hide(_banner);
            Hide(_jobCard);
        }

        private void OnEnable()
        {
            _flow = GameFlowController.Instance;
            if (_flow == null) return;
            _previousState = _flow.State;
            _flow.StateChanged += OnStateChanged;
            _flow.CardUsed += OnCardUsed;
            // 직업은 화면을 여는 동안 이미 도착해 있습니다.
            if (_flow.State.Phase == GamePhase.Preparing && _flow.State.Job is PlayerJob job) Play(RevealJob(job));
        }

        private void OnDisable()
        {
            ResetPresentation();
            _previousState = null;
            if (_flow == null) return;
            _flow.StateChanged -= OnStateChanged;
            _flow.CardUsed -= OnCardUsed;
        }

        private void ResetPresentation()
        {
            StopAllCoroutines();
            _steps.Clear();
            _lastPop = null;
            _playing = false;
            Hide(_banner);
            Hide(_jobCard);
            _questInfo.text = "-";
            // 중단된 코루틴이 직접 회수하지 못한 카드와 숫자만 정리한다.
            foreach (Transform effect in _effects)
            {
                if (effect == _cardTemplate.transform || effect == _popTemplate.transform) continue;
                effect.gameObject.SetActive(false);
                Destroy(effect.gameObject);
            }
        }

        private void Play(IEnumerator step)
        {
            _steps.Enqueue(step);
            if (_playing) return;
            _playing = true;
            StartCoroutine(PlayAll());
        }

        private IEnumerator PlayAll()
        {
            while (_steps.TryDequeue(out var step)) yield return step;
            _playing = false;
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            bool Has(GameChange change) => (changes & change) != 0;

            var previous = _previousState;
            _previousState = state;
            // 준비 중 같은 배정을 다시 동기화하면 진행 중인 공개 연출은 유지한다.
            if (Has(GameChange.Restored) && state.Phase == GamePhase.Preparing && _jobCard.gameObject.activeSelf &&
                previous.RoomId == state.RoomId && previous.LocalPlayerId == state.LocalPlayerId &&
                previous.Round == state.Round && previous.Job == state.Job)
            {
                RefreshQuest(state);
                return;
            }
            if (Has(GameChange.RoundResult | GameChange.Round | GameChange.GameEnded | GameChange.GameStarted |
                    GameChange.ReturnedToRoom | GameChange.Disconnected | GameChange.Session | GameChange.Restored))
                ResetPresentation();
            if (!state.IsPlaying || state.Phase == GamePhase.RoundResult) return;

            // 실시간 배정은 아침 시작보다 늦게 올 수 있다. 재접속 때만 준비 중인 배정을 공개한다.
            if (Has(GameChange.Job | GameChange.Round) && state.Job is PlayerJob job &&
                (Has(GameChange.Round) || previous.Job != job) &&
                (!Has(GameChange.Restored) || state.Phase == GamePhase.Preparing))
                Play(RevealJob(job));
            // 직업 공개 중 퀘스트나 대상 닉네임이 도착해도 연출을 다시 시작하지 않는다.
            if (Has(GameChange.Quest | GameChange.Participants) && _jobCard.gameObject.activeSelf)
                RefreshQuest(state);
            if (Has(GameChange.MorningStarted)) Play(ShowBanner($"{state.Cycle}번째 낮", string.Empty, 0.9f, state));
            if (Has(GameChange.NightStarted)) Play(ShowBanner($"{state.Cycle}번째 밤", string.Empty, 0.9f, state));
            if (Has(GameChange.Turn) && state.TurnPlayerId is uint turn)
            {
                if (_board.Find(turn) is { } seat) seat.Hop();
                if (state.IsMyTurn) Play(ShowBanner("내 차례", "카드 2장을 받았습니다", 0.7f, state, myTurn: true));
            }
            if (Has(GameChange.MorningAttackResult) && state.MorningAttack is { } attack) Play(ShowAttack(attack.TargetPlayerId, attack.Blocked));
            if (Has(GameChange.NightCardResult)) Play(ShowNight(state.LastNightCards, Time.time));
            if (Has(GameChange.Health) && Has(GameChange.MorningAttackResult | GameChange.NightCardResult) &&
                !Has(GameChange.Restored) && previous != null && previous.Round == state.Round)
                Play(ShowFaints(previous, state));
            if (Has(GameChange.PoliceResult) && state.Job == PlayerJob.POLICE && state.PoliceResults.Count > 0) ShowSuspect(state);
            if (Has(GameChange.QuestCompleted) && state.CompletedQuest is { } quest)
                Play(ShowBanner("퀘스트 완료", $"정산 때 {quest.BonusScore}점을 받습니다", 1f));
        }

        private void OnCardUsed(uint playerId, CardId card, uint? targetId)
        {
            Play(ThrowCard(card, playerId, targetId ?? playerId));
        }

        private void ShowSuspect(GameState state)
        {
            var (id, isMafia) = state.PoliceResults[^1];
            string name = state.NicknameOf(id);
            Play(ShowBanner(isMafia ? "마피아입니다" : "마피아가 아닙니다", name, 1.4f));
        }

        private void RefreshQuest(GameState state)
        {
            string description = state.Quest is { } quest
                ? GameText.Describe(quest.Type, state.NicknameOf(quest.TargetPlayerId)) : null;
            _questInfo.text = string.IsNullOrEmpty(description) ? "-" : description;
        }

        private IEnumerator RevealJob(PlayerJob job)
        {
            _jobName.text = GameText.Name(job);
            _jobName.color = job == PlayerJob.MAFIA ? _damage : new Color(0.09f, 0.08f, 0.07f);
            _jobInfo.text = GameText.Describe(job);
            RefreshQuest(_flow.State);
            _jobCard.gameObject.SetActive(true);
            yield return Tween(0.35f, t =>
            {
                _jobCard.alpha = t;
                _jobCardBody.localScale = new Vector3(Mathf.Sin(t * Mathf.PI * 0.5f), 1f, 1f);
            });
            yield return new WaitForSeconds(1.8f);
            yield return Tween(0.25f, t => _jobCard.alpha = 1f - t);
            Hide(_jobCard);
        }

        private IEnumerator ShowBanner(string title, string text, float seconds, GameState origin = null, bool myTurn = false)
        {
            // 직업 공개나 카드 연출을 기다리는 동안 지난 턴의 안내가 될 수 있다.
            bool Expired() => origin != null && (origin.Phase != _flow.State.Phase ||
                origin.Cycle != _flow.State.Cycle || (myTurn && !_flow.State.IsMyTurn) ||
                (origin.Phase == GamePhase.Night && _flow.State.IsCurrentNightResolved &&
                    _flow.State.LastNightCards.FaintedPlayerIds.Count > 0));
            if (Expired()) yield break;
            _bannerTitle.text = title;
            _bannerText.text = text;
            var titlePosition = _bannerTitle.rectTransform.anchoredPosition;
            titlePosition.y = text.Length > 0 ? TitleOffset : 0f;
            _bannerTitle.rectTransform.anchoredPosition = titlePosition;
            _banner.gameObject.SetActive(true);
            var body = (RectTransform)_banner.transform;
            yield return Tween(0.15f, t =>
            {
                _banner.alpha = t;
                body.localScale = new Vector3(1f, t, 1f);
            });
            for (float elapsed = 0f; elapsed < seconds && !Expired(); elapsed += Time.deltaTime)
                yield return null;
            if (!Expired()) yield return Tween(0.15f, t => _banner.alpha = 1f - t);
            Hide(_banner);
        }

        private IEnumerator ThrowCard(CardId id, uint from, uint to)
        {
            if (!TryCreateCard(id, out var card)) yield break;
            Vector2 start = PositionOf(from), end = PositionOf(to);
            float spin = from == to ? 0f : 360f;
            yield return Tween(0.4f, t =>
            {
                float ease = 1f - (1f - t) * (1f - t);
                card.rectTransform.anchoredPosition = Vector2.Lerp(start, end, ease) + Vector2.up * (Mathf.Sin(t * Mathf.PI) * 120f);
                card.rectTransform.localRotation = Quaternion.Euler(0f, 0f, spin * (1f - ease));
                card.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.5f, 1f, ease);
            });
            yield return new WaitForSeconds(0.2f);
            if (id == CardId.HealCard) Pop(to, "+1", _heal);
            if (id == CardId.LootCard) Pop(to, "약탈", _loot);
            if (id == CardId.DistributionCard) Pop(to, "카드 +2", _heal);
            yield return Tween(0.15f, t => card.color = new Color(1f, 1f, 1f, 1f - t));
            Destroy(card.gameObject);
        }

        private IEnumerator ShowAttack(uint target, bool blocked)
        {
            if (blocked)
            {
                yield return ShowCardOver(CardId.DefenseCard, target, 0.35f);
                Pop(target, "방어", _guard);
                yield break;
            }
            Hit(target, "-1");
            yield return new WaitForSeconds(0.35f);
        }

        private IEnumerator ShowNight(NightCardResult result, float receivedAt)
        {
            float each = Mathf.Min(0.6f, NightEffectsSeconds / Mathf.Max(1, result.Effects.Count));
            // 정산이 큐를 비우기 전에 마지막 카드 문구와 기절 문구가 차례로 끝날 시간을 남긴다.
            const float frameMargin = 0.15f;
            float cardDeadline = receivedAt + NightEffectsSeconds - 2f * PopSeconds - frameMargin;
            for (int i = 0; i < result.Effects.Count; i++)
            {
                var (type, target, amount) = result.Effects[i];
                var (card, text, color) = type switch
                {
                    NightEffectType.Attacked => (CardId.AttackCard, $"-{amount}", _damage),
                    NightEffectType.AttackBlocked => (CardId.DefenseCard, "방어", _guard),
                    NightEffectType.Healed => (CardId.HealCard, $"+{amount}", _heal),
                    _ => (CardId.LootCard, "약탈", _loot),
                };
                float seconds = result.FaintedPlayerIds.Count == 0 ? each :
                    Mathf.Clamp((cardDeadline - Time.time) / (result.Effects.Count - i), 0.1f, each);
                yield return ShowCardOver(card, target, seconds);
                if (type == NightEffectType.Attacked) Hit(target, text);
                else Pop(target, text, color);
            }
        }

        private IEnumerator ShowFaints(GameState previous, GameState result)
        {
            bool started = false;
            foreach (var (id, hp) in result.Health)
            {
                if (hp != 0 || !previous.TryGetHp(id, out var before) || before == 0) continue;

                // Rise는 큐와 별도로 실행된다. 직전 효과가 끝난 뒤 동시 기절자는 함께 표시한다.
                if (!started)
                    while (_lastPop != null) yield return null;
                if (!_flow.State.IsFainted(id) || _board.Find(id) == null) continue;
                Pop(id, "기절", _faintColor, _faintTextScale);
                started = true;
            }
            if (started)
                while (_lastPop != null) yield return null;
        }

        private IEnumerator ShowCardOver(CardId id, uint target, float seconds)
        {
            if (!TryCreateCard(id, out var card)) yield break;
            var rect = card.rectTransform;
            rect.anchoredPosition = PositionOf(target);
            yield return Tween(seconds * 0.35f, t => rect.localScale = new Vector3(t, 1f, 1f));
            yield return new WaitForSeconds(seconds * 0.45f);
            yield return Tween(seconds * 0.2f, t => card.color = new Color(1f, 1f, 1f, 1f - t));
            Destroy(card.gameObject);
        }

        private void Hit(uint target, string text)
        {
            if (_board.Find(target) is { } seat) seat.Shake();
            Pop(target, text, _damage);
        }

        private void Pop(uint target, string text, Color color) => Pop(target, text, color, _popTextScale);

        private void Pop(uint target, string text, Color color, float textScale)
        {
            var pop = Instantiate(_popTemplate, _effects);
            _lastPop = pop;
            // 긴 문구도 기존 중앙 위치에서 한 줄로 유지한다.
            pop.fontSize *= textScale;
            pop.rectTransform.sizeDelta *= textScale;
            pop.text = text;
            pop.color = color;
            pop.gameObject.SetActive(true);
            StartCoroutine(Rise(pop, PositionOf(target) + Vector2.up * 60f));
        }

        private static IEnumerator Rise(TMP_Text pop, Vector2 from)
        {
            yield return Tween(PopSeconds, t =>
            {
                pop.rectTransform.anchoredPosition = from + Vector2.up * (70f * t);
                pop.alpha = 1f - t * t;
            });
            Destroy(pop.gameObject);
        }

        private bool TryCreateCard(CardId id, out Image card)
        {
            card = null;
            if (CardIdMapping.ToCardType(id) is not CardType type || _cards.GetImage(type) is not { } sprite) return false;
            card = Instantiate(_cardTemplate, _effects);
            card.sprite = sprite;
            card.gameObject.SetActive(true);
            return true;
        }

        private Vector2 PositionOf(uint playerId)
        {
            var seat = _board.Find(playerId);
            var world = Camera.main;
            if (seat == null || world == null) return Vector2.zero;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_effects, world.WorldToScreenPoint(seat.Center),
                _effects.GetComponentInParent<Canvas>().rootCanvas.worldCamera, out var point);
            return point;
        }

        private static void Hide(CanvasGroup group)
        {
            group.alpha = 0f;
            group.gameObject.SetActive(false);
        }

        private static IEnumerator Tween(float seconds, System.Action<float> apply)
        {
            for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
            {
                apply(t);
                yield return null;
            }
            apply(1f);
        }
    }
}
