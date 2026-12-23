using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>라운드 정산 화면 프리팹의 루트에 구현합니다. 다음 라운드가 시작되면 프리팹째 제거됩니다.</summary>
    public interface IRoundResultView
    {
        void Show(RoundResult result, GameState state);
    }

    /// <summary>최종 결과 화면 프리팹의 루트에 구현합니다. 다 보면 close를 호출해 방으로 돌아갑니다.</summary>
    public interface IGameResultView
    {
        void Show(GameResult result, Action close);
    }

    /// <summary>정산과 최종 결과 화면이 들어갈 자리입니다. 프리팹을 넣기 전에는 글자만 있는 임시 화면을 씁니다.</summary>
    public sealed class ResultHost : MonoBehaviour
    {
        [Header("완성된 화면 (루트에 IRoundResultView / IGameResultView 필요)")]
        [SerializeField] private GameObject _roundResultPrefab;
        [SerializeField] private GameObject _gameResultPrefab;
        [SerializeField] private Transform _parent;

        [Header("임시 화면")]
        [SerializeField] private GameObject _placeholder;
        [SerializeField] private TMP_Text _title;
        [SerializeField] private TMP_Text _message;
        [SerializeField] private Button _closeButton;

        private GameFlowController _flow;
        private GameObject _view;

        private void Awake()
        {
            _placeholder.SetActive(false);
            _closeButton.onClick.AddListener(Close);
        }

        private void OnEnable()
        {
            _flow = GameFlowController.Instance;
            if (_flow != null) _flow.StateChanged += OnStateChanged;
        }

        private void OnDisable()
        {
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if ((changes & GameChange.GameEnded) != 0) ShowGame(state.FinalResult);
            else if ((changes & GameChange.RoundResult) != 0 && state.LastRoundResult is RoundResult round) ShowRound(round, state);
            else if ((changes & GameChange.Round) != 0) Clear();
        }

        private void ShowRound(RoundResult result, GameState state)
        {
            Clear();
            if (TryCreate<IRoundResultView>(_roundResultPrefab, out var view)) view.Show(result, state);
            else ShowPlaceholder($"{result.Round}라운드 종료",
                result.WinnerTeam == Eden.Network.Protocol.Team.Mafia ? "마피아 팀 승리" : "시민 팀 승리", canClose: false);
        }

        private void ShowGame(GameResult result)
        {
            Clear();
            if (TryCreate<IGameResultView>(_gameResultPrefab, out var view))
            {
                view.Show(result, Close);
                return;
            }
            var names = new string[result.WinnerIds.Count];
            for (int i = 0; i < names.Length; i++) names[i] = GameText.NicknameOf(result.Members, result.WinnerIds[i]);
            ShowPlaceholder("게임 종료", result.IsInterrupted
                ? "인원이 부족해 게임이 중단되었습니다." : $"우승  {string.Join(", ", names)}", canClose: true);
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

        private void ShowPlaceholder(string title, string message, bool canClose)
        {
            _title.text = title;
            _message.text = message;
            _closeButton.gameObject.SetActive(canClose);
            _placeholder.SetActive(true);
        }

        private void Clear()
        {
            _placeholder.SetActive(false);
            if (_view != null) Destroy(_view);
            _view = null;
        }

        private static void Close()
        {
            if (GameSceneFlow.Instance != null) GameSceneFlow.Instance.ReturnToRoom();
        }
    }
}
