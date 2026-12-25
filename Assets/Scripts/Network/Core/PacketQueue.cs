using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Eden.Network.Protocol;

namespace Eden.Network
{
    // 한 세션의 수신 루프 하나만 생산하고 메인 스레드에서 소비합니다.
    internal sealed class PacketQueue
    {
        private const int QueueLimit = 256;
        private readonly ConcurrentQueue<(IServerPacket Packet, long Ticks)> _packets = new();
        private long _lastReceived = Stopwatch.GetTimestamp();

        internal bool IsEmpty => _packets.IsEmpty;
        internal long LastReceived => Interlocked.Read(ref _lastReceived);

        internal void Enqueue(IServerPacket packet)
        {
            if (_packets.Count >= QueueLimit)
                throw new IOException("수신 큐가 가득 찼습니다.");
            long now = Stopwatch.GetTimestamp();
            Interlocked.Exchange(ref _lastReceived, now);
            _packets.Enqueue((packet, now));
        }

        internal bool TryDequeue(out IServerPacket packet) => TryDequeue(out packet, out _);

        internal bool TryDequeue(out IServerPacket packet, out double queuedSeconds)
        {
            bool found = _packets.TryDequeue(out var item);
            packet = item.Packet;
            queuedSeconds = found ? (Stopwatch.GetTimestamp() - item.Ticks) / (double)Stopwatch.Frequency : 0;
            return found;
        }
    }
}
