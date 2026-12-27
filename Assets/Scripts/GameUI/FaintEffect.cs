using System.Collections;
using System.Linq;
using Eden.Audio;
using UnityEngine;

namespace Eden.Game
{
    /// <summary>
    /// 기절하는 순간 화면을 공격 카드 그림 같은 두 색으로 멈췄다가 그 사람 자리의 불을 끕니다.
    /// 내가 기절하면 화면 전체가 꺼졌다가 어둑하게 돌아옵니다. 어둑한 화면은 다음 라운드에 일어날 때 걷힙니다.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class FaintEffect : MonoBehaviour
    {
        [SerializeField] private SeatBoard _board;
        [Tooltip("그림의 모양만 남기고 한 색으로 칠하는 머티리얼")]
        [SerializeField] private Material _flat;

        [Header("정지 컷")]
        [SerializeField, Min(0f)] private float _freezeSeconds = 0.1f;
        [SerializeField] private Color _paper = new Color32(255, 253, 234, 255);
        [SerializeField] private Color _ink = new Color32(88, 26, 31, 255);

        [Header("내가 기절했을 때")]
        [SerializeField, Min(0f)] private float _blackSeconds = 0.3f;
        [SerializeField, Min(0.01f)] private float _returnSeconds = 0.45f;
        [SerializeField, Range(0f, 1f)] private float _dim = 0.4f;

        // 화면 UI(30~120)보다 위, 정지 컷의 캐릭터는 그보다 위에 그립니다.
        private const int CoverOrder = 1000;
        // 테이블은 덮고 이름표(30)부터는 덮지 않습니다.
        private const int DimOrder = 10;

        private SpriteRenderer _cover;
        private SpriteRenderer _shade;
        private uint[] _playing = System.Array.Empty<uint>();

        private void Awake()
        {
            _cover = CreateScreen("Faint Cover", CoverOrder);
            _shade = CreateScreen("Faint Dim", DimOrder);
        }

        private SpriteRenderer CreateScreen(string label, int order)
        {
            var screen = new GameObject(label).AddComponent<SpriteRenderer>();
            var texture = Texture2D.whiteTexture;
            screen.sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f), texture.width);
            screen.sharedMaterial = _flat;
            screen.sortingOrder = order;
            screen.color = Color.clear;
            screen.enabled = false;
            return screen;
        }

        /// <summary>미뤄 둔 기절을 모두 한 번에 보여 줍니다.</summary>
        internal IEnumerator Play()
        {
            _playing = _board.PendingFaints.ToArray();
            uint? local = GameFlowController.Instance != null ? GameFlowController.Instance.State.LocalPlayerId : null;
            bool isLocal = local is uint id && _playing.Contains(id);

            foreach (uint player in _playing)
                if (_board.Find(player) is { isActiveAndEnabled: true } seat) seat.SetSilhouette(_flat, _ink, CoverOrder + 1);
            Fill(_cover, _paper);
            SoundPlayer.SetMuted(true);
            yield return new WaitForSecondsRealtime(_freezeSeconds);

            SoundPlayer.SetMuted(false);
            SoundPlayer.Play(SoundId.Faint);
            Fill(_cover, isLocal ? Color.black : Color.clear);
            Darken(animate: true);
            if (!isLocal)
            {
                yield return new WaitForSeconds(SeatView.BlackoutSeconds);
                yield break;
            }

            yield return new WaitForSecondsRealtime(_blackSeconds);
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / _returnSeconds)
            {
                Fill(_cover, new Color(0f, 0f, 0f, 1f - t));
                yield return null;
            }
            Fill(_cover, Color.clear);
        }

        /// <summary>재생을 멈추고 결과만 남깁니다.</summary>
        internal void Cancel()
        {
            SoundPlayer.SetMuted(false);
            if (_cover != null) Fill(_cover, Color.clear);
            Darken(animate: false);
            _board.SettleFaints();
        }

        private void Darken(bool animate)
        {
            foreach (uint player in _playing)
                if (_board.Find(player) is var seat && seat != null) seat.SetSilhouette(null);
            _board.ShowFaints(_playing, animate);
            _playing = System.Array.Empty<uint>();
        }

        private void LateUpdate()
        {
            var flow = GameFlowController.Instance;
            bool fainted = flow != null && flow.State.LocalPlayerId is uint id &&
                _board.Find(id) is { isActiveAndEnabled: true, IsFainted: true };
            // 꺼진 화면 뒤에서 바로 어두워지고, 일어날 때만 서서히 걷힌다.
            float alpha = fainted ? _dim : Mathf.MoveTowards(_shade.color.a, 0f, Time.unscaledDeltaTime / _returnSeconds);
            Fill(_shade, new Color(0f, 0f, 0f, alpha));
            Fit(_cover);
            Fit(_shade);
        }

        private static void Fill(SpriteRenderer screen, Color color)
        {
            screen.color = color;
            screen.enabled = color.a > 0f;
            if (screen.enabled) Fit(screen);
        }

        private static void Fit(SpriteRenderer screen)
        {
            var world = Camera.main;
            if (!screen.enabled || world == null) return;
            float height = world.orthographicSize * 2f;
            screen.transform.position = world.transform.position + world.transform.forward * (world.nearClipPlane + 1f);
            screen.transform.localScale = new Vector3(height * world.aspect, height, 1f) * 1.05f;
        }

        private void OnDisable()
        {
            if (_cover != null) _cover.enabled = false;
            if (_shade != null) _shade.enabled = false;
        }

        private void OnDestroy()
        {
            foreach (var screen in new[] { _cover, _shade })
            {
                if (screen == null) continue;
                Destroy(screen.sprite);
                Destroy(screen.gameObject);
            }
        }
    }
}
