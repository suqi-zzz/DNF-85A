using System.Net;

namespace Native85Server.Protocol;

internal sealed record LocalLoginTicket(string Login, byte Age, byte Sex, uint ScriptVersion, uint ClientVersion)
{
    internal static LocalLoginTicket Read(byte[] body, IPAddress peer, int directoryPort)
    {
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();
        if (!IPAddress.IsLoopback(peer)) throw new InvalidDataException("本地票据只接受回环连接。");
        var reader = new PacketReader(body);
        if (reader.U32() > 3600) throw new InvalidDataException("登录 patch-time 无效。");
        string token = reader.Ascii(2048);
        _ = reader.Ascii(23); _ = reader.Ascii(131);
        if (reader.Byte() > 2 || reader.U32() != 8) throw new InvalidDataException("登录口令块布局无效。");
        reader.Bytes(8);
        uint scriptVersion = reader.U32();
        uint clientVersion = reader.U32();
        if (reader.Byte() >= 18) throw new InvalidDataException("登录服务器组无效。");
        reader.U32();
        if (reader.Remaining > 0) reader.Byte();
        reader.EndWithCipherTail();
        string[] fields = token.Split('?');
        if (fields.Length != 16 || fields[0] != "1" || fields[2] != directoryPort.ToString(System.Globalization.CultureInfo.InvariantCulture)
            || !IPAddress.TryParse(fields[1], out var address) || !IPAddress.IsLoopback(address))
            throw new InvalidDataException("仅支持显式本地启动票据，不接受官方远程认证令牌。");
        string login = fields[3];
        if (login.Length is < 1 or > 20 || login.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            || !byte.TryParse(fields[8], out byte age) || age > 100
            || !byte.TryParse(fields[9], out byte sex) || sex > 2)
            throw new InvalidDataException("本地启动身份字段无效。");
        return new LocalLoginTicket(login, age, sex, scriptVersion, clientVersion);
    }
}
