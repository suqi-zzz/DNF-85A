using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Native85Server.Protocol;

/// <summary>85A Cipher, PacketBuf and per-connection PISenderManager C ABI.</summary>
internal sealed class GameWire : IDisposable
{
    private static readonly Lazy<byte[]> Keys = new(CreateKeys);
    private static readonly uint[] CrcTable = MakeCrcTable();
    private readonly IntPtr _context;
    private bool _disposed;
    [DllImport("native85_cipher", CallingConvention = CallingConvention.Cdecl)] private static extern int native85_key_length();
    [DllImport("native85_cipher", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr native85_create(byte[] key, int length);
    [DllImport("native85_cipher", CallingConvention = CallingConvention.Cdecl)] private static extern void native85_destroy(IntPtr context);
    [DllImport("native85_cipher", CallingConvention = CallingConvention.Cdecl)] private static extern int native85_transform(IntPtr context, int id, int decrypt, byte[] input, int length, byte[] output, int capacity);
    [DllImport("native85_cipher", CallingConvention = CallingConvention.Cdecl)] private static extern uint native85_send_hash(IntPtr context, byte[] body, uint length, int reset);
    internal static byte[] KeyMaterial => (byte[])Keys.Value.Clone();
    internal GameWire()
    {
        _context = native85_create(Keys.Value, Keys.Value.Length);
        if (_context == IntPtr.Zero) throw new InvalidDataException("85A 加密初始化失败。");
    }
    private static byte[] CreateKeys()
    {
        int size = native85_key_length();
        if (size != 334) throw new InvalidDataException("85A 原始密钥总长度不符。");
        byte[] keys = RandomNumberGenerator.GetBytes(size);
        keys.AsSpan(0, 4).Clear(); // Valid graph-0 rotation count 0; XOR key remains random.
        return keys;
    }
    internal byte[] Transform(ushort id, byte[] body, bool decrypt)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        byte[] output = new byte[body.Length + 32];
        int length = native85_transform(_context, id, decrypt ? 1 : 0, body, body.Length, output, output.Length);
        if (length < 0 || length > output.Length || (body.Length > 0 && length == 0))
            throw new InvalidDataException($"85A 加密块失败：id={id} code={length}");
        Array.Resize(ref output, length); return output;
    }
    internal byte[] Decode(ClientPacketHeader header, byte[] encrypted)
    {
        byte[] plain = Transform(header.Type, encrypted, true);
        byte[] checkedBytes = new byte[2 + plain.Length];
        BinaryPrimitives.WriteUInt16LittleEndian(checkedBytes, header.Sequence);
        plain.CopyTo(checkedBytes, 2);
        if ((byte)Crc(checkedBytes) != (byte)header.Checksum)
            throw new InvalidDataException($"85A C2S CRC 不符：id={header.Type} seq={header.Sequence}");
        return plain;
    }
    // PacketBuf::finalize produces the whole logical packet consumed by the SDK.
    // It has no per-connection state. Both checksums cover payload bytes only.
    internal static byte[] FinalizePacket(byte packetClass, ushort id, byte[] payload)
    {
        byte[] plain = AppendPayloadHash(payload);
        byte[] body = CompressIfRequired(id, plain);
        uint checksum = Crc(plain);
        return Frame(packetClass, id, body, checksum, ReferenceEquals(plain, body) ? checksum : Crc(body));
    }

    private static byte[] AppendPayloadHash(byte[] payload)
    {
        byte[] body = payload;
        if (body.Length is > 0 and <= 400)
        {
            byte[] hash = MD5.HashData(body);
            body = new byte[payload.Length + 4]; payload.CopyTo(body, 0);
            body[^4] = (byte)(hash[0] ^ hash[8] ^ hash[10] ^ hash[13] ^ 0x81);
            body[^3] = (byte)(hash[1] ^ hash[5] ^ hash[12] ^ hash[9] ^ 0x78);
            body[^2] = (byte)(hash[2] ^ hash[14] ^ hash[4] ^ hash[6] ^ 0x1A);
            body[^1] = (byte)(hash[3] ^ hash[11] ^ hash[7] ^ hash[15] ^ 0xBF);
        }
        return body;
    }

    private static byte[] CompressIfRequired(ushort id, byte[] body)
    {
        if (id is not (2 or 9 or 87)) return body;
        using var stream = new MemoryStream();
        using (var zlib = new ZLibStream(stream, CompressionLevel.Optimal, true)) zlib.Write(body);
        return stream.ToArray();
    }

    internal byte[] Encode(byte packetClass, ushort id, byte[] payload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        byte[] body = CompressIfRequired(id, AppendPayloadHash(payload));
        bool hello = packetClass == 0 && id == (ushort)NotificationType.ENUM_NOTIPACKET_CHANNELINFO;
        if (hello)
        {
            if (ReferenceEquals(body, payload)) body = payload.ToArray();
            // Encryption::Encrypt(seed=0) derives BOTH fields from 71646901.
            // 0x04453EB5 gives mask B5 and rotate count 6, not 3.
            const uint initialValue = 71646901;
            const byte mask = unchecked((byte)initialValue);
            const int shift = (int)((initialValue >> 8) & 7);
            for (int i = 0; i < body.Length; i++)
            { byte b = (byte)(body[i] ^ mask); body[i] = (byte)((b >> shift) | (b << (8 - shift))); }
        }
        else body = Transform(id, body, false);
        uint crc = Crc(body);
        uint pi = native85_send_hash(_context, body, (uint)body.Length, hello ? 1 : 0);
        return Frame(packetClass, id, body, crc, (pi << 8) | (crc & 255));
    }

    // CUser::AntibotSend and Inter_Antibot_SendBufferClient use finalize(false).
    // The SDK owns the payload transform. Only the outer packet advances the PI sender.
    internal byte[] EncodeSdkNotification(NotificationType type, byte[] payload)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (type is not (NotificationType.ENUM_NOTIPACKET_DPROTO or NotificationType.ENUM_NOTIPACKET_ANTIBOT))
            throw new ArgumentOutOfRangeException(nameof(type));
        byte[] frame = FinalizePacket(0, (ushort)type, payload);
        byte[] body = frame[15..];
        uint pi = native85_send_hash(_context, body, (uint)body.Length, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(11), (pi << 8) | frame[11]);
        return frame;
    }

    private static byte[] Frame(byte packetClass, ushort id, byte[] body, uint firstChecksum, uint secondChecksum)
    {
        byte[] frame = new byte[15 + body.Length]; frame[0] = packetClass;
        BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(1), id);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(3), (uint)frame.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(7), firstChecksum);
        BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(11), secondChecksum);
        body.CopyTo(frame, 15); return frame;
    }
    internal static uint Crc(ReadOnlySpan<byte> bytes)
    {
        uint value = uint.MaxValue;
        foreach (byte b in bytes) value = (value >> 8) ^ CrcTable[(byte)(value ^ b)];
        value = ~value;
        byte folded = (byte)(value ^ (value >> 8) ^ (value >> 16) ^ (value >> 24) ^ 0x18);
        return (value & 0xFFFFFF00) | folded;
    }
    private static uint[] MakeCrcTable()
    {
        var table = new uint[256]; uint value = 1;
        for (uint bit = 128; bit != 0; bit >>= 1)
        {
            value = (value >> 1) ^ ((value & 1) != 0 ? 0x4DB89129u : 0);
            for (uint i = 0; i < 256; i += bit * 2) table[i + bit] = value ^ table[i];
        }
        return table;
    }
    public void Dispose()
    {
        if (_disposed) return; _disposed = true; native85_destroy(_context);
    }
}
