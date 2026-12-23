using System.Collections.Generic;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    // 패널을 숨겨도 이 컴포넌트가 있는 Canvas 루트는 활성 상태를 유지합니다.
    [DisallowMultipleComponent]
    public sealed class RoundResultView : MonoBehaviour
    {
        [SerializeField] private GameObject _panel;
        [SerializeField] private CanvasGroup _canvasGroup;
        [SerializeField] private TMP_Text _roundTitle;
        [SerializeField] private TMP_Text _resultText;

        [Header("점수 목록")]
        [SerializeField] private RectTransform _scoreContainer;
        [SerializeField] private RectTransform _leftColumn;
        [SerializeField] private RectTransform _rightColumn;
        [SerializeField] private PlayerScoreItem _itemPrefab;

        private readonly List<PlayerScoreItem> _items = new(RoundResultSnapshot.MaxPlayers);
        private int _activeCount;
        private uint _highestScore;

        internal bool IsPanelVisible => _panel && _panel.activeInHierarchy && _canvasGroup;

        private void Awake() => ValidateReferences();

        private void OnDisable()
        {
            if (_activeCount > 0) ResetView();
        }

        [ContextMenu("Validate References")]
        private void ValidateReferences() => CheckReferences();

        private bool CheckReferences()
        {
            if (!_panel || !_canvasGroup || !_roundTitle || !_resultText)
            {
                Debug.LogError("RoundResultView의 패널, CanvasGroup, 제목 또는 결과 참조가 누락되었습니다.", this);
                return false;
            }

            if (!_scoreContainer || !_leftColumn || !_rightColumn || !_itemPrefab || !_itemPrefab.HasReferences ||
                !_scoreContainer.GetComponent<HorizontalLayoutGroup>() ||
                !_leftColumn.GetComponent<LayoutElement>() || !_leftColumn.GetComponent<VerticalLayoutGroup>() ||
                !_rightColumn.GetComponent<LayoutElement>() || !_rightColumn.GetComponent<VerticalLayoutGroup>())
            {
                Debug.LogError("RoundResultView의 점수 목록, 열 레이아웃 또는 행 프리팹 참조를 확인하세요.", this);
                return false;
            }
            return true;
        }

        // 표시 전에 행을 0점으로 준비합니다. 최종값 적용과 패널 표시는 호출자가 결정합니다.
        public bool Prepare(RoundResultSnapshot snapshot)
        {
            ResetView();
            if (!CheckReferences()) return false;
            int count = snapshot?.Players.Count ?? 0;
            if (count < 1 || count > RoundResultSnapshot.MaxPlayers)
            {
                Debug.LogError($"결산 표시 인원이 올바르지 않습니다. 인원 {count}명", this);
                return false;
            }

            SetRoundTitle($"{snapshot.Round}라운드 결산");
            SetResultText(snapshot.WinnerTeam switch
            {
                Team.Citizen => "시민팀 승리",
                Team.Mafia => "마피아팀 승리",
                _ => string.Empty
            });
            EnsureItemCount(count);
            ConfigureLayout(count);
            for (int i = 0; i < count; i++)
            {
                var item = _items[i];
                if (!item.HasReferences)
                {
                    Debug.LogError($"결산 행 {i + 1}의 UI 참조가 누락되었습니다.", item);
                    ResetView();
                    return false;
                }
                item.Bind(snapshot.Players[i], snapshot.MaximumScore);
                item.gameObject.SetActive(true);
            }
            _activeCount = count;
            _highestScore = snapshot.HighestScore;
            return true;
        }

        private void EnsureItemCount(int count)
        {
            _items.RemoveAll(item => !item);
            while (_items.Count < count)
                _items.Add(Instantiate(_itemPrefab, _leftColumn, false));
        }

        private void ConfigureLayout(int count)
        {
            bool single = count <= 6;
            int leftCount = single ? count : (count + 1) / 2;
            _leftColumn.gameObject.SetActive(true);
            _rightColumn.gameObject.SetActive(!single);
            _leftColumn.GetComponent<LayoutElement>().preferredWidth = single ? 840 : 700;
            _leftColumn.GetComponent<VerticalLayoutGroup>().childAlignment =
                single ? TextAnchor.MiddleCenter : TextAnchor.UpperCenter;

            for (int i = 0; i < count; i++)
            {
                var row = _items[i].transform;
                bool left = i < leftCount;
                var column = left ? _leftColumn : _rightColumn;
                if (row.parent != column) row.SetParent(column, false);
                row.SetSiblingIndex(left ? i : i - leftCount);
            }
        }

        public void ResetScoreProgress()
        {
            for (int i = 0; i < _activeCount; i++)
                if (_items[i]) _items[i].ResetProgress();
        }

        public void SetScoreProgress(double progress)
        {
            for (int i = 0; i < _activeCount; i++)
                if (_items[i]) _items[i].SetProgress(progress);
        }

        public void ApplyFinalScores()
        {
            for (int i = 0; i < _activeCount; i++)
                if (_items[i]) _items[i].ApplyFinalScore();
        }

        public void HighlightTopScores(bool enabled = true)
        {
            for (int i = 0; i < _activeCount; i++)
            {
                var item = _items[i];
                if (item) item.SetHighlighted(enabled && _highestScore > 0 && item.TargetScore == _highestScore);
            }
        }

        public void SetPanelVisible(bool visible)
        {
            if (!_panel) return;
            _panel.SetActive(visible);
            if (visible && _scoreContainer)
                LayoutRebuilder.ForceRebuildLayoutImmediate(_scoreContainer);
        }

        public void SetAlpha(float alpha)
        {
            if (_canvasGroup) _canvasGroup.alpha = Mathf.Clamp01(alpha);
        }

        public void SetRoundTitle(string title)
        {
            if (_roundTitle) _roundTitle.text = title ?? string.Empty;
        }

        public void SetResultText(string result)
        {
            if (_resultText) _resultText.text = result ?? string.Empty;
        }

        public void ResetView()
        {
            SetPanelVisible(false);
            foreach (var item in _items)
            {
                if (!item) continue;
                item.ResetItem();
                item.gameObject.SetActive(false);
            }
            _activeCount = 0;
            _highestScore = 0;
            SetAlpha(1f);
            SetRoundTitle("라운드 결산");
            SetResultText(string.Empty);
        }
    }
}
