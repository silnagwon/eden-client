using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;

namespace Eden.Network
{
    internal sealed class MessageSender : IDisposable
    {
        private const int QueueLimit = 256;
        private const int HeartbeatSeconds = 5;
        private static readonly long WriteTimeout = 10 * Stopwatch.Frequency;
        private readonly Queue<PendingWrite> _outgoing = new();
        private readonly SemaphoreSlim _signal = new(0);
        private bool _closed;
        private PendingWrite _active;

        private sealed class PendingWrite
        {
            internal readonly byte[] Frame;
            internal readonly long QueuedAt = Stopwatch.GetTimestamp();
            internal readonly TaskCompletionSource<bool> Written;

            internal PendingWrite(byte[] frame, bool heartbeat = false)
            {
                Frame = frame;
                if (!heartbeat) Written = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        internal Task SendAsync(IRequest request)
        {
            var write = new PendingWrite(PacketRegistry.Serialize(request));
            lock (_outgoing)
            {
                if (_closed) throw new InvalidOperationException("종료된 연결입니다.");
                if (_outgoing.Count >= QueueLimit)
                    throw new InvalidOperationException("송신 큐가 가득 찼습니다.");

                _outgoing.Enqueue(write);
                _signal.Release();
                return write.Written.Task;
            }
        }

        internal bool HasTimedOut(long now)
        {
            lock (_outgoing)
            {
                return (_active != null && now - _active.QueuedAt >= WriteTimeout) ||
                       (_outgoing.TryPeek(out var next) && now - next.QueuedAt >= WriteTimeout);
            }
        }

        internal async Task RunAsync(NetworkStream stream, PacketQueue heartbeatMonitor)
        {
            byte[] heartbeat = heartbeatMonitor != null ? PacketRegistry.Serialize(new HeartbeatRequest()) : null;
            int timeout = heartbeat != null ? HeartbeatSeconds * 1000 : Timeout.Infinite;
            long lastProbe = Stopwatch.GetTimestamp();
            while (true)
            {
                // 일반 요청이 계속 나가도 수신이 없으면 응답이 보장된 하트비트를 보낸다.
                long now = Stopwatch.GetTimestamp();
                bool probe = heartbeat != null &&
                    now - Math.Max(lastProbe, heartbeatMonitor.LastReceived) >= HeartbeatSeconds * Stopwatch.Frequency;
                bool signaled = !probe && await _signal.WaitAsync(timeout).ConfigureAwait(false);
                PendingWrite write;
                lock (_outgoing)
                {
                    if (_closed) return;
                    write = signaled ? _outgoing.Dequeue() : new PendingWrite(heartbeat, heartbeat: true);
                    _active = write;
                }

                if (Stopwatch.GetTimestamp() - write.QueuedAt >= WriteTimeout)
                    throw new TimeoutException("송신 큐 대기 시간이 초과되었습니다.");
                if (!signaled) lastProbe = write.QueuedAt;
                await stream.WriteAsync(write.Frame, 0, write.Frame.Length).ConfigureAwait(false);
                lock (_outgoing)
                {
                    _active = null;
                    write.Written?.TrySetResult(true);
                }
            }
        }

        internal void Close(Exception error)
        {
            lock (_outgoing)
            {
                if (_closed) return;
                _closed = true;
                void Stop(PendingWrite pending)
                {
                    if (error == null) pending.Written?.TrySetCanceled();
                    else pending.Written?.TrySetException(error);
                }
                if (_active != null) Stop(_active);
                _active = null;
                while (_outgoing.TryDequeue(out var pending)) Stop(pending);
                _signal.Release();
            }
        }

        public void Dispose() => _signal.Dispose();
    }
}
