using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Eden.Game
{
    /// <summary>참가자를 테이블 자리에 앉힙니다. 나는 항상 화면 아래 가운데에 앉고 나머지는 차례 순서대로 돌아앉습니다.</summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class SeatBoard : MonoBehaviour
    {
        public static SeatBoard Current { get; private set; }

        [Tooltip("아래 가운데부터 시계 방향")]
        [SerializeField] private SeatView[] _seats = Array.Empty<SeatView>();
        [SerializeField] private SeatTag _tagTemplate;

        // 중간에 나간 사람이 있어도 다른 사람의 자리는 옮기지 않습니다.
        private readonly Dictionary<uint, (SeatView Seat, SeatTag Tag)> _players = new();
        private GameFlowController _flow;
        private Camera _camera;
        private float _baseSize;
        private bool _opponentHealthVisible;

        private void Awake()
        {
            Current = this;
            _camera = Camera.main;
            if (_camera != null) _baseSize = _camera.orthographicSize;
            FitTable();
            _tagTemplate.gameObject.SetActive(false);
            foreach (var seat in _seats) seat.gameObject.SetActive(false);
        }

        private void Update()
        {
            if (!ReferenceEquals(_flow, GameFlowController.Instance)) BindFlow(GameFlowController.Instance);
            FitTable();
        }

        // CanvasScaler.Expand와 같은 비율로 월드 좌석과 테이블의 간격을 유지한다.
        private void FitTable()
        {
            if (_camera == null || !_camera.orthographic || _camera.aspect <= 0f) return;
            float size = _baseSize * Mathf.Max(1f, (16f / 9f) / _camera.aspect);
            if (!Mathf.Approximately(_camera.orthographicSize, size)) _camera.orthographicSize = size;
        }

        private void OnEnable() => BindFlow(GameFlowController.Instance);

        private void BindFlow(GameFlowController flow)
        {
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
            _flow = flow;
            if (_flow == null) return;
            _flow.StateChanged += OnStateChanged;
            Refresh(_flow.State, animate: false);
        }

        private void OnDisable()
        {
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        public SeatView Find(uint playerId) => _players.TryGetValue(playerId, out var entry) ? entry.Seat : null;

        internal bool ContainsHealth(Vector2 point, Camera camera)
        {
            foreach (var entry in _players.Values)
                if (entry.Tag.ContainsHealth(point, camera)) return true;
            return false;
        }

        public void SetOpponentHealthVisible(bool visible)
        {
            if (_opponentHealthVisible == visible) return;
            _opponentHealthVisible = visible;
            foreach (var entry in _players.Values) entry.Tag.SetHealthVisible(visible);
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if (changes != GameChange.Timer) Refresh(state, animate: true);
        }

        private void Refresh(GameState state, bool animate)
        {
            // 끝난 게임의 자리는 결과를 보는 동안 그대로 둡니다.
            if (!state.IsPlaying) return;
            if (_players.Count == 0) Seat(state);

            foreach (var (id, (seat, tag)) in _players)
            {
                bool present = state.PlayerIds.Contains(id);
                seat.gameObject.SetActive(present);
                tag.gameObject.SetActive(present);
                if (!present) continue;

                foreach (var member in state.Members)
                    if (member.PlayerId == id) seat.Show(new CharacterLook(member.HatId, member.FaceId, member.ColorId));
                seat.SetFainted(state.IsFainted(id), animate);
                tag.Show(state, id, _opponentHealthVisible);
            }
        }

        private void Seat(GameState state)
        {
            int count = Math.Min(state.PlayerIds.Count, _seats.Length);
            int first = state.LocalPlayerId is uint local ? Math.Max(0, state.PlayerIds.ToList().IndexOf(local)) : 0;
            for (int i = 0; i < count; i++)
            {
                uint id = state.PlayerIds[(first + i) % state.PlayerIds.Count];
                var seat = _seats[i * _seats.Length / count];
                var tag = Instantiate(_tagTemplate, _tagTemplate.transform.parent);
                tag.Follow(seat);
                _players.Add(id, (seat, tag));
            }
        }
    }
}
