namespace Eden
{
    /// <summary>캐릭터 꾸미기 값입니다. 서버가 받는 범위와 같습니다.</summary>
    public readonly struct CharacterLook : System.IEquatable<CharacterLook>
    {
        public const uint HatCount = 12;
        public const uint FaceCount = 12;
        public const uint ColorCount = 12;

        /// <summary>0이면 모자를 쓰지 않습니다.</summary>
        public readonly uint HatId;
        public readonly uint FaceId;
        /// <summary>목도리 색입니다.</summary>
        public readonly uint ColorId;

        public CharacterLook(uint hatId, uint faceId, uint colorId)
        {
            HatId = hatId;
            FaceId = faceId;
            ColorId = colorId;
        }

        public bool IsValid => HatId <= HatCount && FaceId is >= 1 and <= FaceCount && ColorId is >= 1 and <= ColorCount;

        public static CharacterLook Random() => new(
            (uint)UnityEngine.Random.Range(0, (int)HatCount + 1),
            (uint)UnityEngine.Random.Range(1, (int)FaceCount + 1),
            (uint)UnityEngine.Random.Range(1, (int)ColorCount + 1));

        public bool Equals(CharacterLook other) =>
            HatId == other.HatId && FaceId == other.FaceId && ColorId == other.ColorId;

        public override bool Equals(object other) => other is CharacterLook look && Equals(look);

        public override int GetHashCode() => System.HashCode.Combine(HatId, FaceId, ColorId);
    }
}
