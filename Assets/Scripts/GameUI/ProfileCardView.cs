using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>고정된 입력 영역 안에서 내 캐릭터와 비공개 정보를 번갈아 표시한다.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(RectTransform))]
    public sealed class ProfileCardView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        [Header("뒤집기")]
        [SerializeField] private RectTransform _flipVisual;
        [SerializeField, Min(0f)] private float _flipSeconds = 0.22f;
        [SerializeField] private GameObject _front;
        [SerializeField] private GameObject _back;

        [Header("앞면")]
        [SerializeField] private CharacterView _portrait;
        [SerializeField] private Image _highlight;

        [Header("뒷면")]
        [SerializeField] private TMP_Text _jobName;
        [SerializeField] private TMP_Text _jobDescription;
        [SerializeField] private TMP_Text _questText;
        [SerializeField] private GameObject _questCompleted;
        [SerializeField] private TMP_Text _questBonus;
        [SerializeField] private Color _ink = new(0.09f, 0.08f, 0.07f);
        [SerializeField] private Color _urgent = new(0.7f, 0.11f, 0.09f);

        private CharacterLook? _look;
        private bool _hovered;
        private bool _blocked;
        private bool _dragLocked;
        private float _progress;

        internal void Show(GameState state, PlayerRegistry players)
        {
            var look = LocalLook(state, players);
            if (!System.Nullable.Equals(_look, look))
            {
                _look = look;
                if (look.HasValue)
                {
                    _portrait.Show(look.Value);
                    FitHat(look.Value.HatId);
                }
            }
            _portrait.gameObject.SetActive(look.HasValue);
            _jobName.text = state?.Job is PlayerJob job ? GameText.Name(job) : "-";
            _jobName.color = state?.Job == PlayerJob.MAFIA ? _urgent : _ink;
            _jobDescription.text = state?.Job is PlayerJob own ? GameText.Describe(own) : string.Empty;
            _questText.text = state?.Quest is { } quest
                ? GameText.Describe(quest.Type, state.NicknameOf(quest.TargetPlayerId)) : "-";
            _questCompleted.SetActive(state?.IsQuestCompleted == true);
            _questBonus.text = state?.CompletedQuest is { } done ? $"+{done.BonusScore}점" : string.Empty;
        }

        // 중앙 정렬된 CharacterView의 기본 크기는 유지하되, 큰 모자까지 마스크 안에 넣는다.
        private void FitHat(uint hatId)
        {
            var portrait = (RectTransform)_portrait.transform;
            portrait.localScale = Vector3.one;
            if (!_portrait.Parts.TryGetHat(hatId, out var hat)) return;

            var mask = ((RectTransform)portrait.parent).rect;
            var offset = portrait.anchoredPosition;
            float halfWidth = Mathf.Max(0.5f - hat.Area.xMin, hat.Area.xMax - 0.5f) * portrait.rect.width;
            float top = (hat.Area.yMax - 0.5f) * portrait.rect.height;
            float scale = Mathf.Clamp01((mask.width * 0.5f - Mathf.Abs(offset.x) - 4f) / halfWidth);
            if (top > 0f) scale = Mathf.Min(scale, Mathf.Clamp01((mask.yMax - offset.y - 6f) / top));
            portrait.localScale = new Vector3(scale, scale, 1f);
        }

        private static CharacterLook? LocalLook(GameState state, PlayerRegistry players)
        {
            if (state?.LocalPlayerId is not uint id || !state.IsLocalParticipant) return null;
            if (players != null && players.TryGetLocalPlayer(out var local) &&
                local.PlayerId == id && local.Profile is { } profile)
                return new CharacterLook(profile.HatId, profile.FaceId, profile.ColorId);

            // PlayerStateSync가 아직 참가자를 만들지 않았을 때도 월드 좌석과 같은 정보를 쓴다.
            foreach (var member in state.Members)
                if (member.PlayerId == id)
                    return new CharacterLook(member.HatId, member.FaceId, member.ColorId);
            return null;
        }

        public bool ContainsScreenPoint(Vector2 screenPoint)
        {
            if (!isActiveAndEnabled) return false;
            var canvas = GetComponentInParent<Canvas>()?.rootCanvas;
            if (canvas == null) return false;
            var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            return RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform, screenPoint, camera);
        }

        public void OnPointerEnter(PointerEventData eventData) => _hovered = true;
        public void OnPointerExit(PointerEventData eventData) => _hovered = false;

        public void SetDragLocked(bool isLocked)
        {
            if (_dragLocked == isLocked) return;
            _dragLocked = isLocked;
            ResetFlip();
        }

        internal void SetBlocked(bool blocked)
        {
            if (_blocked == blocked) return;
            _blocked = blocked;
            ResetFlip();
        }

        public void SetHighlight(bool isHighlighted) => SetHighlightStrength(isHighlighted ? 1f : 0f);

        internal void SetHighlightStrength(float strength)
        {
            var color = _highlight.color;
            color.a = Mathf.Clamp01(strength);
            _highlight.color = color;
            bool visible = color.a > 0f;
            if (_highlight.gameObject.activeSelf != visible) _highlight.gameObject.SetActive(visible);
        }

        private void ResetFlip()
        {
            ApplyFlip(0f);
            _hovered = !_blocked && !_dragLocked && Mouse.current != null &&
                       ContainsScreenPoint(Mouse.current.position.ReadValue());
        }

        private void OnEnable() => ResetFlip();

        private void OnDisable()
        {
            _dragLocked = _hovered = false;
            ApplyFlip(0f);
        }

        private void Update()
        {
            float target = _hovered && !_blocked && !_dragLocked ? 1f : 0f;
            if (_progress == target) return;
            // 방향이 바뀌어도 하나의 진행률을 계속 사용한다.
            ApplyFlip(_flipSeconds <= 0f ? target :
                Mathf.MoveTowards(_progress, target, Time.unscaledDeltaTime / _flipSeconds));
        }

        private void ApplyFlip(float progress)
        {
            _progress = progress;
            bool back = progress >= 0.5f;
            if (_back.activeSelf != back)
            {
                (back ? _front : _back).SetActive(false);
                (back ? _back : _front).SetActive(true);
            }
            _flipVisual.localScale = new Vector3(Mathf.Abs(Mathf.Cos(Mathf.PI * progress)), 1f, 1f);
        }
    }
}
