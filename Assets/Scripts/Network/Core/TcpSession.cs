using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
        private const int QueueLimit = 256;
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly object _gate = new();
        private readonly Queue<(IServerPacket Packet, long Ticks)> _received = new();
        private readonly Queue<PendingWrite> _outgoing = new();
        private readonly SemaphoreSlim _signal = new(0);
        private bool _closed;

        private sealed class PendingWrite
        {
            public readonly byte[] Frame;
            public readonly TaskCompletionSource<bool> Written =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public PendingWrite(byte[] frame) => Frame = frame;
        }

        public bool IsConnected { get { lock (_gate) return !_closed; } }
        internal bool HasPendingPackets { get { lock (_gate) return _received.Count != 0; } }
        public Exception DisconnectError { get; private set; }
        public Task Completion { get; }

        private TcpSession(TcpClient client)
        {
            _client = client;
            _stream = client.GetStream();
            Completion = Task.Run(RunAsync);
        }

        public static async Task<TcpSession> ConnectAsync(string host, int port = DefaultPort,
            CancellationToken cancellationToken = default)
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
                return new TcpSession(client);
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
        public Task SendAsync(IRequest request)
        {
            var write = new PendingWrite(PacketCodec.Encode(request));
            lock (_gate)
            {
                if (_closed)
                    throw new InvalidOperationException("종료된 연결입니다.");
                if (_outgoing.Count >= QueueLimit)
                    throw new InvalidOperationException("송신 큐가 가득 찼습니다.");

                _outgoing.Enqueue(write);
                _signal.Release();
                return write.Written.Task;
            }
        }

        // 정상 수신한 마지막 패킷은 상대방이 연결을 닫은 뒤에도 소비할 수 있습니다.
        public bool TryDequeue(out IServerPacket packet) => TryDequeue(out packet, out _);

        // Unity가 씬을 읽는 동안에도 소켓에서 먼저 받은 패킷의 대기 시간을 보존한다.
        internal bool TryDequeue(out IServerPacket packet, out double queuedSeconds)
        {
            lock (_gate)
            {
                bool found = _received.TryDequeue(out var item);
                packet = item.Packet;
                queuedSeconds = found ? (Stopwatch.GetTimestamp() - item.Ticks) / (double)Stopwatch.Frequency : 0;
                return found;
            }
        }

        private async Task RunAsync()
        {
            await Task.WhenAll(WriteLoopAsync(), ReadLoopAsync()).ConfigureAwait(false);
            _signal.Dispose();
        }

        private async Task WriteLoopAsync()
        {
            PendingWrite current = null;
            try
            {
                while (true)
                {
                    await _signal.WaitAsync().ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (_closed) return;
                        current = _outgoing.Dequeue();
                    }

                    byte[] frame = current.Frame;
                    await _stream.WriteAsync(frame, 0, frame.Length).ConfigureAwait(false);
                    current.Written.TrySetResult(true);
                    current = null;
                }
            }
            catch (Exception error)
            {
                Close(error);
                current?.Written.TrySetException(error);
            }
        }

        private async Task ReadLoopAsync()
        {
            var frame = new byte[PacketCodec.MaxFrameSize];
            try
            {
                while (await ReadExactlyAsync(frame, 0, PacketCodec.HeaderSize).ConfigureAwait(false))
                {
                    int size = PacketCodec.ReadSize(frame);
                    await ReadExactlyAsync(frame, PacketCodec.HeaderSize, size).ConfigureAwait(false);
                    var packet = PacketCodec.Decode(frame.AsSpan(0, size));
                    lock (_gate)
                    {
                        if (_closed) return;
                        // 상태 갱신을 조용히 누락하면 이후 게임 상태를 신뢰할 수 없습니다.
                        if (_received.Count >= QueueLimit)
                            throw new IOException("수신 큐가 가득 찼습니다.");
                        _received.Enqueue((packet, Stopwatch.GetTimestamp()));
                    }
                }
                Close(null);
            }
            catch (Exception error)
            {
                Close(error);
            }
        }

        // 다음 프레임을 읽지 않도록 현재 프레임에서 필요한 바이트만 요청합니다.
        private async Task<bool> ReadExactlyAsync(byte[] frame, int offset, int end)
        {
            while (offset < end)
            {
                int count = await _stream.ReadAsync(frame, offset, end - offset).ConfigureAwait(false);
                if (count == 0)
                {
                    if (offset == 0) return false;
                    throw new EndOfStreamException("패킷 수신 중 연결이 종료되었습니다.");
                }
                offset += count;
            }
            return true;
        }

        public void Dispose() => Close(null);

        private void Close(Exception error)
        {
            lock (_gate)
            {
                if (_closed) return;
                _closed = true;
                DisconnectError = error;
                while (_outgoing.TryDequeue(out var pending))
                {
                    if (error == null) pending.Written.TrySetCanceled();
                    else pending.Written.TrySetException(error);
                }
                _signal.Release();
            }
            _client.Dispose();
        }
    }
}
