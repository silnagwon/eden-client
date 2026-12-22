using System;
using System.Buffers.Binary;
using System.IO;
using Eden.Network.Protocol;

namespace Eden.Network
{
    internal static class PacketHeader
    {
        internal const int Size = 5;
        internal const int MaxFrameSize = 8192;

        internal static void Write(Span<byte> frame, ushort id, PacketTarget target)
        {
            ValidateSize(frame.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(frame, (ushort)frame.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.Slice(2), id);
            frame[4] = (byte)target;
        }

        internal static int ReadSize(ReadOnlySpan<byte> header)
        {
            if (header.Length < Size)
                throw new InvalidDataException("패킷 헤더가 불완전합니다.");
            int size = BinaryPrimitives.ReadUInt16LittleEndian(header);
            ValidateSize(size);
            return size;
        }

        internal static (ushort Id, PacketTarget Target) Read(ReadOnlySpan<byte> frame)
        {
            if (ReadSize(frame) != frame.Length)
                throw new InvalidDataException("패킷 길이가 일치하지 않습니다.");
            return (BinaryPrimitives.ReadUInt16LittleEndian(frame.Slice(2)), (PacketTarget)frame[4]);
        }

        private static void ValidateSize(int size)
        {
            if (size < Size || size > MaxFrameSize)
                throw new InvalidDataException($"잘못된 패킷 크기 ({size})");
        }
    }
}
