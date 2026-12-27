using Eden.Network.Protocol;
using TMPro;
using UnityEngine;

namespace Eden.Game
{
    /// <summary>캐릭터 머리 위의 이름, 체력, 차례 표시입니다.</summary>
    public sealed class SeatTag : MonoBehaviour
    {
        [SerializeField] private RectTransform _turnStatus;
        [SerializeField] private TMP_Text _name;
        [SerializeField] private HealthView _health;
        [SerializeField] private RectTransform _turnArrow;
        [Tooltip("마피아 동료거나 조사로 알아낸 직업")]
        [SerializeField] private TMP_Text _note;
        [SerializeField] private Color _nameColor = Color.white;
        [SerializeField] private Color _localColor = new(1f, 0.85f, 0.45f);
        [SerializeField] private Color _mafiaColor = new(0.86f, 0.2f, 0.17f);
        [SerializeField] private Color _innocentColor = new(0.55f, 0.8f, 0.6f);

        private SeatView _seat;
        private Vector2 _arrowRest;
        private bool _local;

        private void Awake() => _arrowRest = _turnArrow.anchoredPosition;

        public void Follow(SeatView seat) => _seat = seat;

        public void SetHealthVisible(bool visible) => _health.SetVisible(visible);

        internal bool ContainsHealth(Vector2 point, Camera camera) => _health.isActiveAndEnabled &&
            RectTransformUtility.RectangleContainsScreenPoint((RectTransform)_health.transform, point, camera);

        /// <param name="holdHealth">기절을 보여 주기 전이면 체력 표시를 바꾸지 않습니다.</param>
        public void Show(GameState state, uint playerId, bool showHealth, bool holdHealth = false)
        {
            _local = state.LocalPlayerId == playerId;
            bool? mafia = KnownMafiaStatus(state, playerId);
            _name.text = state.NicknameOf(playerId);
            _name.color = mafia == true ? _mafiaColor : _local ? _localColor : _nameColor;
            _note.text = string.Empty;
            if (!_local && mafia is bool isMafia)
            {
                _note.text = isMafia ? "마피아" : "마피아 아님";
                _note.color = isMafia ? _mafiaColor : _innocentColor;
            }
            _turnArrow.gameObject.SetActive(state.TurnPlayerId == playerId);

            if (!holdHealth) _health.Show(state.TryGetHp(playerId, out uint hp) ? hp : null);
            SetHealthVisible(showHealth);
        }

        // 공개되지 않은 역할은 경찰이 확인한 비마피아(false)와 구분한다.
        private bool? KnownMafiaStatus(GameState state, uint playerId)
        {
            if (state.Job == PlayerJob.MAFIA)
            {
                if (_local) return true;
                foreach (uint id in state.MafiaPlayerIds)
                    if (id == playerId) return true;
            }
            if (state.Job == PlayerJob.POLICE)
                for (int i = state.PoliceResults.Count - 1; i >= 0; i--)
                    if (state.PoliceResults[i].PlayerId == playerId) return state.PoliceResults[i].IsMafia;
            return null;
        }

        private void LateUpdate()
        {
            var world = Camera.main;
            if (_seat == null || world == null) return;
            var canvas = GetComponentInParent<Canvas>().rootCanvas;
            var parent = (RectTransform)transform.parent;
            var rect = (RectTransform)transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent,
                world.WorldToScreenPoint(_seat.TagPosition), canvas.worldCamera, out var point);

            // 태그는 아래쪽 중앙을 기준으로 한다. 이름·메모·체력을 한 묶음으로 제한한다.
            var safe = GameHud.NormalizedSafeArea;
            var min = Rect.NormalizedToPoint(parent.rect, safe.min);
            var max = Rect.NormalizedToPoint(parent.rect, safe.max);
            const float gap = 8f;
            float half = rect.rect.width * 0.5f;
            point.x = Mathf.Clamp(point.x, min.x + half + gap, max.x - half - gap);
            if (_turnStatus != null)
            {
                var left = parent.InverseTransformPoint(_turnStatus.TransformPoint(_turnStatus.rect.min));
                var right = parent.InverseTransformPoint(_turnStatus.TransformPoint(_turnStatus.rect.max));
                if (point.x + half > left.x && point.x - half < right.x)
                    max.y = Mathf.Min(max.y, left.y);
            }
            point.y = Mathf.Clamp(point.y + gap, min.y + gap, max.y - rect.rect.height - gap);
            rect.localPosition = point;
            _turnArrow.anchoredPosition = _arrowRest + Vector2.right * (Mathf.PingPong(Time.unscaledTime * 2f, 1f) > 0.5f ? 6f : 0f);
        }
    }
}
