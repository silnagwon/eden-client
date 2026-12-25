using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Eden.Game
{
    /// <summary>GameHud가 전달한 턴만 표시한다. 타이머 정지와 카드 입력 상태에는 의존하지 않는다.</summary>
    [DisallowMultipleComponent]
    public sealed class TurnSpotlightController : MonoBehaviour
    {
        [SerializeField] private SeatBoard _board;
        [SerializeField] private ProfileCardView _profile;
        [Tooltip("GameScene의 독립된 TurnSpotlight")]
        [SerializeField] private MeshRenderer _beam;
        [Header("전환 (초)")]
        [SerializeField, Min(0f)] private float _fadeOut = 0.2f;
        [SerializeField, Min(0f)] private float _fadeIn = 0.25f;
        [Header("월드 빛줄기")]
        [SerializeField, Range(0f, 1f)] private float _worldStrength = 0.8f;
        [SerializeField, Min(0.01f)] private float _width = 2.15f;
        [SerializeField, Min(0f)] private float _aboveHead = 1.75f;
        [Header("내 프로필")]
        [SerializeField, Range(0f, 1f)] private float _profileStrength = 0.85f;

        private static readonly int WorldStrength = Shader.PropertyToID("_WorldStrength");
        private MaterialPropertyBlock _properties;
        private (uint Id, bool Local)? _target;
        private (uint Id, bool Local)? _shown;
        private SeatView _seat;
        private float _level;

        public void ApplyTurn(GameState state)
        {
            if (state == null || !state.IsPlaying || state.Phase == GamePhase.RoundResult)
            {
                Clear();
                return;
            }

            // 기절·퇴장한 이전 대상은 새 턴을 기다리는 동안에도 비추지 않는다.
            if (_shown is { } previous && (state.IsFainted(previous.Id) || !state.PlayerIds.Contains(previous.Id)))
                Clear();

            _target = state.Phase == GamePhase.Morning && state.LocalPlayerId.HasValue &&
                      state.TurnPlayerId is uint id && state.PlayerIds.Contains(id) && !state.IsFainted(id)
                ? (id, state.IsMyTurn) : null;
        }

        public void Clear()
        {
            _target = null;
            Hide();
        }

        private void OnDisable() => Hide();

        private void Hide()
        {
            _level = 0f;
            _shown = null;
            _seat = null;
            if (_beam != null) _beam.enabled = false;
            if (_profile != null) _profile.SetHighlight(false);
        }

        private void LateUpdate()
        {
            if (!_shown.HasValue)
            {
                if (_target is not { } next) return;
                if (!next.Local)
                {
                    if (_beam == null || _board == null) return;
                    _seat = _board.Find(next.Id);
                    if (_seat == null || !_seat.isActiveAndEnabled) return;
                    // 상판 뒤쪽 좌석은 TableBackPlayers에 있다. 같은 레이어의 모든 말 뒤에 그린다.
                    _beam.sortingLayerID = _seat.GetComponent<SortingGroup>().sortingLayerID;
                }
                else if (_profile == null || !_profile.isActiveAndEnabled) return;
                _shown = next;
            }

            bool local = _shown.Value.Local;
            if (local ? _profile == null || !_profile.isActiveAndEnabled :
                _seat == null || !_seat.isActiveAndEnabled || _beam == null)
            {
                Hide();
                return;
            }

            // 진행률 하나만 반전하거나 갱신하므로 전환 중 새 턴이 와도 중간 대상을 재생하지 않는다.
            bool entering = _shown == _target;
            float seconds = entering ? _fadeIn : _fadeOut;
            _level = Mathf.MoveTowards(_level, entering ? 1f : 0f, seconds > 0f ? Time.unscaledDeltaTime / seconds : 1f);
            if (!entering && _level == 0f)
            {
                Hide();
                return;
            }

            float weight = Mathf.SmoothStep(0f, 1f, _level);
            if (local)
            {
                _profile.SetHighlightStrength(weight * _profileStrength);
                return;
            }

            // 빛의 바닥 타원 중심(아래에서 7%)을 움직이는 캐릭터의 발에 맞춘다.
            Bounds bounds = _seat.SpotlightBounds;
            float height = (bounds.size.y + _aboveHead) / 0.93f;
            _beam.transform.position = new Vector3(bounds.center.x, bounds.min.y + height * 0.43f, bounds.center.z);
            _beam.transform.localScale = new Vector3(_width, height, 1f);
            _properties ??= new MaterialPropertyBlock();
            _properties.SetFloat(WorldStrength, weight * _worldStrength);
            _beam.SetPropertyBlock(_properties);
            _beam.enabled = true;
        }
    }
}
