using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Eden.Network.Protocol;

namespace Eden.Network
{
    internal sealed class MessageSender : IDisposable
    {
        private const int QueueLimit = 256;
        private readonly Queue<PendingWrite> _outgoing = new();
        private readonly SemaphoreSlim _signal = new(0);
        private bool _closed;

        private sealed class PendingWrite
        {
            internal readonly byte[] Frame;
            internal readonly TaskCompletionSource<bool> Written =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            internal PendingWrite(byte[] frame) => Frame = frame;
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

        internal async Task RunAsync(NetworkStream stream, bool enableHeartbeat)
        {
            // 서버는 일반 요청도 생존 신호로 인정합니다. 유휴 상태에서만 하트비트를 보냅니다.
            byte[] heartbeat = enableHeartbeat ? PacketRegistry.Serialize(new HeartbeatRequest()) : null;
            int timeout = enableHeartbeat ? 5000 : Timeout.Infinite;
            while (true)
            {
                bool signaled = await _signal.WaitAsync(timeout).ConfigureAwait(false);
                PendingWrite write;
                lock (_outgoing)
                {
                    if (_closed) return;
                    write = signaled ? _outgoing.Dequeue() : null;
                }

                byte[] frame = write?.Frame ?? heartbeat;
                try
                {
                    await stream.WriteAsync(frame, 0, frame.Length).ConfigureAwait(false);
                    write?.Written.TrySetResult(true);
                }
                catch (Exception error)
                {
                    write?.Written.TrySetException(error);
                    throw;
                }
            }
        }

        internal void Close(Exception error)
        {
            lock (_outgoing)
            {
                if (_closed) return;
                _closed = true;
                while (_outgoing.TryDequeue(out var pending))
                {
                    if (error == null) pending.Written.TrySetCanceled();
                    else pending.Written.TrySetException(error);
                }
                _signal.Release();
            }
        }

        public void Dispose() => _signal.Dispose();
    }
}
