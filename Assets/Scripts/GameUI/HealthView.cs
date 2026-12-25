using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>서버에서 받은 체력을 프로필과 좌석에서 같은 방식으로 표시한다.</summary>
    [DisallowMultipleComponent]
    public sealed class HealthView : MonoBehaviour
    {
        [SerializeField] private Sprite _hpSprite;
        [SerializeField] private Image[] _slots;
        [SerializeField] private TMP_Text _extra;
        [SerializeField] private bool _showUnknown;

        public void Show(uint? hp)
        {
            uint count = _hpSprite != null ? (uint)_slots.Length : 0;
            uint value = hp.GetValueOrDefault();
            for (int i = 0; i < _slots.Length; i++)
            {
                var icon = _slots[i];
                icon.sprite = _hpSprite;
                icon.gameObject.SetActive(i < count && i < value);
            }

            _extra.text = hp switch
            {
                null => _showUnknown ? "-" : string.Empty,
                0 => "기절",
                _ when count == 0 => value.ToString(),
                _ when value > count => $"+{value - count}",
                _ => string.Empty
            };
            _extra.gameObject.SetActive(_extra.text.Length > 0);
        }

        public void SetVisible(bool visible)
        {
            if (gameObject.activeSelf != visible) gameObject.SetActive(visible);
        }
    }
}
