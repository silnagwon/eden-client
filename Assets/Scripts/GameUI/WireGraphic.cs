using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Game
{
    /// <summary>점들을 잇는 전선을 네모 픽셀로 그립니다. 전기의 위치와 끊긴 자리를 함께 표시합니다.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class WireGraphic : MaskableGraphic
    {
        [Tooltip("전기가 출발하는 곳부터 순서대로. 이 그림의 중심 기준")]
        [SerializeField] private Vector2[] _points = System.Array.Empty<Vector2>();
        [SerializeField, Min(1f)] private float _pixel = 6f;
        [SerializeField] private Color _outline = Color.black;
        [SerializeField] private Color _live = new(1f, 0.85f, 0.3f);
        [SerializeField] private Color _spark = new(1f, 0.97f, 0.75f);
        [Tooltip("끊긴 자리의 절반 길이(전체를 1로 봤을 때)")]
        [SerializeField, Range(0f, 0.2f)] private float _gap = 0.05f;
        [SerializeField, Min(0.01f)] private float _flickerSeconds = 0.045f;

        private readonly List<Vector2> _path = new();
        private float _progress = -1f;
        private float _cut = -1f;
        private float _burst;
        private float _nextFlicker;

        /// <param name="progress">전기의 위치(0~1). 음수면 전기가 없습니다.</param>
        /// <param name="cut">끊긴 위치(0~1). 음수면 이어져 있습니다.</param>
        /// <param name="burst">전기가 튀는 세기</param>
        public void Show(float progress, float cut = -1f, float burst = 1f)
        {
            bool changed = !Mathf.Approximately(_cut, cut) || (_progress < 0f) != (progress < 0f);
            _progress = progress;
            _cut = cut;
            _burst = burst;
            if (!changed && Time.unscaledTime < _nextFlicker) return;
            _nextFlicker = Time.unscaledTime + _flickerSeconds;
            SetVerticesDirty();
        }

        /// <summary>전선 위 한 점의 위치입니다. 이 그림의 중심 기준입니다.</summary>
        public Vector2 PointAt(float progress)
        {
            if (_path.Count == 0) BuildPath();
            return _path.Count == 0 ? Vector2.zero
                : _path[Mathf.Clamp(Mathf.RoundToInt(progress * (_path.Count - 1)), 0, _path.Count - 1)];
        }

        // 곡선을 한 픽셀 간격의 점으로 바꿔 둡니다.
        private void BuildPath()
        {
            _path.Clear();
            if (_points.Length < 2) return;
            Vector2 last = Snap(_points[0]);
            _path.Add(last);
            for (int i = 0; i < _points.Length - 1; i++)
            {
                Vector2 a = _points[Mathf.Max(0, i - 1)], b = _points[i], c = _points[i + 1];
                Vector2 d = _points[Mathf.Min(_points.Length - 1, i + 2)];
                int steps = Mathf.CeilToInt((c - b).magnitude / _pixel * 3f);
                for (int s = 1; s <= steps; s++)
                {
                    float t = s / (float)steps;
                    Vector2 point = Snap(0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * (t * t) +
                        (3f * b - a - 3f * c + d) * (t * t * t)));
                    if (point != last) _path.Add(last = point);
                }
            }
        }

        private Vector2 Snap(Vector2 point) =>
            new(Mathf.Round(point.x / _pixel) * _pixel, Mathf.Round(point.y / _pixel) * _pixel);

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            if (_path.Count == 0) BuildPath();
            int count = _path.Count;
            if (count == 0) return;

            // 앞쪽(나에게 가까운 쪽)으로 올수록 굵게 그려 테이블의 깊이를 냅니다.
            for (int layer = 0; layer < 2; layer++)
            {
                for (int i = 0; i < count; i++)
                {
                    float at = i / (float)(count - 1);
                    if (_cut >= 0f && Mathf.Abs(at - _cut) < _gap) continue;
                    float size = _pixel * Mathf.Lerp(1.5f, 4f, at);
                    if (layer == 0) Square(mesh, _path[i], size + _pixel * 2f, _outline);
                    else Square(mesh, _path[i], size, _progress >= 0f && at <= _progress ? _live : color);
                }
            }

            if (_cut >= 0f)
            {
                Bolts(mesh, PointAt(_cut - _gap), 5, 60f * _burst);
                return;
            }
            if (_progress >= 0f) Bolts(mesh, PointAt(_progress), 8, Mathf.Lerp(50f, 130f, _progress) * _burst);
        }

        private void Bolts(VertexHelper mesh, Vector2 center, int bolts, float reach)
        {
            if (reach < _pixel) return;
            for (int i = 0; i < bolts; i++)
            {
                Vector2 point = center;
                Vector2 direction = Random.insideUnitCircle.normalized;
                int length = Mathf.CeilToInt(reach * Random.Range(0.5f, 1f) / _pixel);
                for (int s = 0; s < length; s++)
                {
                    if (s % 3 == 2) direction = (direction + Random.insideUnitCircle).normalized;
                    point += direction * _pixel;
                    Square(mesh, Snap(point), _pixel * 1.5f, s < length / 2 ? _spark : _live);
                }
            }
            Square(mesh, center, reach * 0.55f, _live);
            Square(mesh, center, reach * 0.35f, _spark);
        }

        private static void Square(VertexHelper mesh, Vector2 center, float size, Color32 color)
        {
            float half = size * 0.5f;
            int start = mesh.currentVertCount;
            mesh.AddVert(new Vector3(center.x - half, center.y - half), color, Vector4.zero);
            mesh.AddVert(new Vector3(center.x - half, center.y + half), color, Vector4.zero);
            mesh.AddVert(new Vector3(center.x + half, center.y + half), color, Vector4.zero);
            mesh.AddVert(new Vector3(center.x + half, center.y - half), color, Vector4.zero);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start + 2, start + 3, start);
        }
    }
}
