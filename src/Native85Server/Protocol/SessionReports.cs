using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Native85Server.Protocol;

internal readonly record struct CharacterStatistics(int HpConsumed, int Hits, int AverageDamage,
    int MpConsumed, int HpRecovered, int MpRecovered);
internal sealed record PlayResultReport(byte ReportKind, ushort ShotCount, (ushort Shots, uint Value, byte Auxiliary)[] Members,
    byte RankPoint, int ClaimedBossClear, int ReportValue, int[] Integrity, byte Mode);
internal readonly record struct TownPositionRequest(ushort X, ushort Y, byte Direction, ushort Context);
internal readonly record struct NativeUdpReport(byte NatType, uint InnerIp, uint ExternalIp, ushort Port, uint Mtu);
internal readonly record struct TownAreaRequest(byte Village, byte Area, ushort X, ushort Y, byte Direction,
    ushort GateVillage, ushort GateArea);

internal static class SessionReports
{
    internal static NativeUdpReport ReadUdpAddress(byte[] body)
    {
        var reader = new PacketReader(body);
        var reported = new NativeUdpReport(reader.Byte(), reader.U32(), reader.U32(), reader.U16(), reader.U32());
        _ = reader.Dstr(64);
        reader.EndWithCipherTail();
        return reported;
    }

    internal static bool RequiresProxyLookup(uint reported, IPAddress peer)
    {
        if (peer.IsIPv4MappedToIPv6) peer = peer.MapToIPv4();
        if (peer.AddressFamily != AddressFamily.InterNetwork) return true;
        uint remote = BinaryPrimitives.ReadUInt32BigEndian(peer.GetAddressBytes());
        // Native checkDenyIP compares the first three octets and exempts first octet zero.
        if ((reported >> 24) == 0 || (remote >> 24) == 0 || (reported >> 8) == (remote >> 8))
            return false;
        if (!IPAddress.IsLoopback(peer)) return true;

        // In the standalone setup the TCP peer is loopback, but the same client's
        // UDP socket can be bound to a unicast address on another local adapter.
        try
        {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (adapter.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var unicast in adapter.GetIPProperties().UnicastAddresses)
                {
                    var address = unicast.Address;
                    if (address.AddressFamily == AddressFamily.InterNetwork
                        && BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes()) == reported)
                        return false;
                }
            }
        }
        catch (NetworkInformationException) { return true; }
        return true;
    }

    internal static uint[] ReadQuestNotify(byte[] body)
    {
        var reader = new PacketReader(body);
        byte count = reader.Byte();
        if (count >= 6) throw new InvalidDataException("CMD504 quest-notify count exceeds the native five-item limit.");
        var result = new uint[10];
        for (int index = 0; index < count; index++) result[index] = reader.U32();
        reader.EndWithCipherTail();
        return result;
    }

    internal static TownAreaRequest TownArea(byte[] body)
    {
        // DisPatcher_SetArea::read's historical field names are misleading:
        // GameWorld::move_area receives village, area, X, Y, direction.
        var r = new PacketReader(body);
        var request = new TownAreaRequest(r.Byte(), r.Byte(), r.U16(), r.U16(), r.Byte(), r.U16(), r.U16());
        r.EndWithCipherTail(); return request;
    }
    internal static TownPositionRequest TownPosition(byte[] body)
    {
        var r = new PacketReader(body); var request = new TownPositionRequest(r.U16(), r.U16(), r.Byte(), r.U16());
        r.EndWithCipherTail(); return request;
    }
    internal static ushort SecurityStatus(byte[] body)
    {
        var r = new PacketReader(body); ushort status = r.U16(); r.EndWithCipherTail(); return status;
    }
    internal static byte EquipmentUse(byte[] body)
    {
        var r = new PacketReader(body); byte slot = r.Byte(); r.EndWithCipherTail(); return slot;
    }
    internal static CharacterStatistics Statistics(byte[] body)
    {
        var r = new PacketReader(body);
        var report = new CharacterStatistics(r.I32(), r.I32(), r.I32(), r.I32(), r.I32(), r.I32());
        r.EndWithCipherTail(); return report;
    }
    internal static PlayResultReport PlayResult(byte[] body)
    {
        // Current 85A sub_AD8A40, confirmed against the repaired native
        // DisPatcher_SetPlayResult. Each member contributes seven bytes.
        var r = new PacketReader(body);
        byte kind = r.Byte(); ushort shots = r.U16(); byte count = r.Byte();
        // The native dispatcher requires these two fixed guard fields and
        // accepts up to the four CParty result slots in the variable list.
        if (kind != 1 || shots != 1 || count > 4)
            throw new InvalidDataException("副本结果报告头或成员数量不符合原生校验。");
        var members = new (ushort, uint, byte)[count];
        for (int i = 0; i < count; i++) members[i] = (r.U16(), r.U32(), r.Byte());
        byte rank = r.Byte(); int boss = r.I32(), value = r.I32();
        var integrity = new int[5]; for (int i = 0; i < integrity.Length; i++) integrity[i] = r.I32();
        byte mode = r.Byte(); r.EndWithCipherTail();
        return new(kind, shots, members, rank, boss, value, integrity, mode);
    }
}
