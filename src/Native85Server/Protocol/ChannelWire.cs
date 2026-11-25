using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Native85Server.Protocol;

internal sealed class ChannelWire
{
    // Direct 85A channel/legacy_codec.cpp: 32-byte transmitted key, AES-128
    // ECB with zero padding; optional zlib wraps the ciphertext.
    private readonly object _gate = new();
    private readonly TimeProvider _time;
    private byte[] _key;
    private DateOnly _day;

    internal ChannelWire(TimeProvider time)
    {
        _time = time;
        var now = _time.GetUtcNow().ToOffset(TimeSpan.FromHours(8));
        _day = DateOnly.FromDateTime(now.DateTime);
        _key = CreateKey(now);
    }

    private static byte[] CreateKey(DateTimeOffset now)
    {
        var key = new byte[32];
        Encoding.ASCII.GetBytes(now.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(key, 0);
        return key;
    }
    internal void RotateIfDue()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow().ToOffset(TimeSpan.FromHours(8));
            var day = DateOnly.FromDateTime(now.DateTime);
            if (_day == day) return;
            _key = CreateKey(now);
            _day = day;
        }
    }
    internal byte[] Reply(byte type, byte[] plain, bool compressed)
    {
        using var aes = Aes.Create();
        lock (_gate) aes.Key = _key.AsSpan(0, 16).ToArray();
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
    internal byte[] ConnectReply(byte[] challenge)
    {
        if (challenge.Length is not (16 or 32))
            throw new InvalidDataException("频道 CONNECT 长度无效。");
        byte[] key;
        lock (_gate) key = _key;
        using var aes = Aes.Create();
        aes.Key = key.AsSpan(0,16).ToArray();
        bool matches = aes.DecryptEcb(challenge,PaddingMode.None).AsSpan().StartsWith("dnf_game"u8);
        using var body = new PacketWriter();
        body.I32(matches ? 1 : 0);
        if (matches) body.Zeros(32);
        else body.Bytes(key);
        return Frame(12, body.ToArray());
    }
}
