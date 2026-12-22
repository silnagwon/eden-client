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
    [DisallowMultipleComponent]
    public sealed class RoomClient : MonoBehaviour
    {
        [SerializeField] private NetworkManager _network;
        [SerializeField, Min(1f)] private float _responseTimeout = 10f;

        private readonly SemaphoreSlim _gate = new(1, 1);
        private bool _nicknameSent;

        /// <summary>마지막으로 받은 방 상태입니다. 방에 없으면 null입니다.</summary>
        public RoomStateNotification CurrentRoom { get; private set; }

        /// <summary>방 생성 또는 참가에 성공하면 방 번호를 전달합니다.</summary>
        public event Action<uint> RoomEntered;

        private void OnEnable()
        {
            _network.Register<RoomStateNotification>(OnRoomState);
            _network.Disconnected += OnDisconnected;
        }

        private void OnDisable()
        {
            _network.Unregister<RoomStateNotification>(OnRoomState);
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
            var nickname = await EnsureNickname();
            if (nickname != Result.Ok) return nickname;
            var response = await Request<CreateRoomResponse>(request);
            if (response.result == Result.Ok) RoomEntered?.Invoke(response.roomId);
            return response.result;
        });

        public Task<Result> JoinRoomAsync(uint roomId, string password) => RunExclusive(async () =>
        {
            var nickname = await EnsureNickname();
            if (nickname != Result.Ok) return nickname;
            var response = await Request<JoinRoomResponse>(new JoinRoomRequest { roomId = roomId, password = password });
            if (response.result == Result.Ok) RoomEntered?.Invoke(response.roomId);
            return response.result;
        });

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

        private async Task<Result> EnsureNickname()
        {
            if (_nicknameSent) return Result.Ok;

            string nickname = PlayerProfile.Nickname;
            if (nickname.Length == 0) return Result.NicknameRequired;
            var response = await Request<SetNicknameResponse>(new SetNicknameRequest { nickname = nickname });
            _nicknameSent = response.result == Result.Ok;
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

        private void OnRoomState(RoomStateNotification state) => CurrentRoom = state;

        private void OnDisconnected(Exception error)
        {
            CurrentRoom = null;
            _nicknameSent = false;
        }
    }
}
