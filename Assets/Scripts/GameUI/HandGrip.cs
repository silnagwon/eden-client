using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>카드를 고르면 손이 올라와 집고, 고른 동안 카드 모서리를 쥐고 있습니다.</summary>
    [DefaultExecutionOrder(100)]
    public sealed class HandGrip : MonoBehaviour
    {
        [SerializeField] private PlayerHandView _hand;
        [Tooltip("집으러 가는 손. 기준점은 손가락 끝입니다.")]
        [SerializeField] private Image _pinch;
        [Tooltip("카드를 쥔 손. 기준점은 엄지와 검지 사이의 카드 모서리입니다.")]
        [SerializeField] private Image _hold;
        [Tooltip("카드 왼쪽 아래 모서리 기준으로 쥐는 위치")]
        [SerializeField] private Vector2 _gripOffset = new(10f, 10f);
        [SerializeField] private float _reach = 520f;
        [SerializeField, Min(0.01f)] private float _reachSeconds = 0.14f;
        [SerializeField, Min(0.01f)] private float _leaveSeconds = 0.16f;

        // 고른 순서대로 쌓아, 마지막 카드를 내려놓으면 그 전에 고른 카드를 다시 쥡니다.
        private readonly List<RectTransform> _lifted = new();
        private RectTransform _card;
        private float _reached;
        private Vector3 _lastGrip;
        private Quaternion _lastTilt = Quaternion.identity;

        private void OnEnable() => Render();

        private void LateUpdate()
        {
            if (_hand.Drops != null && _hand.Drops.IsDragging)
            {
                _pinch.enabled = _hold.enabled = false;
                return;
            }
            _lifted.RemoveAll(card => card == null || !_hand.IsLifted(card));
            foreach (var card in _hand.LayoutCards)
                if (card != null && _hand.IsLifted(card) && !_lifted.Contains(card)) _lifted.Add(card);

            var next = _lifted.Count > 0 ? _lifted[^1] : null;
            if (next != null && next != _card) _reached = 0f;
            if (next != null) _card = next;

            bool holding = next != null;
            _reached = Mathf.MoveTowards(_reached, holding ? 1f : 0f,
                Time.unscaledDeltaTime / (holding ? _reachSeconds : _leaveSeconds));
            if (holding)
            {
                _lastGrip = _card.TransformPoint(_card.rect.min + _gripOffset);
                _lastTilt = _card.rotation;
            }
            Render(holding);
        }

        private void Render(bool holding = false)
        {
            bool gripped = _reached >= 1f && holding;
            _hold.enabled = gripped || (!holding && _reached > 0f);
            _pinch.enabled = holding && !gripped;
            if (!_hold.enabled && !_pinch.enabled) return;

            // 카드들이 다시 정렬되어도 손이 항상 맨 앞에 보이게 합니다.
            transform.SetAsLastSibling();
            var hand = _hold.enabled ? _hold.rectTransform : _pinch.rectTransform;
            hand.position = _lastGrip;
            hand.rotation = _lastTilt;
            hand.anchoredPosition += new Vector2(-0.35f, -1f) * (_reach * (1f - Mathf.SmoothStep(0f, 1f, _reached)));
        }
    }
}
