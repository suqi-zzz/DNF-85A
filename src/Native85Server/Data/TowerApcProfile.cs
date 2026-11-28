using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record TowerApcProfile(int Floor, byte[] Name, byte Level, byte Job, byte Growth,
    byte[] GuildName, int[] Equipment, int CreatureId)
{
    internal byte[] CreatureName { get; init; } = [];
    internal byte[] Packet()
    {
        using var writer = new PacketWriter();
        writer.Byte(checked((byte)Floor));
        writer.Dstr(Name);
        writer.Byte(Level);
        writer.Byte(Job);
        writer.Byte(Growth);
        writer.Dstr(GuildName);
        writer.I32(0); // DB_TOD_Reset_UserAPC leaves the zero-initialized PvP grade field untouched.
        foreach (int item in Equipment) writer.I32(item);
        writer.Dstr(CreatureName);
        writer.I32(CreatureId);
        writer.Byte(0);
        return writer.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal TowerApcProfile? ReadTowerApc(NativeDespairTower tower, int floor, long now)
    {
        int index = tower.RosterIndex(floor);
        if (index is < 0 or >= 10) return null;
        using var db = Open();
        using var cmd = db.CreateCommand();
        // Index the unfiltered roster before looking up the character. A vacant position owns a floor.
        cmd.CommandText = """
            SELECT c.id,c.account_id,c.name,c.level,c.job,c.grow_type,w.format,w.document
              FROM (SELECT charac_no FROM charac_tower_despair_apc ORDER BY rowid LIMIT 1 OFFSET $offset) r
              JOIN characters c ON c.id=r.charac_no
              JOIN character_world_state w ON w.character_id=c.id
            """;
        cmd.Parameters.AddWithValue("$offset",index);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read() || reader[2] is not byte[] { Length: > 0 } name) return null;
        var state = ReadWorldState(reader,reader.GetInt32(0),reader.GetInt32(1),6);
        var equipment = new int[23];
        foreach (var item in state.Items.Where(i=>i.Location=="equipment"))
        {
            if (item.Slot is >= 0 and <= 9 && item.Avatar is { } avatar &&
                (avatar.ExpiresUtc == 0 || avatar.ExpiresUtc > now)) equipment[item.Slot] = item.ItemId;
            if (item.Slot == 11) equipment[11] = item.ItemId;
        }
        var pet = state.EquippedCreature;
        int creature = pet?.Creature is { Egg:false } companion &&
            (companion.ExpiresAt == 0 || companion.ExpiresAt > now) ? pet.ItemId : 0;
        return new TowerApcProfile(floor,name,reader.GetByte(3),reader.GetByte(4),reader.GetByte(5),state.GuildName,equipment,creature)
            { CreatureName = creature == 0 ? [] : pet!.Creature!.NameBytes };
    }
}
