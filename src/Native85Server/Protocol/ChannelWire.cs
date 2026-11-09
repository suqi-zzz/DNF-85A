using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Native85Server.Protocol;

internal sealed class ChannelWire
{
    // Direct 85A channel/legacy_codec.cpp: 32-byte transmitted key, AES-128
    // ECB with zero padding; optional zlib wraps the ciphertext.
    internal byte[] Key { get; } = CreateKey();
    private static byte[] CreateKey()
    {
        var key = new byte[32];
        Encoding.ASCII.GetBytes(DateTime.UtcNow.AddHours(8).ToString("yyyyMMddHHmmss")).CopyTo(key, 0);
        return key;
    }
    internal byte[] Reply(byte type, byte[] plain, bool compressed)
    {
        using var aes = Aes.Create();
        aes.Key = Key.AsSpan(0, 16).ToArray();
        byte[] padded = new byte[(plain.Length + 15) & ~15];
        plain.CopyTo(padded, 0);
        byte[] body = aes.EncryptEcb(padded, PaddingMode.None);
        if (compressed)
        {
            using var stream = new MemoryStream();
            using (var zlib = new ZLibStream(stream, CompressionLevel.Optimal, true)) zlib.Write(body);
            body = stream.ToArray();
        }
        return Frame(type, body);
    }
    internal static byte[] Frame(byte type, byte[] body)
    {
        var frame = new byte[11 + body.Length];
        frame[0] = 0x7C; frame[1] = type;
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(2), (uint)frame.Length);
        frame[10] = 1; body.CopyTo(frame, 11); return frame;
    }
    internal byte[] ConnectReply()
    {
        using var body = new PacketWriter();
        body.I32(0); body.Bytes(Key);
        return Frame(12, body.ToArray());
    }
}
