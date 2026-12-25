using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>손패 포인터 하나와 표시 전용 조준경을 관리한다. 제출은 수행하지 않는다.</summary>
    [DisallowMultipleComponent]
    public sealed class CardDropResolver : MonoBehaviour
    {
        [SerializeField] private Canvas _visual;
        [SerializeField] private Image _ghost;
        [SerializeField] private Vector2 _offset = new(164f, -32f);
        [SerializeField] private TMP_Text _label;
        [SerializeField] private TargetMarker _markerTemplate;
        [SerializeField] private Image _selfMarker;
        [SerializeField] private Color _available = new(0.42f, 1f, 0.76f, 0.5f);
        [SerializeField] private Color _focused = new(1f, 0.8f, 0.28f);
        [SerializeField] private Color _invalid = new(1f, 0.46f, 0.4f);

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
            _visual.gameObject.SetActive(true);
            Refresh();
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

        internal void CancelPlan(Card card)
        {
            if (!IsDragging && CanDrag(card) && GameFlowController.Instance.State.IsMyTurn)
                GameFlowController.Instance.Cards.RemoveSelection(card.CardInstanceId);
        }

        private void LateUpdate()
        {
            if (!IsDragging) return;
            if (!CanDrag(Source)) CancelDrag();
            else Refresh();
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
            if (_original != null) _original.alpha = _opacity;
            _original = null;
            if (_hand != null) _hand.SetDragPreview(null);
            if (_profile != null) _profile.SetDragLocked(false);
            if (_visual == null) return;
            _visual.gameObject.SetActive(false);
            _ghost.sprite = null;
            _selfMarker.gameObject.SetActive(false);
            foreach (var marker in _markers.Values)
                if (marker != null) marker.gameObject.SetActive(false);
        }

        private void Refresh()
        {
            var flow = GameFlowController.Instance;
            var state = flow.State;
            var camera = _visual.worldCamera;
            var root = (RectTransform)_visual.transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(root, _point, camera, out var point);
            uint? hit = Resolve(state, camera);
            Candidate = hit is uint id && flow.Cards.CanDropOn(Source.CardType, id) ? id : null;
            // 프로필의 피벗은 우하단이다. 고정된 카드 중앙을 기준으로 표시하고 옆에 Ghost 공간을 둔다.
            var profile = (RectTransform)_profile.transform;
            Vector2 center = root.InverseTransformPoint(profile.TransformPoint(profile.rect.center));
            _label.text = Candidate is uint target ? state.NicknameOf(target) : hit.HasValue ? "사용 불가" : "대상 선택";
            _label.color = Candidate.HasValue ? _focused : hit.HasValue ? _invalid : Color.white;

            foreach (var player in state.PlayerIds)
            {
                bool valid = flow.Cards.CanDropOn(Source.CardType, player);
                bool focused = Candidate == player;
                Color color = focused ? _focused : _available;
                if (state.LocalPlayerId == player)
                {
                    _selfMarker.gameObject.SetActive(valid);
                    if (!valid) continue;
                    _selfMarker.rectTransform.localPosition = center;
                    _selfMarker.color = color;
                    _selfMarker.rectTransform.localScale = Vector3.one * (focused ? 1.25f : 1f);
                    continue;
                }
                var seat = _board.Find(player);
                if (seat == null) continue;
                Marker(seat).ShowDrop(valid && seat.isActiveAndEnabled, focused, color);
            }
            PlaceGhost(root, point, hit.HasValue && hit == state.LocalPlayerId, center.x - profile.rect.width * 0.5f);
        }

        private void PlaceGhost(RectTransform root, Vector2 point, bool overProfile, float profileLeft)
        {
            var half = _ghost.rectTransform.rect.size * 0.5f;
            var bounds = root.rect;
            float margin = half.x + 16f;
            var pos = point + _offset;
            if (overProfile) pos.x = profileLeft - margin - 12f;
            else if (pos.x + margin > profileLeft) pos.x = point.x - _offset.x;

            // 12인 좌석에서 옆 얼굴을 가리면 탁자 안쪽의 빈 공간을 먼저 사용한다.
            bool Clear(Vector2 at)
            {
                foreach (var marker in _markers.Values)
                {
                    if (!marker.gameObject.activeSelf) continue;
                    Vector2 delta = (Vector2)root.InverseTransformPoint(marker.CrosshairPosition) - at;
                    if (Mathf.Abs(delta.x) < half.x + 56f && Mathf.Abs(delta.y + 20f) < half.y + 76f)
                        return false;
                }
                return true;
            }
            if (!overProfile && !Clear(pos))
            {
                var alternate = new Vector2(pos.x, point.y + (point.y < 0 ? 1 : -1) * (half.y + 98f));
                if (Clear(alternate)) pos = alternate;
                else pos.x = point.x * 2f - pos.x;
            }
            pos.x = Mathf.Clamp(pos.x, bounds.xMin + margin, bounds.xMax - margin);
            pos.y = Mathf.Clamp(pos.y, bounds.yMin + half.y + 44f, bounds.yMax - half.y);
            _ghost.rectTransform.localPosition = pos;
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

            // 가려진 뒷사람을 선택하지 않도록 카드 규칙을 적용하기 전에 가장 앞의 불투명 픽셀을 고른다.
            uint? hit = null;
            (int layer, int order, float front) best = default;
            foreach (uint id in state.PlayerIds)
            {
                var seat = _board.Find(id);
                if (seat == null || !seat.isActiveAndEnabled || !Marker(seat).IsRaycastLocationValid(_point, camera))
                    continue;
                var group = seat.GetComponent<SortingGroup>();
                var depth = (SortingLayer.GetLayerValueFromID(group.sortingLayerID), group.sortingOrder, -seat.Center.y);
                if (hit.HasValue && depth.CompareTo(best) <= 0) continue;
                hit = id;
                best = depth;
            }
            return hit == state.LocalPlayerId ? null : hit;
        }
    }
}
