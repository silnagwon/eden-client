using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    [DisallowMultipleComponent]
    public sealed class PlayerScoreItem : MonoBehaviour
    {
        [SerializeField] private TMP_Text _playerName;
        [SerializeField] private TMP_Text _scoreText;
        [SerializeField] private Image _scoreFill;
        [SerializeField] private GameObject _highlight;

        private uint _targetScore;
        private uint _maximumScore = 1;
        private uint? _displayedScore;

        internal uint TargetScore => _targetScore;
        private double FinalFill => (double)_targetScore / _maximumScore;
        internal bool HasReferences => _playerName && _scoreText && _scoreFill && _highlight;

        private void Awake() => ValidateReferences();

        [ContextMenu("Validate References")]
        private void ValidateReferences()
        {
            if (!HasReferences)
                Debug.LogError("PlayerScoreItem의 이름, 점수, 막대 또는 강조 참조가 누락되었습니다.", this);
        }

        public void Bind(PlayerScoreDisplayData data, uint maximumScore)
        {
            _targetScore = data.Score;
            _maximumScore = maximumScore == 0 ? 1u : maximumScore;
            SetPlayerName(data.Nickname);
            ResetProgress();
        }

        public void ResetProgress()
        {
            SetScore(0);
            SetFillAmount(0f);
            SetHighlighted(false);
        }

        public void SetProgress(double progress)
        {
            if (progress >= 1)
            {
                ApplyFinalScore();
                return;
            }

            if (!(progress > 0)) progress = 0;
            // 양수의 정수 변환은 내림입니다. 막대는 정수 점수와 무관하게 연속적으로 채웁니다.
            SetScore((uint)(_targetScore * progress));
            SetFillAmount((float)(FinalFill * progress));
        }

        public void ApplyFinalScore()
        {
            SetScore(_targetScore);
            SetFillAmount((float)FinalFill);
        }

        public void SetPlayerName(string nickname)
        {
            if (_playerName) _playerName.text = nickname ?? string.Empty;
        }

        public void SetScore(uint score)
        {
            if (!_scoreText || _displayedScore == score) return;
            _scoreText.text = score.ToString();
            _displayedScore = score;
        }

        public void SetFillAmount(float amount)
        {
            if (_scoreFill) _scoreFill.fillAmount = Mathf.Clamp01(amount);
        }

        public void SetHighlighted(bool highlighted)
        {
            if (_highlight) _highlight.SetActive(highlighted);
        }

        public void ResetItem()
        {
            _targetScore = 0;
            _maximumScore = 1;
            SetPlayerName(string.Empty);
            ResetProgress();
        }
    }
}
