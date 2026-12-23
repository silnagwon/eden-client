using UnityEngine;

namespace Eden
{
    /// <summary>씬이 바뀌거나 게임을 다시 켜도 유지되는 내 정보입니다.</summary>
    public static class PlayerProfile
    {
        // 서버 OutGameWorld.NicknameMaxLength와 같은 값입니다.
        public const int NicknameMaxLength = 16;

        private const string NicknameKey = "Eden.Nickname";
        private const string HatKey = "Eden.HatId";
        private const string FaceKey = "Eden.FaceId";
        private const string ColorKey = "Eden.ColorId";

        /// <summary>설정한 적이 없으면 빈 문자열입니다.</summary>
        public static string Nickname
        {
            get => PlayerPrefs.GetString(NicknameKey, string.Empty);
            set
            {
                PlayerPrefs.SetString(NicknameKey, value);
                PlayerPrefs.Save();
            }
        }

        /// <summary>처음 읽을 때는 무작위로 정해 저장합니다.</summary>
        public static CharacterLook Look
        {
            get
            {
                var look = new CharacterLook((uint)PlayerPrefs.GetInt(HatKey), (uint)PlayerPrefs.GetInt(FaceKey),
                    (uint)PlayerPrefs.GetInt(ColorKey));
                if (!look.IsValid) Look = look = CharacterLook.Random();
                return look;
            }
            set
            {
                PlayerPrefs.SetInt(HatKey, (int)value.HatId);
                PlayerPrefs.SetInt(FaceKey, (int)value.FaceId);
                PlayerPrefs.SetInt(ColorKey, (int)value.ColorId);
                PlayerPrefs.Save();
            }
        }
    }
}
