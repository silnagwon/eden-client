using System;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;

namespace Eden.Network
{
    /// <summary>한 TCP 연결의 FIFO 송수신 큐. 재접속 시 새 세션을 사용합니다.</summary>
    public sealed class TcpSession : IDisposable
    {
        public const int DefaultPort = 7777;
        private readonly TcpClient _client;
        private readonly MessageSender _sender = new();
        private readonly object _gate = new();
        private bool _closed;

        public bool IsConnected { get { lock (_gate) return !_closed; } }
        internal PacketQueue Received { get; } = new();
        public Exception DisconnectError { get; private set; }
        public Task Completion { get; }

        private TcpSession(TcpClient client, bool enableHeartbeat)
        {
            _client = client;
            var stream = client.GetStream();
            Completion = Task.Run(() => RunAsync(stream, enableHeartbeat));
        }

        public static async Task<TcpSession> ConnectAsync(string host, int port = DefaultPort,
            CancellationToken cancellationToken = default, bool enableHeartbeat = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var client = new TcpClient { NoDelay = true };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                // Unity의 TcpClient.ConnectAsync에는 CancellationToken 오버로드가 없습니다.
                using (timeout.Token.Register(client.Dispose))
                    await client.ConnectAsync(host, port).ConfigureAwait(false);

                timeout.Token.ThrowIfCancellationRequested();
                return new TcpSession(client, enableHeartbeat);
            }
            catch (Exception error)
            {
                client.Dispose();
                cancellationToken.ThrowIfCancellationRequested();
                if (timeout.IsCancellationRequested)
                    throw new TimeoutException("TCP 연결 시간이 초과되었습니다.", error);
                throw;
            }
        }

        /// <summary>호출 시 직렬화해 큐에 넣습니다. 완료는 로컬 쓰기 완료를 의미합니다.</summary>
        public Task SendAsync(IRequest request) => _sender.SendAsync(request);

        // 정상 수신한 마지막 패킷은 상대방이 연결을 닫은 뒤에도 소비할 수 있습니다.
        public bool TryDequeue(out IServerPacket packet) => Received.TryDequeue(out packet);

        internal bool TryDequeue(out IServerPacket packet, out double queuedSeconds) =>
            Received.TryDequeue(out packet, out queuedSeconds);

        private async Task RunAsync(NetworkStream stream, bool enableHeartbeat)
        {
            // Unity에서는 WriteAsync 취소만으로 진행 중인 소켓 I/O가 풀리지 않을 수 있다.
            using var watchdog = new Timer(_ =>
            {
                long now = Stopwatch.GetTimestamp();
                if (_sender.HasTimedOut(now))
                    Close(new TimeoutException("TCP 송신 시간이 초과되었습니다."));
                else if (enableHeartbeat && now - Received.LastReceived >= 20 * Stopwatch.Frequency)
                    Close(new TimeoutException("20초 동안 서버 응답이 없습니다."));
            }, null, 250, 250);
            var send = ObserveAsync(_sender.RunAsync(stream, enableHeartbeat ? Received : null));
            var receive = ObserveAsync(MessageReceiver.RunAsync(stream, Received));
            await Task.WhenAll(send, receive).ConfigureAwait(false);
            _sender.Dispose();
        }

        // 어느 쪽이 먼저 끝나더라도 다른 루프를 깨우고 최초 종료 원인만 보존합니다.
        private async Task ObserveAsync(Task loop)
        {
            try
            {
                await loop.ConfigureAwait(false);
                Close(null);
            }
            catch (Exception error)
            {
                Close(error);
            }
        }

        public void Dispose() => Close(null);

        private void Close(Exception error)
        {
            lock (_gate)
            {
                if (_closed) return;
                _closed = true;
                DisconnectError = error;
                _sender.Close(error);
            }
            _client.Dispose();
        }
    }
}
