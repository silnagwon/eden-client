using UnityEngine;

namespace Eden
{
    /// <summary>씬이 바뀌거나 게임을 다시 켜도 유지되는 내 정보입니다.</summary>
    public static class PlayerProfile
    {
        // 서버 OutGameWorld.NicknameMaxLength와 같은 값입니다.
        public const int NicknameMaxLength = 16;

        private const string NicknameKey = "Eden.Nickname";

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
    }
}
