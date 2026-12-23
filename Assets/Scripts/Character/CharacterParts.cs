using System;
using UnityEngine;

namespace Eden
{
    /// <summary>꾸미기 번호와 그림의 연결표입니다. 배열의 첫 항목이 1번입니다.</summary>
    [CreateAssetMenu(fileName = "CharacterParts", menuName = "Scriptable Objects/CharacterParts")]
    public sealed class CharacterParts : ScriptableObject
    {
        [Serializable]
        public struct Part
        {
            public Sprite Sprite;
            [Tooltip("캐릭터 그림 전체를 1로 봤을 때의 위치와 크기")] public Rect Area;
        }

        [SerializeField] private Part _body;
        [Tooltip("색을 곱할 수 있도록 흑백으로 바꾼 그림")]
        [SerializeField] private Part _scarf;
        [SerializeField] private Part[] _hats = Array.Empty<Part>();
        [SerializeField] private Part[] _faces = Array.Empty<Part>();
        [SerializeField] private Color[] _scarfColors = Array.Empty<Color>();

        public Part Body => _body;
        public Part Scarf => _scarf;

        /// <summary>번호가 0이거나 그림이 없으면 false입니다.</summary>
        public bool TryGetHat(uint id, out Part part) => TryGet(_hats, id, out part);
        public bool TryGetFace(uint id, out Part part) => TryGet(_faces, id, out part);
        public bool TryGetColor(uint id, out Color color) => TryGet(_scarfColors, id, out color);

        private static bool TryGet<T>(T[] items, uint id, out T item)
        {
            bool found = id >= 1 && id <= items.Length;
            item = found ? items[id - 1] : default;
            return found;
        }
    }
}
