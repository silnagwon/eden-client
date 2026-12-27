using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Eden.Game
{
    /// <summary>참가자를 테이블 자리에 앉힙니다. 나는 항상 화면 아래 가운데에 앉고 나머지는 차례 순서대로 돌아앉습니다.</summary>
    [DefaultExecutionOrder(-100)]
    [DisallowMultipleComponent]
    public sealed class SeatBoard : MonoBehaviour
    {
        public static SeatBoard Current { get; private set; }
        public uint? HoveredPlayerId { get; private set; }
        public event Action<uint?> HoveredPlayerChanged;

        [Tooltip("아래 가운데부터 시계 방향")]
        [SerializeField] private SeatView[] _seats = Array.Empty<SeatView>();
        [SerializeField] private SeatTag _tagTemplate;

        // 중간에 나간 사람이 있어도 다른 사람의 자리는 옮기지 않습니다.
        private readonly Dictionary<uint, (SeatView Seat, SeatTag Tag)> _players = new();
        // 기절은 확정됐지만 원인이 된 카드를 아직 보여 주지 않은 참가자
        private readonly HashSet<uint> _pendingFaints = new();
        private GameFlowController _flow;
        private Camera _camera;
        private float _baseSize;
        private bool _focused;
        private bool _opponentHealthVisible;
        private bool _hoverHealthEnabled;

        private void Awake()
        {
            Current = this;
            _camera = Camera.main;
            if (_camera != null) _baseSize = _camera.orthographicSize;
            FitTable();
            _tagTemplate.gameObject.SetActive(false);
            // 앞줄 레이어가 없는 이전 프로젝트 설정에서도 기본 플레이어 조명을 받게 한다.
            bool missingFrontLayer = SortingLayer.NameToID("TableFrontPlayers") == 0;
            foreach (var seat in _seats)
            {
                if (missingFrontLayer && !seat.TableSurface)
                    seat.GetComponent<SortingGroup>().sortingLayerName = "TablePlayers";
                seat.gameObject.SetActive(false);
            }
        }

        private void Update()
        {
            if (!ReferenceEquals(_flow, GameFlowController.Instance)) BindFlow(GameFlowController.Instance);
            FitTable();
        }

        private void LateUpdate()
        {
            var mouse = Mouse.current;
            var state = _flow != null ? _flow.State : null;
            SetHoveredPlayer(_focused && mouse != null && mouse.enabled &&
                state?.Phase is GamePhase.Morning or GamePhase.Night
                ? PlayerAt(mouse.position.ReadValue(), state) : null);
        }

        private void OnApplicationFocus(bool focused)
        {
            _focused = focused;
            if (!focused) SetHoveredPlayer(null);
        }

        private void SetHoveredPlayer(uint? playerId)
        {
            if (HoveredPlayerId == playerId) return;
            HoveredPlayerId = playerId;
            if (_hoverHealthEnabled) RefreshHealthVisibility();
            HoveredPlayerChanged?.Invoke(playerId);
        }

        // CanvasScaler.Expand와 같은 비율로 월드 좌석과 테이블의 간격을 유지한다.
        private void FitTable()
        {
            if (_camera == null || !_camera.orthographic || _camera.aspect <= 0f) return;
            float size = _baseSize * Mathf.Max(1f, (16f / 9f) / _camera.aspect);
            if (!Mathf.Approximately(_camera.orthographicSize, size)) _camera.orthographicSize = size;
        }

        private void OnEnable()
        {
            _focused = Application.isFocused;
            BindFlow(GameFlowController.Instance);
        }

        private void BindFlow(GameFlowController flow)
        {
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
            SetHoveredPlayer(null);
            _flow = flow;
            if (_flow == null) return;
            _flow.StateChanged += OnStateChanged;
            Refresh(_flow.State, animate: false);
        }

        private void OnDisable()
        {
            if (_flow != null) _flow.StateChanged -= OnStateChanged;
            SetHoveredPlayer(null);
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        /// <summary>카드 결과로 생긴 기절을 ShowFaint가 불릴 때까지 미룹니다. 카드 연출을 재생하는 쪽에서 켭니다.</summary>
        internal bool DefersFaints { get; set; }
        /// <summary>미뤄 둔 기절이 화면에 반영된 뒤에 알립니다.</summary>
        internal event Action FaintsShown;
        internal IReadOnlyCollection<uint> PendingFaints => _pendingFaints;
        internal bool IsFaintPending(uint playerId) => _pendingFaints.Contains(playerId);

        internal void ShowFaints(IEnumerable<uint> playerIds, bool animate)
        {
            bool shown = false;
            foreach (uint id in playerIds)
            {
                if (!_pendingFaints.Remove(id)) continue;
                shown = true;
                if (!_players.TryGetValue(id, out var entry)) continue;
                entry.Seat.SetFainted(true, animate);
                if (_flow != null) entry.Tag.Show(_flow.State, id, ShowHealth(id));
            }
            if (shown) FaintsShown?.Invoke();
        }

        /// <summary>연출이 중단되면 남은 기절을 바로 반영합니다.</summary>
        internal void SettleFaints() => ShowFaints(_pendingFaints.ToArray(), animate: false);

        public SeatView Find(uint playerId) => _players.TryGetValue(playerId, out var entry) ? entry.Seat : null;

        // 카드 규칙이나 체력 공개 조건을 적용하기 전에 맨 앞의 보이는 캐릭터를 고른다.
        internal uint? PlayerAt(Vector2 screenPoint, GameState state)
        {
            if (_camera == null || !_camera.pixelRect.Contains(screenPoint)) return null;
            var point = _camera.ScreenToWorldPoint(screenPoint);
            uint? hit = null;
            (int layer, int order, float front) best = default;
            for (int i = 0; i < state.PlayerIds.Count; i++)
            {
                uint id = state.PlayerIds[i];
                var seat = Find(id);
                if (seat == null || !seat.isActiveAndEnabled ||
                    !TargetMarker.ContainsCharacterPixel(point, seat.CharacterSprites, seat.TableSurface)) continue;
                var group = seat.GetComponent<SortingGroup>();
                var depth = (SortingLayer.GetLayerValueFromID(group.sortingLayerID), group.sortingOrder, -seat.Center.y);
                if (hit.HasValue && depth.CompareTo(best) <= 0) continue;
                hit = id;
                best = depth;
            }
            return hit;
        }

        internal bool ContainsHealth(Vector2 point, Camera camera)
        {
            foreach (var entry in _players.Values)
                if (entry.Tag.ContainsHealth(point, camera)) return true;
            return false;
        }

        internal void SetHealthVisibility(bool showOpponents, bool allowHover)
        {
            if (_opponentHealthVisible == showOpponents && _hoverHealthEnabled == allowHover) return;
            _opponentHealthVisible = showOpponents;
            _hoverHealthEnabled = allowHover;
            RefreshHealthVisibility();
        }

        private bool ShowHealth(uint id) =>
            (_hoverHealthEnabled && HoveredPlayerId == id) ||
            (_opponentHealthVisible && _flow != null && _flow.State.LocalPlayerId != id);

        private void RefreshHealthVisibility()
        {
            foreach (var (id, entry) in _players)
                if (entry.Tag != null) entry.Tag.SetHealthVisible(ShowHealth(id));
        }

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if ((changes & (GameChange.Round | GameChange.Restored)) != 0 || !state.IsRoundActive ||
                (HoveredPlayerId is uint id && !state.PlayerIds.Contains(id)))
                SetHoveredPlayer(null);
            TrackFaints(changes, state);
            if (changes != GameChange.Timer) Refresh(state, animate: (changes & GameChange.Restored) == 0);
        }

        private void TrackFaints(GameChange changes, GameState state)
        {
            const GameChange interrupt = GameChange.RoundResult | GameChange.Round | GameChange.GameStarted |
                GameChange.GameEnded | GameChange.ReturnedToRoom | GameChange.Disconnected | GameChange.Session |
                GameChange.Restored;
            if ((changes & interrupt) != 0)
            {
                SettleFaints();
                return;
            }
            if (!DefersFaints || (changes & (GameChange.MorningAttackResult | GameChange.NightCardResult)) == 0) return;
            foreach (var (id, entry) in _players)
                if (state.IsFainted(id) && !entry.Seat.IsFainted && state.PlayerIds.Contains(id)) _pendingFaints.Add(id);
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
                bool pending = _pendingFaints.Contains(id);
                if (!pending) seat.SetFainted(state.IsFainted(id), animate);
                tag.Show(state, id, ShowHealth(id), holdHealth: pending);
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
