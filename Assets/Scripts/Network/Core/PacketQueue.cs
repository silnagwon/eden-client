using System.Collections.Concurrent;
using System.IO;
using Eden.Network.Protocol;

namespace Eden.Network
{
    // 한 세션의 수신 루프 하나만 생산하고 메인 스레드에서 소비합니다.
    internal sealed class PacketQueue
    {
        private const int QueueLimit = 256;
        private readonly ConcurrentQueue<IServerPacket> _packets = new();

        internal bool IsEmpty => _packets.IsEmpty;

        internal void Enqueue(IServerPacket packet)
        {
            if (_packets.Count >= QueueLimit)
                throw new IOException("수신 큐가 가득 찼습니다.");
            _packets.Enqueue(packet);
        }

        internal bool TryDequeue(out IServerPacket packet) => _packets.TryDequeue(out packet);
    }
}
