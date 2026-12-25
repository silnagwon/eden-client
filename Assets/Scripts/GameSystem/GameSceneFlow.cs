using UnityEngine;
using UnityEngine.SceneManagement;

namespace Eden.Game
{
    /// <summary>연결을 유지한 채 게임 시작과 종료에 맞춰 방 화면과 게임 화면을 오갑니다.</summary>
    [DefaultExecutionOrder(-700)]
    [DisallowMultipleComponent, RequireComponent(typeof(GameFlowController))]
    public sealed class GameSceneFlow : MonoBehaviour
    {
        private const string RoomScene = "CreateRoomScene";
        private const string GameScene = "GameScene";

        public static GameSceneFlow Instance { get; private set; }

        private GameFlowController _flow;
        private string _current = RoomScene;

        private void OnEnable()
        {
            _flow = GetComponent<GameFlowController>();
            if (_flow != GameFlowController.Instance) return; // 방 화면에 다시 들어와 곧 제거될 중복 루트
            Instance = this;
            _flow.StateChanged += OnStateChanged;
        }

        private void OnDisable()
        {
            if (Instance != this) return;
            Instance = null;
            _flow.StateChanged -= OnStateChanged;
        }

        /// <summary>결과 화면을 닫을 때 호출합니다. 게임이 끝나도 서버의 방에는 그대로 남아 있습니다.</summary>
        public void ReturnToRoom() => Load(RoomScene);

        private void OnStateChanged(GameChange changes, GameState state)
        {
            if ((changes & GameChange.GameStarted) != 0)
            {
                // 결과를 보는 동안 다음 게임이 시작되어도 화면을 처음 상태로 다시 엽니다.
                _current = null;
                Load(GameScene);
            }
            else if (!state.RoomId.HasValue || ((changes & GameChange.Restored) != 0 && !state.IsPlaying))
            {
                // 직접 나갔거나, 내보내졌거나, 연결이 끊겼습니다. 이유는 방 화면에서 안내합니다.
                Load(RoomScene);
            }
        }

        private void Load(string scene)
        {
            if (_current == scene) return;
            _current = scene;
            SceneManager.LoadScene(scene);
        }
    }
}
