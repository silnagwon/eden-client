using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Eden.Game
{
    // Sprite-Lit-Default는 SpriteRenderer.color와 머티리얼의 _Color를 곱한다.
    // 캐릭터의 원본 색과 알파는 커스터마이징 쪽에서 계속 소유한다.
    internal sealed class PlayerVisualTint
    {
        private static readonly int TintId = Shader.PropertyToID("_Color");
        private readonly int _layer = SortingLayer.NameToID("TablePlayers");
        private readonly Scene _scene;
        private readonly List<GameObject> _roots = new();
        private readonly List<SpriteRenderer> _sprites = new();
        private readonly MaterialPropertyBlock _block = new();
        private readonly Dictionary<SpriteRenderer, (Color source, Color applied, bool owned)> _tints = new();
        private readonly List<SpriteRenderer> _removed = new();
        private float _brightness = 1f;

        public PlayerVisualTint(Scene scene) => _scene = scene;

        public void SetBrightness(float multiplier)
        {
            _brightness = Mathf.Clamp01(multiplier);
            if (_brightness == 1f) Restore();
            else Refresh();
        }

        public void Refresh()
        {
            if (_brightness == 1f || _layer == 0 || !_scene.isLoaded) return;

            foreach (var sprite in _tints.Keys)
            {
                if (!sprite || sprite.sortingLayerID != _layer || sprite.gameObject.scene != _scene)
                    _removed.Add(sprite);
            }
            foreach (var sprite in _removed)
            {
                RestoreTint(sprite, _tints[sprite]);
                _tints.Remove(sprite);
            }
            _removed.Clear();

            // 비활성 좌석과 새로 추가된 파츠도 첫 렌더링 전에 처리한다.
            _scene.GetRootGameObjects(_roots);
            foreach (var root in _roots)
            {
                root.GetComponentsInChildren(true, _sprites);
                foreach (var sprite in _sprites)
                    if (sprite.sortingLayerID == _layer) ApplyTint(sprite);
            }
        }

        private void ApplyTint(SpriteRenderer sprite)
        {
            var material = sprite.sharedMaterial;
            if (!material || !material.HasProperty(TintId)) return;

            sprite.GetPropertyBlock(_block);
            var current = _block.HasColor(TintId) ? _block.GetColor(TintId) : material.GetColor(TintId);
            var source = current;
            bool owned = _block.isEmpty;
            if (_tints.TryGetValue(sprite, out var last) && current == last.applied)
            {
                owned = last.owned;
                source = owned ? material.GetColor(TintId) : last.source;
            }
            var tint = source * _brightness;
            tint.a = source.a;
            if (current == tint) return;

            _block.SetColor(TintId, tint);
            sprite.SetPropertyBlock(_block);
            _tints[sprite] = (source, tint, owned);
        }

        public void Restore()
        {
            _brightness = 1f;
            foreach (var entry in _tints) RestoreTint(entry.Key, entry.Value);
            _tints.Clear();
            _roots.Clear();
            _sprites.Clear();
        }

        private void RestoreTint(SpriteRenderer sprite, (Color source, Color applied, bool owned) tint)
        {
            if (!sprite) return;
            sprite.GetPropertyBlock(_block);
            if (!_block.HasColor(TintId) || _block.GetColor(TintId) != tint.applied) return;
            // 원래 별도 설정이 없던 캐릭터는 다시 공유 머티리얼만 사용한다.
            if (tint.owned)
            {
                sprite.SetPropertyBlock(null);
                return;
            }
            _block.SetColor(TintId, tint.source);
            sprite.SetPropertyBlock(_block);
        }
    }
}
