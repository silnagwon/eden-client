using System;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Eden.Room
{
    /// <summary>방 생성, 참가 팝업의 열기, 닫기, 요청 중 입력 잠금, 안내 문구를 처리합니다.</summary>
    public abstract class RoomPopup : MonoBehaviour
    {
        protected static RoomClient Client => RoomClient.Instance;

        [SerializeField] private CanvasGroup _content;
        [SerializeField] private Button _closeButton;
        [SerializeField] private TMP_Text _status;
        [SerializeField] private Color _infoColor = Color.black;
        [SerializeField] private Color _errorColor = new(0.7f, 0.11f, 0.09f);

        protected bool IsBusy { get; private set; }

        protected virtual void Awake() => _closeButton.onClick.AddListener(Close);

        public void Open()
        {
            gameObject.SetActive(true);
            if (!IsBusy) OnOpened();
        }

        public void Close() => gameObject.SetActive(false);

        protected abstract void OnOpened();

        protected void ShowInfo(string message) => SetStatus(message, _infoColor);

        protected void ShowError(string message) => SetStatus(message, _errorColor);

        /// <param name="lockClose">방 입장처럼 결과를 꼭 확인해야 하는 요청이면 닫기도 막습니다.</param>
        protected async Task Run(Func<Task> action, bool lockClose)
        {
            if (IsBusy) return;
            SetBusy(true, lockClose);
            try
            {
                await action();
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                Debug.LogWarning($"방 요청 실패: {error}");
                if (this != null) ShowError("서버에 연결할 수 없습니다. 잠시 후 다시 시도해 주세요.");
            }
            finally
            {
                if (this != null) SetBusy(false, false);
            }
        }

        private void SetBusy(bool busy, bool lockClose)
        {
            IsBusy = busy;
            _content.interactable = !busy;
            _closeButton.interactable = !lockClose;
        }

        private void SetStatus(string message, Color color)
        {
            _status.text = message;
            _status.color = color;
        }

        internal static string Describe(Result result) => result switch
        {
            Result.InvalidNickname => "사용할 수 없는 닉네임입니다.",
            Result.NicknameRequired => "닉네임을 먼저 설정해 주세요.",
            Result.InvalidRoomName => "사용할 수 없는 방 이름입니다.",
            Result.InvalidRoomSettings => "방 설정이 올바르지 않습니다.",
            Result.InvalidPassword => "사용할 수 없는 비밀번호입니다.",
            Result.AlreadyInRoom => "이미 방에 들어가 있습니다.",
            Result.RoomNotFound => "사라진 방입니다. 목록을 새로고침해 주세요.",
            Result.WrongPassword => "비밀번호가 틀렸습니다.",
            Result.RoomFull => "방이 가득 찼습니다.",
            Result.GameInProgress => "이미 게임이 진행 중입니다.",
            Result.NotInRoom => "방에 들어가 있지 않습니다.",
            Result.NotOwner => "방장만 할 수 있습니다.",
            Result.NotEnoughPlayers => "인원이 부족합니다. 6명부터 시작할 수 있습니다.",
            Result.NotAllReady => "모두 준비해야 시작할 수 있습니다.",
            Result.TargetNotFound => "이미 나간 플레이어입니다.",
            _ => $"요청에 실패했습니다. ({result})",
        };
    }
}
