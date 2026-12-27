using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>손패 포인터 하나와 표시 전용 조준경을 관리한다. 제출은 수행하지 않는다.</summary>
    [DisallowMultipleComponent]
    public sealed class CardDropResolver : MonoBehaviour
    {
        [SerializeField] private Canvas _visual;
        [SerializeField] private Image _ghost;
        [SerializeField] private Vector2 _offset = new(0f, -32f);
        [SerializeField] private TMP_Text _label;
        [SerializeField] private TargetMarker _markerTemplate;
        [SerializeField] private Image _selfMarker;
        [SerializeField] private Color _available = new(0.42f, 1f, 0.76f, 0.5f);
        [SerializeField] private Color _focused = new(1f, 0.8f, 0.28f);
        [SerializeField] private Color _invalid = new(1f, 0.46f, 0.4f);

        [Header("드래그 조준경 확대")]
        [SerializeField, Min(0f)] private float _targetRadius = 150f;
        [SerializeField, Min(1f)] private float _targetScale = 1.3f;
        [SerializeField, Min(0f)] private float _targetScaleDuration = 0.15f;
        [Tooltip("현재 조준경보다 이 거리만큼 더 가까워지면 확대 대상을 바꾼다. 기준 해상도 픽셀 단위.")]
        [SerializeField, Min(0f)] private float _targetSwitchMargin = 10f;

        [Header("드래그 카드 투명도")]
        [SerializeField, Range(0f, 1f)] private float _normalAlpha = 0.94f;
        [SerializeField, Range(0f, 1f)] private float _overlapAlpha = 0.45f;
        [SerializeField, Min(0f)] private float _fadeOutDuration = 0.15f;
        [SerializeField, Min(0f)] private float _fadeInDuration = 0.15f;
        [SerializeField, Min(0f)] private float _overlapExitPadding = 4f;
        [SerializeField, Min(0f)] private float _overlapExitDelay = 0.05f;

        private GameHud _hud;
        private PlayerHandView _hand;
        private ProfileCardView _profile;
        private SeatBoard _board;
        private readonly Dictionary<SeatView, TargetMarker> _markers = new();
        private readonly List<RaycastResult> _hits = new();
        private PointerEventData _probe;
        private CanvasGroup _original;
        private float _opacity;
        private int _pointerId;
        private Vector2 _point;
        private readonly Vector3[] _worldCorners = new Vector3[4];
        private bool _isOverlapping;
        private float _overlapExitElapsed;
        private RectTransform _nearestTarget;
        private RectTransform _scaledTarget;
        private float _scaleProgress;

        public bool IsDragging => !ReferenceEquals(Source, null);
        internal Card Source { get; private set; }
        public Vector2 StartPoint { get; private set; }
        public uint? Candidate { get; private set; }

        internal void Bind(GameHud hud, PlayerHandView hand, ProfileCardView profile, SeatBoard board)
        {
            _hud = hud;
            _hand = hand;
            _profile = profile;
            _board = board;
            if (hand != null) hand.Drops = this;
            _visual.gameObject.SetActive(false);
        }

        private bool CanDrag(Card card) => isActiveAndEnabled && card != null &&
            _hud != null && _hud.CanDragCard && _hand != null && _hand.AcceptsDrag(card) &&
            _profile != null && _profile.isActiveAndEnabled && _board != null && _board.isActiveAndEnabled &&
            GameFlowController.Instance.Cards.CanDrag(card);

        internal bool Begin(Card card, PointerEventData pointer)
        {
            if (IsDragging || !CanDrag(card) || !card.TryGetComponent<CardView>(out var view)) return false;
            Source = card;
            _pointerId = pointer.pointerId;
            StartPoint = pointer.pressPosition;
            _point = pointer.position;
            if (!card.TryGetComponent(out _original)) _original = card.gameObject.AddComponent<CanvasGroup>();
            _opacity = _original.alpha;
            _original.alpha *= 0.36f;
            _hand.SetDragPreview(card);
            _profile.SetDragLocked(true);
            _ghost.sprite = view.FaceSprite;
            ResetGhostOpacity();
            _visual.gameObject.SetActive(true);
            Refresh(0f);
            return true;
        }

        private bool Owns(Card card, PointerEventData pointer) => IsDragging && Source == card &&
            _pointerId == pointer.pointerId && pointer.button == PointerEventData.InputButton.Left;

        internal void Move(Card card, PointerEventData pointer)
        {
            if (Owns(card, pointer)) _point = pointer.position;
        }

        internal void End(Card card, PointerEventData pointer)
        {
            if (!Owns(card, pointer)) return;
            pointer.eligibleForClick = false;
            uint? target = null;
            try
            {
                // 마지막 이동과 버튼 해제 사이에 좌석, UI, 손패가 바뀔 수 있다.
                _point = pointer.position;
                if (CanDrag(card)) target = Resolve(GameFlowController.Instance.State, _visual.worldCamera);
            }
            finally { CancelDrag(); }

            if (target is uint id && CanDrag(card)) _hud.ApplyDrop(card, id);
        }

        private void LateUpdate()
        {
            if (!IsDragging) return;
            if (!CanDrag(Source)) CancelDrag();
            else Refresh(Time.unscaledDeltaTime);
        }

        private void OnDisable() => CancelDrag();
        private void OnApplicationFocus(bool focused) { if (!focused) CancelDrag(); }
        private void OnApplicationPause(bool paused) { if (paused) CancelDrag(); }

        public void CancelDrag()
        {
            if (!IsDragging) return;
            Source = null;
            Candidate = null;
            _pointerId = 0;
            StartPoint = _point = default;
            _hits.Clear();
            _nearestTarget = null;
            ResetTargetScale();
            if (_original != null) _original.alpha = _opacity;
            _original = null;
            if (_hand != null) _hand.SetDragPreview(null);
            if (_profile != null) _profile.SetDragLocked(false);
            ResetGhostOpacity();
            if (_visual == null) return;
            _visual.gameObject.SetActive(false);
            _ghost.sprite = null;
            _selfMarker.gameObject.SetActive(false);
            foreach (var marker in _markers.Values)
                if (marker != null) marker.gameObject.SetActive(false);
        }

        private void Refresh(float deltaTime)
        {
            var camera = _visual.worldCamera;
            var root = (RectTransform)_visual.transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, _point, camera, out var point);
            PlaceGhost(root, point);
            RefreshTargets(root, camera, deltaTime);
            UpdateGhostAlpha(IsGhostOverlapping(camera), deltaTime);
        }

        private void PlaceGhost(RectTransform root, Vector2 point)
        {
            var half = _ghost.rectTransform.rect.size * 0.5f;
            var bounds = root.rect;
            float margin = half.x + 16f;
            var pos = point + _offset;
            pos.x = Mathf.Clamp(pos.x, bounds.xMin + margin, bounds.xMax - margin);
            pos.y = Mathf.Clamp(pos.y, bounds.yMin + half.y + 44f, bounds.yMax - half.y);
            _ghost.rectTransform.localPosition = pos;
        }

        private void RefreshTargets(RectTransform root, Camera camera, float deltaTime)
        {
            var flow = GameFlowController.Instance;
            var state = flow.State;
            uint? hit = Resolve(state, camera);
            Candidate = hit is uint id && flow.Cards.CanDropOn(Source.CardType, id) ? id : null;

            // 프로필의 피벗은 우하단이므로 카드 중앙에 자기 조준경을 표시한다.
            Vector2 center = LocalCenter(root, (RectTransform)_profile.transform);
            _label.text = Candidate is uint target ? state.NicknameOf(target) : hit.HasValue ? "사용 불가" : "대상 선택";
            _label.color = Candidate.HasValue ? _focused : hit.HasValue ? _invalid : Color.white;

            // 실제 드롭 판정과 별개로, Clamp가 적용된 카드와 조준경의 중심을 같은 Canvas 단위로 비교한다.
            Vector2 ghostCenter = LocalCenter(root, _ghost.rectTransform);
            RectTransform nearest = null;
            float nearestDistance = float.PositiveInfinity;
            float previousDistance = float.PositiveInfinity;
            for (int i = 0; i < state.PlayerIds.Count; i++)
            {
                uint player = state.PlayerIds[i];
                bool valid = flow.Cards.CanDropOn(Source.CardType, player);
                bool focused = Candidate == player;
                Color color = focused ? _focused : _available;
                RectTransform targetRect;
                if (state.LocalPlayerId == player)
                {
                    _selfMarker.gameObject.SetActive(valid);
                    if (!valid) continue;
                    targetRect = _selfMarker.rectTransform;
                    targetRect.localPosition = center;
                    _selfMarker.color = color;
                }
                else
                {
                    var seat = _board.Find(player);
                    if (seat == null) continue;
                    targetRect = Marker(seat).ShowDrop(valid && seat.isActiveAndEnabled, focused, color);
                    if (targetRect == null) continue;
                }

                float distance = Vector2.Distance(ghostCenter, LocalCenter(root, targetRect));
                if (distance > _targetRadius) continue;
                if (targetRect == _nearestTarget) previousDistance = distance;
                if (distance >= nearestDistance) continue;
                nearestDistance = distance;
                nearest = targetRect;
            }

            // 이전 대상이 범위 안에 있는 동안만 경계에서의 잦은 교체를 막는다.
            if (float.IsPositiveInfinity(previousDistance) || nearestDistance + _targetSwitchMargin <= previousDistance)
                _nearestTarget = nearest;
            UpdateTargetScale(deltaTime);
        }

        private static Vector2 LocalCenter(RectTransform root, RectTransform rect) =>
            root.InverseTransformPoint(rect.TransformPoint(rect.rect.center));

        private void ResetTargetScale()
        {
            if (_scaledTarget != null) _scaledTarget.localScale = Vector3.one;
            _scaledTarget = null;
            _scaleProgress = 0f;
        }

        private void UpdateTargetScale(float deltaTime)
        {
            float step = _targetScaleDuration > 0f ? deltaTime / _targetScaleDuration : 1f;
            // 두 조준경이 동시에 커지지 않도록 이전 조준경을 먼저 복구한다.
            if (_scaledTarget != _nearestTarget)
            {
                if (_scaledTarget != null && _scaledTarget.gameObject.activeInHierarchy && _targetScaleDuration > 0f)
                {
                    if (step < _scaleProgress)
                    {
                        _scaleProgress -= step;
                        _scaledTarget.localScale = Vector3.one * Mathf.Lerp(1f, _targetScale, _scaleProgress);
                        return;
                    }
                    step -= _scaleProgress;
                }
                ResetTargetScale();
                _scaledTarget = _nearestTarget;
            }
            if (_scaledTarget == null || _scaleProgress >= 1f) return;
            _scaleProgress = Mathf.Min(1f, _scaleProgress + step);
            _scaledTarget.localScale = Vector3.one * Mathf.Lerp(1f, _targetScale, _scaleProgress);
        }

        private Rect GetScreenRect(RectTransform rect, Camera camera)
        {
            rect.GetWorldCorners(_worldCorners);
            var min = RectTransformUtility.WorldToScreenPoint(camera, _worldCorners[0]);
            var max = min;
            for (int i = 1; i < _worldCorners.Length; i++)
            {
                var corner = RectTransformUtility.WorldToScreenPoint(camera, _worldCorners[i]);
                min = Vector2.Min(min, corner);
                max = Vector2.Max(max, corner);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private bool IsGhostOverlapping(Camera camera)
        {
            var ghost = GetScreenRect(_ghost.rectTransform, camera);
            // 진입은 실제 카드 크기로, 이탈은 여유 범위를 포함해 검사한다.
            if (_isOverlapping)
            {
                var padding = Vector2.one * (_overlapExitPadding * _visual.scaleFactor);
                ghost.min -= padding;
                ghost.max += padding;
            }

            if (ghost.Overlaps(GetScreenRect((RectTransform)_profile.transform, camera))) return true;

            var world = Camera.main;
            var players = GameFlowController.Instance.State.PlayerIds;
            for (int i = 0; i < players.Count; i++)
            {
                var seat = _board.Find(players[i]);
                if (seat == null || !seat.isActiveAndEnabled) continue;
                if (Marker(seat).TryGetCharacterScreenRect(world, out var character) && ghost.Overlaps(character))
                    return true;
            }
            return false;
        }

        private void UpdateGhostAlpha(bool overlaps, float deltaTime)
        {
            // 인접한 두 좌석 사이를 잠시 지나는 동안 현재 알파를 유지한다.
            if (_isOverlapping && !overlaps)
            {
                _overlapExitElapsed += deltaTime;
                if (_overlapExitElapsed < _overlapExitDelay) return;
                deltaTime = _overlapExitElapsed - _overlapExitDelay;
            }
            _overlapExitElapsed = 0f;
            _isOverlapping = overlaps;

            float target = overlaps ? _overlapAlpha : _normalAlpha;
            float duration = overlaps ? _fadeOutDuration : _fadeInDuration;
            var color = _ghost.color;
            if (color.a == target) return;
            color.a = duration <= 0f ? target : Mathf.MoveTowards(color.a, target,
                Mathf.Abs(_normalAlpha - _overlapAlpha) * deltaTime / duration);
            _ghost.color = color;
        }

        private void ResetGhostOpacity()
        {
            _isOverlapping = false;
            _overlapExitElapsed = 0f;
            if (_ghost == null) return;
            var color = _ghost.color;
            color.a = _normalAlpha;
            _ghost.color = color;
        }

        private TargetMarker Marker(SeatView seat)
        {
            if (_markers.TryGetValue(seat, out var marker)) return marker;
            marker = Instantiate(_markerTemplate, _markerTemplate.transform.parent);
            marker.BindCharacter(seat);
            _markers.Add(seat, marker);
            return marker;
        }

        private uint? Resolve(GameState state, Camera camera)
        {
            var events = EventSystem.current;
            if (camera == null || !camera.pixelRect.Contains(_point) || events == null) return null;
            _probe ??= new PointerEventData(events);
            _probe.position = _point;
            events.RaycastAll(_probe, _hits);
            if (_hits.Count > 0 && !_hits[0].gameObject.transform.IsChildOf(_profile.transform)) return null;
            if (_hud.CoversDropPoint(_point, camera)) return null;
            if (_profile.ContainsScreenPoint(_point)) return state.LocalPlayerId;

            uint? hit = _board.PlayerAt(_point, state);
            return hit == state.LocalPlayerId ? null : hit;
        }
    }
}
