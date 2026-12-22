using System;
using System.IO;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace Eden.Network
{
    internal static class MessageReceiver
    {
        internal static async Task RunAsync(NetworkStream stream, PacketQueue received)
        {
            var frame = new byte[PacketHeader.MaxFrameSize];
            while (await ReadExactlyAsync(stream, frame, 0, PacketHeader.Size).ConfigureAwait(false))
            {
                int size = PacketHeader.ReadSize(frame);
                await ReadExactlyAsync(stream, frame, PacketHeader.Size, size).ConfigureAwait(false);
                received.Enqueue(PacketRegistry.Deserialize(frame.AsSpan(0, size)));
            }
        }

        // 현재 패킷의 남은 바이트만 요청해 다음 패킷은 스트림에 남깁니다.
        private static async Task<bool> ReadExactlyAsync(NetworkStream stream, byte[] frame, int offset, int end)
        {
            while (offset < end)
            {
                int count = await stream.ReadAsync(frame, offset, end - offset).ConfigureAwait(false);
                if (count == 0)
                {
                    if (offset == 0) return false;
                    throw new EndOfStreamException("패킷 수신 중 연결이 종료되었습니다.");
                }
                offset += count;
            }
            return true;
        }
    }
}
