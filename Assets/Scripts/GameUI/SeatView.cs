using System.Collections;
using UnityEngine;

namespace Eden.Game
{
    /// <summary>테이블에 앉은 캐릭터 한 명입니다. 꾸미기 그림은 방 화면과 같은 연결표를 씁니다.</summary>
    [DisallowMultipleComponent]
    public sealed class SeatView : MonoBehaviour
    {
        [SerializeField] private CharacterParts _parts;
        [Tooltip("움직이는 그림 전체의 부모. 기준점은 바닥입니다.")]
        [SerializeField] private Transform _figure;
        [SerializeField] private SpriteRenderer _body;
        [SerializeField] private SpriteRenderer _scarf;
        [SerializeField] private SpriteRenderer _face;
        [Tooltip("꾸민 얼굴 뒤로 말의 원래 눈이 비치지 않게 가리는 흰 조각")]
        [SerializeField] private SpriteRenderer _eyeCover;
        [SerializeField] private SpriteRenderer _hat;
        [SerializeField] private Transform _tagAnchor;
        [Tooltip("캐릭터를 가리는 중앙 상판입니다. 바깥 테두리는 포함하지 않습니다.")]
        [SerializeField] private SpriteRenderer _tableSurface;
        [SerializeField] private float _faintAngle = 78f;
        [SerializeField] private Color _faintColor = new(0.55f, 0.55f, 0.6f);

        private Color _scarfColor = Color.white;
        private SpriteRenderer[] _characterSprites;
        private bool _fainted;
        private Coroutine _motion;

        // 테이블 바깥쪽으로 쓰러집니다.
        private float FaintAngle => transform.position.x > 0f ? -_faintAngle : _faintAngle;
        public Vector3 TagPosition
        {
            get
            {
                var position = _tagAnchor.position;
                if (!_fainted && _hat.gameObject.activeSelf)
                    position.y = Mathf.Max(position.y, _hat.bounds.max.y);
                return position;
            }
        }
        internal SpriteRenderer TableSurface => _tableSurface;
        internal SpriteRenderer[] CharacterSprites => _characterSprites ??= GetComponentsInChildren<SpriteRenderer>(true);
        public Vector3 Center => _body.bounds.center;
        internal Bounds SpotlightBounds
        {
            get
            {
                var bounds = _body.bounds;
                if (_hat.gameObject.activeSelf)
                    bounds.Encapsulate(new Vector3(bounds.center.x, _hat.bounds.max.y, bounds.center.z));
                return bounds;
            }
        }

        public void Show(CharacterLook look)
        {
            Set(_face, _parts.TryGetFace(look.FaceId, out var face), face);
            _eyeCover.gameObject.SetActive(_face.gameObject.activeSelf);
            Set(_hat, _parts.TryGetHat(look.HatId, out var hat), hat);
            // 0은 아직 정하지 않은 색입니다.
            _scarfColor = _parts.TryGetColor(look.ColorId, out var color) ? color : Color.gray;
            ApplyColor();
        }

        private static void Set(SpriteRenderer view, bool visible, CharacterParts.Part part)
        {
            view.gameObject.SetActive(visible);
            if (!visible) return;
            view.sprite = part.Sprite;
            Vector2 size = part.Sprite.bounds.size;
            view.transform.localScale = new Vector3(part.Area.width / size.x, part.Area.height / size.y, 1f);
            Vector2 pivot = part.Sprite.bounds.center;
            view.transform.localPosition = part.Area.center - Vector2.Scale(pivot, view.transform.localScale);
        }

        /// <param name="animate">false면 연출 없이 바로 바꿉니다.</param>
        public void SetFainted(bool fainted, bool animate)
        {
            if (_fainted == fainted) return;
            _fainted = fainted;
            ApplyColor();
            Play(Fall(fainted ? FaintAngle : 0f, animate ? 0.45f : 0f));
        }

        private void ApplyColor()
        {
            var shade = _fainted ? _faintColor : Color.white;
            _body.color = _face.color = _eyeCover.color = _hat.color = shade;
            _scarf.color = _scarfColor * shade;
        }

        /// <summary>맞았을 때 좌우로 흔듭니다.</summary>
        public void Shake() { if (!_fainted) Play(Move(0.4f, t => new Vector3(Mathf.Sin(t * 40f) * 0.12f * (1f - t), 0f))); }

        /// <summary>제자리에서 한 번 뜁니다.</summary>
        public void Hop() { if (!_fainted) Play(Move(0.35f, t => new Vector3(0f, Mathf.Sin(t * Mathf.PI) * 0.35f))); }

        private void Play(IEnumerator motion)
        {
            if (_motion != null) StopCoroutine(_motion);
            _figure.localPosition = Vector3.zero;
            if (isActiveAndEnabled) _motion = StartCoroutine(motion);
        }

        private IEnumerator Move(float seconds, System.Func<float, Vector3> offset)
        {
            SetTilt(0f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
            {
                _figure.localPosition = offset(t);
                yield return null;
            }
            _figure.localPosition = Vector3.zero;
        }

        private IEnumerator Fall(float angle, float seconds)
        {
            float from = Mathf.DeltaAngle(0f, _figure.localEulerAngles.z);
            for (float t = 0f; seconds > 0f && t < 1f; t += Time.deltaTime / seconds)
            {
                SetTilt(Mathf.Lerp(from, angle, t * t));
                yield return null;
            }
            SetTilt(angle);
        }

        // 가장자리 좌석에서도 쓰러진 캐릭터가 채팅이나 행동 버튼을 덮지 않도록
        // 몸의 중심을 고정하고 기울어진 정도에 맞춰 좌석 폭 안으로 줄인다.
        private void SetTilt(float angle)
        {
            float scale = Mathf.Lerp(1f, 0.58f, Mathf.InverseLerp(0f, _faintAngle, Mathf.Abs(angle)));
            var center = _body.transform.localPosition;
            _figure.localRotation = Quaternion.Euler(0f, 0f, angle);
            _figure.localScale = Vector3.one * scale;
            _figure.localPosition = center - _figure.localRotation * (center * scale);
        }

        private void OnDisable()
        {
            _motion = null;
            SetTilt(_fainted ? FaintAngle : 0f);
        }
    }
}
