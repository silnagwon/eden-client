using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Eden
{
    /// <summary>이름을 저장하고 방 생성/참가 화면으로 이동합니다.</summary>
    public sealed class LoginUI : MonoBehaviour
    {
        [SerializeField] private TMP_InputField _name;
        [SerializeField] private Button _loginButton;
        [SerializeField] private Button _quitButton;
        [SerializeField] private string _nextScene = "CreateRoomScene";

        private void Awake()
        {
            _name.characterLimit = PlayerProfile.NicknameMaxLength;
            _name.text = PlayerProfile.Nickname;
            _loginButton.onClick.AddListener(Login);
            _quitButton.onClick.AddListener(QuitGame);
        }

        private static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void Login()
        {
            string nickname = _name.text.Trim();
            if (nickname.Length == 0)
            {
                _name.text = string.Empty;
                _name.ActivateInputField();
                return;
            }

            PlayerProfile.Nickname = nickname;
            SceneManager.LoadScene(_nextScene);
        }
    }
}
