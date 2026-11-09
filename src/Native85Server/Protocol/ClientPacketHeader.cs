using System.Buffers.Binary;

namespace Native85Server.Protocol;

internal readonly record struct ClientPacketHeader(byte PacketClass, ushort Type,
    uint Length, uint Checksum, ushort Sequence)
{
    internal const int Size = 13;
    internal const int MaximumLength = 95000;

    internal static ClientPacketHeader Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < Size)
            throw new InvalidDataException("85A C2S 包头不足 13 字节。");
        var header = new ClientPacketHeader(bytes[0],
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[1..]),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[3..]),
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[7..]),
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[11..]));
        if (header.PacketClass > 2 || header.Length < Size || header.Length > MaximumLength)
            throw new InvalidDataException("85A C2S 包头字段或长度无效。");
        return header;
    }
}
