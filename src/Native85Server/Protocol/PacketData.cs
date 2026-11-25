using System.Buffers.Binary;
using System.Text;

namespace Native85Server.Protocol;

internal sealed class PacketWriter : IDisposable
{
    private readonly MemoryStream _stream = new();
    private readonly BinaryWriter _writer;
    internal PacketWriter() => _writer = new BinaryWriter(_stream, Encoding.UTF8, true);
    internal void Byte(byte value) => _writer.Write(value);
    internal void U16(ushort value) => _writer.Write(value);
    internal void I32(int value) => _writer.Write(value);
    internal void U32(uint value) => _writer.Write(value);
    internal void Float(float value) => _writer.Write(value);
    internal void Double(double value) => _writer.Write(value);
    internal void Bytes(byte[] value) => _writer.Write(value);
    internal void Zeros(int count) => _writer.Write(new byte[count]);
    internal void Dstr(byte[] bytes) { I32(bytes.Length); Bytes(bytes); }
    internal void Ascii(string value) => Dstr(Encoding.ASCII.GetBytes(value));
    internal void FixedAscii(string value, int size)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(value);
        if (bytes.Length >= size) throw new InvalidDataException("固定协议字符串超长。");
        Bytes(bytes); Zeros(size - bytes.Length);
    }
    internal byte[] ToArray() => _stream.ToArray();
    public void Dispose() { _writer.Dispose(); _stream.Dispose(); }
}

internal sealed class PacketReader(byte[] bytes)
{
    internal int Position { get; private set; }
    internal int Remaining => bytes.Length - Position;
    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || count > Remaining) throw new InvalidDataException("协议数据被截断。");
        var span = bytes.AsSpan(Position, count); Position += count; return span;
    }
    internal byte Byte() => Take(1)[0];
    internal ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    internal uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    internal int I32() => unchecked((int)U32());
    internal byte[] Bytes(int count) => Take(count).ToArray();
    internal byte[] Dstr(int maximum)
    {
        int length = I32();
        if (length < 0 || length > maximum) throw new InvalidDataException("协议字符串长度无效。");
        return Bytes(length);
    }
    internal string Ascii(int maximum) => Encoding.ASCII.GetString(Dstr(maximum));
    // Native PacketBuf readers consume their defined fields and do not inspect
    // the bytes added by the block cipher to the frame. Do not invent a zero
    // requirement for those bytes. Frame CRC verification has already covered
    // them, and the largest supported cipher block is sixteen bytes.
    internal void EndWithCipherTail()
    {
        if (Remaining >= 16) throw new InvalidDataException("协议尾部长度超出加密填充范围。");
        Position += Remaining;
    }
}
