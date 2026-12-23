using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Room
{
    /// <summary>방 목록, 생성, 참가 요청을 보내고 응답을 기다립니다. 요청은 한 번에 하나씩 처리합니다.</summary>
    [DefaultExecutionOrder(-900)]
    [DisallowMultipleComponent]
    public sealed class RoomClient : MonoBehaviour
    {
        /// <summary>씬이 바뀌어도 유지되는 서버 연결의 방 기능입니다.</summary>
        public static RoomClient Instance { get; private set; }

        [SerializeField] private NetworkManager _network;
        [SerializeField, Min(1f)] private float _responseTimeout = 10f;

        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _nicknameSent;
        private CharacterLook? _sentLook;

        /// <summary>마지막으로 받은 방 상태입니다. 방에 없으면 null입니다.</summary>
        public RoomStateNotification CurrentRoom { get; private set; }

        /// <summary>서버가 정한 내 번호입니다. 닉네임을 보내기 전에는 null입니다.</summary>
        public uint? LocalPlayerId { get; private set; }

        public bool IsOwner => CurrentRoom != null && CurrentRoom.ownerId == LocalPlayerId;

        /// <summary>방에 들어가거나 방 상태가 바뀔 때마다 알립니다.</summary>
        public event Action<RoomStateNotification> RoomChanged;

        /// <summary>방에서 나오면 이유를 알립니다. 스스로 나갔으면 null입니다.</summary>
        public event Action<string> RoomLeft;

        public event Action<ChatNotification> ChatReceived;

        /// <summary>방 화면이 없는 동안 방에서 나온 이유입니다. 안내한 뒤 비웁니다.</summary>
        public string PendingNotice { get; set; }

        private void Awake()
        {
            if (Instance == null) Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnEnable()
        {
            if (Instance != this) return; // 방 화면에 다시 들어와 곧 제거될 중복 루트
            _network.Register<RoomStateNotification>(OnRoomState);
            _network.Register<KickedNotification>(OnKicked);
            _network.Register<RoomRemovedNotification>(OnRoomRemoved);
            _network.Register<ChatNotification>(OnChat);
            _network.Disconnected += OnDisconnected;
        }

        private void OnDisable()
        {
            if (Instance != this) return;
            _network.Unregister<RoomStateNotification>(OnRoomState);
            _network.Unregister<KickedNotification>(OnKicked);
            _network.Unregister<RoomRemovedNotification>(OnRoomRemoved);
            _network.Unregister<ChatNotification>(OnChat);
            _network.Disconnected -= OnDisconnected;
        }

        public Task<List<RoomSummary>> GetRoomsAsync() => RunExclusive(async () =>
        {
            // 서버는 목록을 나눠 보내고 마지막 조각에 isLast를 표시합니다.
            var rooms = new List<RoomSummary>();
            await Request<GetAllRoomResponse>(new GetAllRoomRequest(), response =>
            {
                if (response.rooms != null) rooms.AddRange(response.rooms);
                return response.isLast;
            });
            return rooms;
        });

        public Task<Result> CreateRoomAsync(CreateRoomRequest request) => RunExclusive(async () =>
        {
            var profile = await EnsureProfile();
            if (profile != Result.Ok) return profile;
            return (await Request<CreateRoomResponse>(request)).result;
        });

        public Task<Result> JoinRoomAsync(uint roomId, string password) => RunExclusive(async () =>
        {
            var profile = await EnsureProfile();
            if (profile != Result.Ok) return profile;
            var request = new JoinRoomRequest { roomId = roomId, password = password };
            return (await Request<JoinRoomResponse>(request)).result;
        });

        public Task<Result> ExitRoomAsync() => RunInRoom(async room =>
        {
            var response = await Request<ExitRoomResponse>(new ExitRoomRequest { roomId = room.roomId });
            if (response.result is Result.Ok or Result.NotInRoom) LeaveRoom(null);
            return response.result;
        });

        public Task<Result> SetReadyAsync(bool isReady) => RunInRoom(async _ =>
            (await Request<ReadyResponse>(new ReadyRequest { isReady = isReady })).result);

        public Task<Result> StartGameAsync() => RunInRoom(async room =>
            (await Request<StartGameResponse>(new StartGameRequest { roomId = room.roomId })).result);

        public Task<Result> KickAsync(uint playerId) => RunInRoom(async _ =>
            (await Request<KickResponse>(new KickRequest { targetPlayerId = playerId })).result);

        public Task<Result> CustomizeAsync(CharacterLook look) => RunInRoom(_ => SendLook(look));

        /// <summary>응답이 없는 요청입니다. 서버가 받아들이면 ChatReceived로 되돌아옵니다.</summary>
        public Task SendChatAsync(string message) => _network.SendAsync(new ChatRequest { message = message });

        // 방을 나갔거나 연결이 끊긴 뒤 새로 접속하지 않도록 방 안에서만 요청합니다.
        private async Task<Result> RunInRoom(Func<RoomStateNotification, Task<Result>> action)
        {
            await _gate.WaitAsync(destroyCancellationToken);
            try
            {
                return CurrentRoom == null ? Result.NotInRoom : await action(CurrentRoom);
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<T> RunExclusive<T>(Func<Task<T>> action)
        {
            await _gate.WaitAsync(destroyCancellationToken);
            try
            {
                if (!_network.IsConnected)
                {
                    // 원격 종료 직후 남아 있을 수 있는 이전 세션을 정리합니다.
                    ResetConnection();
                    await _network.ConnectAsync(destroyCancellationToken);
                }
                return await action();
            }
            finally
            {
                _gate.Release();
            }
        }

        private async Task<Result> EnsureProfile()
        {
            var result = await EnsureNickname();
            if (result != Result.Ok) return result;
            var look = PlayerProfile.Look;
            return _sentLook.Equals(look) ? Result.Ok : await SendLook(look);
        }

        private async Task<Result> SendLook(CharacterLook look)
        {
            var response = await Request<CustomizeCharacterResponse>(new CustomizeCharacterRoomRequest
            {
                hatId = look.HatId, faceId = look.FaceId, colorId = look.ColorId
            });
            if (response.result == Result.Ok) _sentLook = look;
            return response.result;
        }

        private async Task<Result> EnsureNickname()
        {
            if (_nicknameSent) return Result.Ok;

            string nickname = PlayerProfile.Nickname;
            if (nickname.Length == 0) return Result.NicknameRequired;
            var response = await Request<SetNicknameResponse>(new SetNicknameRequest { nickname = nickname });
            _nicknameSent = response.result == Result.Ok;
            LocalPlayerId = response.playerId;
            return response.result;
        }

        /// <param name="isComplete">false를 반환하면 같은 타입의 다음 응답을 계속 기다립니다.</param>
        private async Task<T> Request<T>(IRequest request, Func<T, bool> isComplete = null) where T : IServerPacket
        {
            var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnResponse(T response)
            {
                if (isComplete == null || isComplete(response)) completion.TrySetResult(response);
            }
            void OnClosed(Exception error) =>
                completion.TrySetException(new InvalidOperationException("응답 전에 서버 연결이 끊어졌습니다.", error));

            _network.Register<T>(OnResponse);
            _network.Disconnected += OnClosed;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            try
            {
                await _network.SendAsync(request);
                var delay = Task.Delay(TimeSpan.FromSeconds(_responseTimeout), timeout.Token);
                if (await Task.WhenAny(completion.Task, delay) != completion.Task)
                {
                    destroyCancellationToken.ThrowIfCancellationRequested();
                    // 늦은 응답으로 서버와 상태가 어긋나지 않도록 연결을 새로 시작합니다.
                    ResetConnection();
                    throw new TimeoutException("서버 응답 시간이 초과되었습니다.");
                }
                return await completion.Task;
            }
            finally
            {
                timeout.Cancel();
                _network.Unregister<T>(OnResponse);
                _network.Disconnected -= OnClosed;
            }
        }

        private void ResetConnection()
        {
            _network.Disconnect();
            OnDisconnected(null);
        }

        private void OnRoomState(RoomStateNotification state)
        {
            CurrentRoom = state;
            RoomChanged?.Invoke(state);
        }

        private void OnKicked(KickedNotification packet) => LeaveRoom("방장이 방에서 내보냈습니다.");

        private void OnRoomRemoved(RoomRemovedNotification packet) => LeaveRoom("방이 사라졌습니다.");

        private void OnChat(ChatNotification chat) => ChatReceived?.Invoke(chat);

        private void LeaveRoom(string reason)
        {
            if (CurrentRoom == null) return;
            CurrentRoom = null;
            PendingNotice = reason;
            RoomLeft?.Invoke(reason);
        }

        private void OnDisconnected(Exception error)
        {
            _nicknameSent = false;
            _sentLook = null;
            LocalPlayerId = null;
            LeaveRoom("서버와 연결이 끊어졌습니다.");
        }
    }
}
