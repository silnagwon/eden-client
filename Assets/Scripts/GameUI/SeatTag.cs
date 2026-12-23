using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>캐릭터 머리 위의 이름, 체력, 차례 표시입니다.</summary>
    public sealed class SeatTag : MonoBehaviour
    {
        private const int MaxHearts = 5;

        [SerializeField] private TMP_Text _name;
        [SerializeField] private Image[] _hearts;
        [SerializeField] private TMP_Text _extraHp;
        [SerializeField] private RectTransform _turnArrow;
        [Tooltip("마피아 동료거나 조사로 알아낸 직업")]
        [SerializeField] private TMP_Text _note;
        [SerializeField] private Color _nameColor = Color.white;
        [SerializeField] private Color _localColor = new(1f, 0.85f, 0.45f);
        [SerializeField] private Color _mafiaColor = new(0.86f, 0.2f, 0.17f);
        [SerializeField] private Color _innocentColor = new(0.55f, 0.8f, 0.6f);

        private SeatView _seat;
        private Vector2 _arrowRest;

        private void Awake() => _arrowRest = _turnArrow.anchoredPosition;

        public void Follow(SeatView seat) => _seat = seat;

        public void Show(GameState state, uint playerId)
        {
            bool local = state.LocalPlayerId == playerId;
            _name.text = state.NicknameOf(playerId);
            _name.color = local ? _localColor : _nameColor;
            _turnArrow.gameObject.SetActive(state.TurnPlayerId == playerId);

            bool known = state.TryGetHp(playerId, out uint hp);
            for (int i = 0; i < _hearts.Length; i++) _hearts[i].gameObject.SetActive(known && i < hp);
            _extraHp.text = known && hp > MaxHearts ? $"+{hp - MaxHearts}" : known && hp == 0 ? "기절" : string.Empty;
            _extraHp.gameObject.SetActive(_extraHp.text.Length > 0);
            ShowNote(state, playerId, local);
        }

        private void ShowNote(GameState state, uint playerId, bool local)
        {
            _note.text = string.Empty;
            if (!local && state.Job == PlayerJob.MAFIA)
                foreach (uint id in state.MafiaPlayerIds)
                    if (id == playerId) SetNote("마피아", _mafiaColor);
            foreach (var (id, isMafia) in state.PoliceResults)
                if (id == playerId) SetNote(isMafia ? "마피아" : "마피아 아님", isMafia ? _mafiaColor : _innocentColor);
        }

        private void SetNote(string text, Color color)
        {
            _note.text = text;
            _note.color = color;
        }

        private void LateUpdate()
        {
            var world = Camera.main;
            if (_seat == null || world == null) return;
            var canvas = GetComponentInParent<Canvas>().rootCanvas;
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform.parent,
                world.WorldToScreenPoint(_seat.TagPosition), canvas.worldCamera, out var point);
            transform.localPosition = point;
            _turnArrow.anchoredPosition = _arrowRest + Vector2.right * (Mathf.PingPong(Time.unscaledTime * 2f, 1f) > 0.5f ? 6f : 0f);
        }
    }
}
