using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>라운드 정산 화면 프리팹의 루트에 구현합니다. 독립 Canvas는 HUD와 함께 재사용합니다.</summary>
    public interface IRoundResultView
    {
        void Show(RoundResult result, GameState state);
    }

    /// <summary>최종 결과 화면 프리팹의 루트에 구현합니다. 다 보면 close를 호출해 방으로 돌아갑니다.</summary>
    public interface IGameResultView
    {
        void Show(GameResult result, Action close);
    }

    /// <summary>라운드 정산과 게임 종료 시 HUD의 공용 결과 화면을 표시합니다.</summary>
    public sealed class ResultHost : MonoBehaviour
    {
        [Header("완성된 화면 (루트에 IRoundResultView / IGameResultView 필요)")]
        [SerializeField] private GameObject _roundResultPrefab;
        [SerializeField] private GameObject _gameResultPrefab;
        [SerializeField] private Transform _parent;

        [Header("HUD 공용 결과 화면")]
        [SerializeField] private Image _background;
        [SerializeField] private TMP_Text _title;
        [SerializeField] private TMP_Text _message;
        [SerializeField] private Button _closeButton;
        [SerializeField] private Image _backlight;
        [SerializeField] private CharacterView _character;
        [SerializeField] private CanvasGroup _characterGroup;
        [SerializeField] private CanvasGroup _buttonGroup;

        [Header("승패 연출 색상")]
        [SerializeField] private Color _victoryColor = new Color32(66, 156, 255, 255);
        [SerializeField] private Color _defeatColor = new Color32(255, 69, 69, 255);

        [Header("결과 화면 페이드인 시간 (초)")]
        [SerializeField, Min(0f)] private float _backgroundSeconds = 0.4f;
        [SerializeField, Min(0f)] private float _characterSeconds = 0.5f;
        [SerializeField, Min(0f)] private float _titleSeconds = 0.3f;
        [SerializeField, Min(0f)] private float _buttonSeconds = 0.2f;

        private GameFlowController _flow;
        private GameObject _view;
        private Canvas _roundCanvas;
        private bool _showingGame;
        private Color _backgroundColor;
        private Color _neutralLight;
        private Color _neutralTitle;

        private void Awake()
        {
            _backgroundColor = _background.color;
            _neutralLight = _backlight.color;
            _neutralTitle = _title.color;
            Clear();
            _closeButton.onClick.AddListener(Close);

            // 별도 Canvas는 ResultSlot에 중첩하면 자체 CanvasScaler가 적용되지 않습니다.
            if (_roundResultPrefab && _roundResultPrefab.TryGetComponent<Canvas>(out var prefab) &&
                prefab.TryGetComponent<IRoundResultView>(out _))
            {
                _roundCanvas = Instantiate(prefab, transform, false);
                _roundCanvas.name = prefab.name;
                _roundCanvas.worldCamera = _parent.GetComponentInParent<Canvas>().worldCamera;
            }
        }

        private void OnEnable() => BindFlow(GameFlowController.Instance);
        private void OnDisable()
        {
            BindFlow(null);
            Clear();
        }

        private void Update() => BindFlow(GameFlowController.Instance);

        private void BindFlow(GameFlowController flow)
        {
            if (ReferenceEquals(_flow, flow)) return;
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
            _flow = flow;
            if (_flow != null) _flow.StateChanged += OnStateChanged;
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if ((changes & GameChange.GameEnded) != 0) ShowGame(state.FinalResult);
            else if ((changes & GameChange.RoundResult) != 0 && state.LastRoundResult is RoundResult round) ShowRound(round, state);
            else if ((changes & (GameChange.Round | GameChange.GameStarted | GameChange.Session |
                                 GameChange.Disconnected)) != 0) Clear();
        }

        private void ShowRound(RoundResult result, GameState state)
        {
            Clear();
            if (_roundCanvas && _roundCanvas.TryGetComponent<IRoundResultView>(out var cached)) cached.Show(result, state);
            else if (TryCreate<IRoundResultView>(_roundResultPrefab, out var view)) view.Show(result, state);
            else ShowPanel($"{result.Round}라운드 종료",
                result.WinnerTeam == Eden.Network.Protocol.Team.Mafia ? "마피아 팀 승리" : "시민 팀 승리");
        }

        private void ShowGame(GameResult result)
        {
            // 종료 직후의 방 정보 갱신은 같은 게임의 결과 화면을 유지합니다.
            if (_showingGame || result == null) return;
            Clear();
            _showingGame = true;
            if (TryCreate<IGameResultView>(_gameResultPrefab, out var view))
            {
                view.Show(result, Close);
                return;
            }
            if (result.IsInterrupted)
            {
                ShowPanel("게임 종료", "인원이 부족해 게임이 중단되었습니다.", result);
                return;
            }

            var names = new string[result.WinnerIds.Count];
            bool won = false;
            for (int i = 0; i < names.Length; i++)
            {
                uint id = result.WinnerIds[i];
                names[i] = GameText.NicknameOf(result.Members, id);
                if (id == result.LocalPlayerId) won = true;
            }
            string title = result.LocalPlayerId.HasValue ? (won ? "승리" : "패배") : "게임 종료";
            Color? accent = result.LocalPlayerId.HasValue ? (won ? _victoryColor : _defeatColor) : null;
            ShowPanel(title, $"우승  {string.Join(", ", names)}", result, accent);
        }

        private bool TryCreate<T>(GameObject prefab, out T view) where T : class
        {
            view = null;
            if (prefab == null) return false;
            _view = Instantiate(prefab, _parent, false);
            if (_view.TryGetComponent(out view)) return true;
            Debug.LogError($"{prefab.name} 루트에 {typeof(T).Name} 구현이 없습니다.", this);
            Destroy(_view);
            return false;
        }

        private void ShowPanel(string title, string message, GameResult result = null, Color? accent = null)
        {
            _title.text = title;
            _message.text = message;
            if (result != null) ShowLocalCharacter(result);
            _backlight.gameObject.SetActive(_character.gameObject.activeSelf);
            _closeButton.gameObject.SetActive(result != null);
            _background.gameObject.SetActive(true);
            if (result != null) StartCoroutine(Reveal(accent ?? _neutralTitle, accent ?? _neutralLight));
        }

        private IEnumerator Reveal(Color title, Color light)
        {
            // 한 시간축에서 진행해 프레임 경계를 넘은 시간도 다음 단계에 반영합니다.
            float titleStart = _backgroundSeconds + _characterSeconds;
            float buttonStart = titleStart + _titleSeconds;
            for (float elapsed = 0f; ; elapsed += Time.unscaledDeltaTime)
            {
                float background = Progress(elapsed, _backgroundSeconds);
                float character = Progress(elapsed - _backgroundSeconds, _characterSeconds);
                float text = Progress(elapsed - titleStart, _titleSeconds);
                float button = Progress(elapsed - buttonStart, _buttonSeconds);

                _background.color = Fade(_backgroundColor, background);
                _backlight.color = Fade(light, character);
                _characterGroup.alpha = character;
                _title.color = Fade(title, text);
                _message.alpha = text;
                _buttonGroup.alpha = button;
                if (button >= 1f) break;
                yield return null;
            }
            _buttonGroup.blocksRaycasts = true;
            _closeButton.interactable = true;
        }

        private static float Progress(float elapsed, float duration) =>
            elapsed < 0f ? 0f : duration <= 0f ? 1f : Mathf.Clamp01(elapsed / duration);

        private static Color Fade(Color color, float progress)
        {
            color.a *= progress;
            return color;
        }

        private void ShowLocalCharacter(GameResult result)
        {
            // 방 복귀 알림으로 교체되는 현재 명단 대신 게임 종료 시점의 명단을 사용합니다.
            if (result.LocalPlayerId is not uint id) return;
            foreach (var member in result.Members)
            {
                if (member.PlayerId != id) continue;
                var look = new CharacterLook(member.HatId, member.FaceId, member.ColorId);
                _character.Show(look, Color.gray);
                FitCharacter(look.HatId);
                _character.gameObject.SetActive(true);
                return;
            }
        }

        private void FitCharacter(uint hatId)
        {
            // 모든 파츠는 같은 정사각형 좌표계를 사용합니다. 몸과 모자의 합친 영역을 중앙에 맞춥니다.
            var parts = _character.Parts;
            var bounds = parts.Body.Area;
            if (parts.TryGetHat(hatId, out var hat))
            {
                bounds.min = Vector2.Min(bounds.min, hat.Area.min);
                bounds.max = Vector2.Max(bounds.max, hat.Area.max);
            }

            var portrait = (RectTransform)_character.transform;
            var slot = ((RectTransform)portrait.parent).rect;
            float size = Mathf.Min(slot.width / bounds.width, slot.height / bounds.height);
            portrait.sizeDelta = Vector2.one * size;
            portrait.anchoredPosition = (portrait.pivot - bounds.center) * size;
        }

        private void Clear()
        {
            StopAllCoroutines();
            _showingGame = false;
            _background.gameObject.SetActive(false);
            _background.color = _backgroundColor;
            _title.color = _neutralTitle;
            _message.alpha = 1f;
            _character.gameObject.SetActive(false);
            _characterGroup.alpha = 0f;
            _backlight.gameObject.SetActive(false);
            _backlight.color = _neutralLight;
            _buttonGroup.alpha = 0f;
            _buttonGroup.blocksRaycasts = false;
            _closeButton.interactable = false;
            if (_view != null) Destroy(_view);
            _view = null;
        }

        private void Close()
        {
            if (_background.gameObject.activeSelf && !_closeButton.interactable) return;
            if (GameSceneFlow.Instance == null) return;
            Clear();
            GameSceneFlow.Instance.ReturnToRoom();
        }
    }
}
