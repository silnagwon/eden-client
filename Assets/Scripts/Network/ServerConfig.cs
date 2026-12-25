using UnityEngine;

namespace Eden.Network
{
    /// <summary>접속할 게임 서버 주소. 배포 서버 주소는 ServerConfig 에셋 한 곳에만 적습니다.</summary>
    [CreateAssetMenu(fileName = "ServerConfig", menuName = "Scriptable Objects/ServerConfig")]
    public sealed class ServerConfig : ScriptableObject
    {
        private const string LocalHost = "127.0.0.1";

        [SerializeField] private string _host = LocalHost;
        [SerializeField, Range(1, 65535)] private int _port = TcpSession.DefaultPort;

        public int Port => _port;

#if UNITY_EDITOR
        // 선택은 UserSettings 에 저장되어 커밋되지 않는다. 빌드에는 포함되지 않는다.
        private const string UseLocalKey = "Eden.UseLocalServer";
        private const string MenuPath = "Tools/Network/로컬 서버에 접속";

        private static bool UseLocal => UnityEditor.EditorUserSettings.GetConfigValue(UseLocalKey) == "1";

        public string Host => UseLocal ? LocalHost : _host;

        [UnityEditor.MenuItem(MenuPath)]
        private static void ToggleLocal() =>
            UnityEditor.EditorUserSettings.SetConfigValue(UseLocalKey, UseLocal ? "0" : "1");

        [UnityEditor.MenuItem(MenuPath, true)]
        private static bool ShowLocal()
        {
            UnityEditor.Menu.SetChecked(MenuPath, UseLocal);
            return true;
        }
#else
        public string Host => _host;
#endif
    }
}
