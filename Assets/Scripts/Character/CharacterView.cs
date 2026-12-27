using UnityEngine;
using UnityEngine.UI;

namespace Eden
{
    /// <summary>몸, 얼굴, 모자, 목도리를 겹쳐 캐릭터 한 명을 표시합니다.</summary>
    public sealed class CharacterView : MonoBehaviour
    {
        [SerializeField] private CharacterParts _parts;
        [SerializeField] private Image _body;
        [SerializeField] private Image _face;
        [SerializeField] private Image _hat;
        [SerializeField] private Image _scarf;

        public CharacterParts Parts => _parts;

        public void Show(CharacterLook look) => Show(look, null);

        internal void Show(CharacterLook look, Color? fallbackScarfColor)
        {
            Set(_body, true, _parts.Body);
            Set(_face, _parts.TryGetFace(look.FaceId, out var face), face);
            Set(_hat, _parts.TryGetHat(look.HatId, out var hat), hat);
            bool hasColor = _parts.TryGetColor(look.ColorId, out var color);
            Set(_scarf, hasColor || fallbackScarfColor.HasValue, _parts.Scarf);
            _scarf.color = hasColor ? color : fallbackScarfColor.GetValueOrDefault();
        }

        private static void Set(Image image, bool visible, CharacterParts.Part part)
        {
            image.enabled = visible;
            if (!visible) return;
            image.sprite = part.Sprite;
            var rect = image.rectTransform;
            rect.anchorMin = part.Area.min;
            rect.anchorMax = part.Area.max;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
