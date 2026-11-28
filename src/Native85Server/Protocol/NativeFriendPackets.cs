using Native85Server.Data;

namespace Native85Server.Protocol;

internal static class NativeFriendPackets
{
    internal static byte[] Result(NativeMailRecipient target, bool added, byte channel)
    {
        using var w = new PacketWriter();
        var character = target.Character;
        w.Byte(1); w.Dstr(character.Name);
        if (added)
        {
            w.Byte(character.Level); w.Byte(character.Job); w.Byte(character.GrowType);
            w.I32(character.Id); w.Byte(target.Sex); w.Byte(channel);
        }
        return w.ToArray();
    }

    internal static byte[] List(IReadOnlyList<NativeFriend> friends, Func<int, byte> channelOf)
    {
        using var w = new PacketWriter();
        w.Byte(checked((byte)friends.Count));
        foreach (var friend in friends)
        {
            byte channel = channelOf(friend.CharacterId);
            bool online = channel != byte.MaxValue;
            w.Byte(channel); w.Byte((byte)(online && friend.Blocked ? 1 : 0)); w.Byte((byte)(online ? 1 : 0));
            w.Bytes(friend.Name); w.Zeros(checked(30 - friend.Name.Length));
            w.U16(friend.Level); w.Byte(friend.Job); w.Byte(friend.GrowType); w.I32(friend.CharacterId); w.Byte(friend.Sex);
        }
        return w.ToArray();
    }
}
