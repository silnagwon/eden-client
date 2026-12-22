using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using Eden.Network.Protocol;

namespace Eden.Network
{
    // 한 세션의 수신 루프 하나만 생산하고 메인 스레드에서 소비합니다.
    internal sealed class PacketQueue
    {
        private const int QueueLimit = 256;
        private readonly ConcurrentQueue<(IServerPacket Packet, long Ticks)> _packets = new();

        internal bool IsEmpty => _packets.IsEmpty;

        internal void Enqueue(IServerPacket packet)
        {
            if (_packets.Count >= QueueLimit)
                throw new IOException("수신 큐가 가득 찼습니다.");
            _packets.Enqueue((packet, Stopwatch.GetTimestamp()));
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
