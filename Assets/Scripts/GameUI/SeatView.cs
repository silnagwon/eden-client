using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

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
        [Header("기절")]
        [Tooltip("불이 나간 캐릭터의 색")]
        [SerializeField] private Color _unlitColor = new(0.13f, 0.12f, 0.17f);
        [Tooltip("고개를 떨군 만큼 얼굴이 내려가는 거리. 캐릭터 그림 전체가 1입니다.")]
        [SerializeField, Range(0f, 0.2f)] private float _bowDrop = 0.05f;
        [SerializeField, Range(0f, 30f)] private float _bowHatAngle = 9f;

        private Color _scarfColor = Color.white;
        private SpriteRenderer[] _characterSprites;
        private bool _fainted;
        private Coroutine _motion;
        private float _light = 1f;
        private float _bow;
        private Vector3 _faceRest;
        private Vector3 _hatRest;
        private Color? _silhouette;
        private Material _litMaterial;
        private (int Layer, int Order) _sorting;

        // 전구가 나가듯 꺼졌다가 한 번 켜지고 다시 꺼집니다.
        private const float DarkSeconds = 0.08f;
        private const float RelightSeconds = 0.09f;
        private const float BowSeconds = 0.13f;
        internal const float BlackoutSeconds = DarkSeconds + RelightSeconds + BowSeconds;
        private const float WakeSeconds = 0.3f;
        // 머리 그림에서 모자가 기울어지는 중심
        private static readonly Vector3 HeadCenter = new(0.5f, 0.6f);

        internal bool IsFainted => _fainted;
        public Vector3 TagPosition
        {
            get
            {
                var position = _tagAnchor.position;
                if (_hat.gameObject.activeSelf)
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
            _faceRest = _face.transform.localPosition;
            _hatRest = _hat.transform.localPosition;
            ApplyColor();
            ApplyBow();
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
            SetSilhouette(null);
            if (animate && isActiveAndEnabled) Play(fainted ? Blackout() : Wake());
            else Rest();
        }

        /// <summary>정지 컷에서 캐릭터를 화면 맨 앞의 단색 그림자로 바꿉니다. null이면 되돌립니다.</summary>
        internal void SetSilhouette(Material flat, Color ink = default, int order = 0)
        {
            if (_silhouette.HasValue == (flat != null)) return;
            var group = GetComponent<SortingGroup>();
            if (flat != null)
            {
                Rest();
                _litMaterial = _body.sharedMaterial;
                _sorting = (group.sortingLayerID, group.sortingOrder);
                group.sortingLayerID = 0;
                group.sortingOrder += order;
                _silhouette = ink;
            }
            else
            {
                (group.sortingLayerID, group.sortingOrder) = _sorting;
                _silhouette = null;
            }
            _body.sharedMaterial = _scarf.sharedMaterial = _face.sharedMaterial =
                _eyeCover.sharedMaterial = _hat.sharedMaterial = flat != null ? flat : _litMaterial;
            ApplyColor();
        }

        private void ApplyColor()
        {
            if (_silhouette is { } ink)
            {
                _body.color = _scarf.color = _face.color = _eyeCover.color = _hat.color = ink;
                return;
            }
            var shade = Color.Lerp(_unlitColor, Color.white, _light);
            _body.color = _face.color = _eyeCover.color = _hat.color = shade;
            _scarf.color = _scarfColor * shade;
        }

        // 말은 몸과 머리가 한 그림이라 얼굴과 모자만 내려 고개를 떨군 것처럼 보이게 합니다.
        private void ApplyBow()
        {
            var tilt = Quaternion.Euler(0f, 0f, -_bowHatAngle * _bow);
            var drop = Vector3.down * (_bowDrop * _bow);
            _face.transform.localPosition = _faceRest + drop;
            _hat.transform.localPosition = HeadCenter + tilt * (_hatRest - HeadCenter) + drop * 0.5f;
            _hat.transform.localRotation = tilt;
        }

        private void SetLight(float light)
        {
            _light = light;
            ApplyColor();
        }

        private void SetBow(float bow)
        {
            _bow = bow;
            ApplyBow();
        }

        // 재생 중인 동작을 멈추고 현재 상태의 마지막 모습으로 바로 맞춥니다.
        private void Rest()
        {
            if (_motion != null) StopCoroutine(_motion);
            _motion = null;
            _figure.localPosition = Vector3.zero;
            SetLight(_fainted ? 0f : 1f);
            SetBow(_fainted ? 1f : 0f);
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
            // 일어나는 중이었다면 바로 끝낸다.
            SetLight(1f);
            SetBow(0f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / seconds)
            {
                _figure.localPosition = offset(t);
                yield return null;
            }
            _figure.localPosition = Vector3.zero;
        }

        private IEnumerator Blackout()
        {
            SetLight(0f);
            yield return new WaitForSeconds(DarkSeconds);
            SetLight(1f);
            yield return new WaitForSeconds(RelightSeconds);
            SetLight(0f);
            for (float t = 0f; t < 1f; t += Time.deltaTime / BowSeconds)
            {
                SetBow(1f - (1f - t) * (1f - t));
                yield return null;
            }
            SetBow(1f);
        }

        private IEnumerator Wake()
        {
            for (float t = 0f; t < 1f; t += Time.deltaTime / WakeSeconds)
            {
                SetLight(t);
                SetBow(1f - t);
                yield return null;
            }
            SetLight(1f);
            SetBow(0f);
        }

        private void OnDisable()
        {
            SetSilhouette(null);
            Rest();
        }
    }
}
