using System.Collections.Frozen;
using System.Text;

namespace Native85Server.Data;

// Fixed Siroco directory, including the VM's active zombie1 game channel.
internal static class LocalChannelTable
{
    private static readonly (string Key, int NameId, int[] Dungeons)[] Groups =
    [
        ("[Alfhlyra]", 4, [31, 32, 34, 35, 36, 37]),
        ("[ancient]", 8, [33, 200, 201, 202, 203, 204, 205, 206, 1500, 1501, 1502, 1504, 1506, 1507]),
        ("[Antwer]", 11, [80, 81, 82, 83, 84, 85, 88, 89]),
        ("[behemoth]", 3, [21, 22, 23, 24, 25, 26, 27, 90, 91]),
        ("[deathtower]", 7, [11000, 11001, 11006, 11007, 11008]),
        ("[elven_guard]", 0, [1, 2]),
        ("[Fortress]", 9, [60, 61]),
        ("[Hall]", 10, [110, 111, 112]),
        ("[granfloris]", 1, [1, 2, 3, 4, 5, 6, 7, 8, 9, 1000]),
        ("[impossible]", 12, [62, 63, 64, 65, 66, 67]),
        ("[north_myre]", 5, [50, 51, 52, 53]),
        ("[seatrain]", 13, [86, 87, 92, 93]),
        ("[sky_catle]", 2, [11, 12, 13, 14, 15, 17, 18]),
        ("[stormpass]", 6, [40, 41, 42, 43, 44, 45, 140, 141]),
        ("[dragonroad]", 14, []),
        ("[timedoor]", 15, [70, 71, 72, 73, 74, 75, 76, 77]),
        ("[powerstation]", 16, [101, 102, 103, 104]),
        ("[zombie]", 18, [3100, 3101]),
    ];
    private static readonly IReadOnlyList<float> Weights = Array.AsReadOnly(new float[10]);
    internal static IReadOnlyList<ChannelDefinition> Channels { get; } = Array.AsReadOnly<ChannelDefinition>(
    [
        Row(1, "channel_info_cname_508", 11, "[deathtower]", 0),
        Row(6, "channel_info_cname_6", 3, "[none]", 0),
        Row(11, "channel_info_cname_11", 0, "[granfloris]", 5),
        Row(12, "channel_info_cname_21", 0, "[sky_catle]", 3),
        Row(13, "channel_info_cname_31", 0, "[behemoth]", 2),
        Row(14, "channel_info_cname_41", 0, "[Alfhlyra]", 2),
        Row(15, "channel_info_cname_61", 0, "[stormpass]", 2),
        Row(16, "channel_info_cname_81", 0, "[Hall]", 2),
        Row(17, "channel_info_cname_71", 0, "[Fortress]", 2),
        Row(18, "channel_info_cname_51", 0, "[north_myre]", 2),
        Row(19, "channel_info_cname_91", 0, "[Antwer]", 2),
        Row(20, "channel_info_cname_111", 0, "[seatrain]", 2),
        Row(21, "channel_info_dname_15", 0, "[timedoor]", 2),
        Row(22, "channel_info_dname_16", 0, "[powerstation]", 2),
        Row(23, "channel_info_cname_121", 0, "[ancient]", 2),
        Row(24, "channel_info_cname_101", 0, "[impossible]", 2),
        Row(52, "channel_info_cname_505", 13, "[none]", 0),
        Row(53, "channel_info_cname_501", 8, "[none]", 0),
        Row(54, "channel_info_cname_502", 8, "[none]", 0),
        Row(55, "channel_info_cname_503", 8, "[none]", 0),
        Row(56, "channel_info_cname_504", 8, "[none]", 0),
        // The VM hosts fair practice in a separate group. Keep the local character and port in Siroco.
        Row(161, "channel_info_cname_731", 16, "[none]", 0) with {LocalFreeArenaGradeLimit=NativePvpGrades.MaximumDisplayGrade},
        Row(186, "channel_info_cname_171", 19, "[zombie]", 0),
    ]);

    internal static byte[] Script { get; } = Export();

    private static ChannelDefinition Row(int id, string name, int environment, string group, int bonus) =>
        new(ChannelCatalog.ActiveServerGroup, id, name, environment, group, bonus, Weights)
        {
            BonusDungeons = group == "[none]" ? FrozenSet<int>.Empty
                : Groups.Single(entry => entry.Key == group).Dungeons.ToFrozenSet()
        };

    private static byte[] Export()
    {
        var text = new StringBuilder();
        foreach (var group in Groups)
        {
            text.Append("\n[dungeon]\n`").Append(group.Key).Append("`\n`<4::channel_info_dname_")
                .Append(group.NameId).Append(">`\n");
            foreach (int dungeon in group.Dungeons) text.Append(dungeon).Append('\n');
            text.Append("\n[/dungeon]\n");
        }
        text.Append("\n[server]\n").Append(ChannelCatalog.ActiveServerGroup).Append('\n');
        foreach (var channel in Channels) ChannelScript.AppendRow(text, channel, 4);
        text.Append("\n[/server]\n");
        return Encoding.ASCII.GetBytes(text.ToString());
    }
}
