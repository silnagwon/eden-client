using System;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;
using UnityEngine;

namespace Eden.Network
{
    /// <summary>Unity 메인 스레드에서 사용합니다. 접속은 ConnectAsync 호출 시 시작합니다.</summary>
    [DisallowMultipleComponent]
    public sealed partial class NetworkManager : MonoBehaviour
    {
        [SerializeField] private ServerConfig _server;
        [SerializeField, Min(1)] private int _packetsPerFrame = 64;
        [SerializeField] private bool _enableHeartbeat;
        private readonly MessageDispatcher _dispatcher = new(Debug.LogException);
        private (string Host, int Port) _address; // 마지막으로 접속한 주소. 재접속은 같은 서버로 한다.
        private CancellationTokenSource _connecting;
        private TcpSession _session;
        private Func<bool> _isCurrent;
        private PacketQueue _received;
        internal int PacketsPerFrame => Math.Max(1, _packetsPerFrame);

        internal TcpSession Connection => _session;
        internal (string Host, int Port) ConnectedAddress => _address;
        public bool IsConnected => _session?.IsConnected == true;
        public event Action<IServerPacket> PacketReceived;
        internal double PacketReceivedAt { get; private set; }
        public event Action<Exception> Disconnected;
        // 원격 종료 후에도 이미 수신한 알림은 전달한다. 새 연결 또는 명시적 종료 때만 이전 큐를 비운다.
        internal event Action SessionReset;

        private ServerConfig Server => _server != null ? _server
            : throw new InvalidOperationException("NetworkManager에 ServerConfig 에셋이 연결되지 않았습니다.");

        public Task ConnectAsync(CancellationToken cancellationToken = default) =>
            ConnectAsync(Server.Host, Server.Port, cancellationToken);

        public Task ConnectAsync(string host, int port = TcpSession.DefaultPort,
            CancellationToken cancellationToken = default) => ConnectCoreAsync(host, port, cancellationToken, false);

        private async Task ConnectCoreAsync(string host, int port, CancellationToken cancellationToken, bool recoverable)
        {
            if (!isActiveAndEnabled || _connecting != null || _session != null)
                throw new InvalidOperationException("비활성 상태이거나 기존 연결이 남아 있습니다.");

            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _connecting = attempt;
            _address = (host, port);
            try
            {
                var session = await TcpSession.ConnectAsync(host, port, attempt.Token, _enableHeartbeat);
                try
                {
                    attempt.Token.ThrowIfCancellationRequested();
                    if (recoverable)
                    {
                        attempt.CancelAfter(TimeSpan.FromSeconds(6));
                        await OpenSessionAsync(session, attempt.Token);
                        attempt.Token.ThrowIfCancellationRequested();
                    }
                    Activate(session);
                }
                catch
                {
                    session.Dispose();
                    if (_connecting == attempt) _ticket = null;
                    throw;
                }
                SessionReset?.Invoke();
            }
            finally
            {
                if (_connecting == attempt) _connecting = null;
            }
        }

        private void Activate(TcpSession session)
        {
            _session = session;
            _isCurrent = () => _session == session;
            _received = session.Received;
        }

        public Task SendAsync(IRequest request)
        {
            if (_session == null) throw new InvalidOperationException("서버에 연결되지 않았습니다.");
            return _session.SendAsync(request);
        }

        public void Register<T>(Action<T> handler) where T : IServerPacket => _dispatcher.Register(handler);

        public void Unregister<T>(Action<T> handler) where T : IServerPacket => _dispatcher.Unregister(handler);

        /// <summary>이벤트와 타입별 핸들러를 구독하지 않고 직접 폴링할 때 사용합니다.</summary>
        public bool TryDequeue(out IServerPacket packet)
        {
            packet = null;
            return _received != null && _received.TryDequeue(out packet);
        }

        private void Update()
        {
            var session = _session;
            if (session == null) return;

            var isCurrent = _isCurrent;
            for (int i = 0; i < PacketsPerFrame && _session == session; i++)
            {
                // 직접 폴링하는 소비자가 있으면 큐를 보존합니다. 원격 종료는 구독자가 없어도 완료합니다.
                var listeners = PacketReceived;
                if (!_dispatcher.HasHandlers && listeners == null) break;
                if (!session.TryDequeue(out var packet, out double queuedSeconds)) break;
                PacketReceivedAt = Time.realtimeSinceStartupAsDouble - queuedSeconds;
                _dispatcher.Dispatch(packet, isCurrent);
                Notify(listeners, packet, isCurrent);
            }

            if (_session == session && session.Completion.IsCompleted &&
                (session.Received.IsEmpty || (!_dispatcher.HasHandlers && PacketReceived == null)))
            {
                // 폴링 중인 마지막 패킷은 새 연결 또는 명시적 종료 전까지 읽을 수 있습니다.
                _session = null;
                _isCurrent = null;
                if (_ticket != null)
                {
                    _received = null;
                    _ = RecoverAsync(session.DisconnectError);
                }
                else Notify(Disconnected, session.DisconnectError);
            }
        }

        private static void Notify<T>(Action<T> listeners, T value, Func<bool> isCurrent = null)
        {
            if (listeners == null) return;
            foreach (Action<T> handler in listeners.GetInvocationList())
            {
                if (isCurrent != null && !isCurrent()) break;
                try { handler(value); }
                catch (Exception error) { Debug.LogException(error); }
            }
        }

        internal void Abort(Exception error)
        {
            Disconnect();
            Notify(Disconnected, error);
        }

        public void Disconnect()
        {
            _ticket = null;
            _recovery?.TrySetResult(false);
            _recovery = null;
            _connecting?.Cancel();
            _connecting = null;
            _session?.Dispose();
            _session = null;
            _isCurrent = null;
            _received = null;
            SessionReset?.Invoke();
        }

        private void OnDisable() => Disconnect();
    }
}
