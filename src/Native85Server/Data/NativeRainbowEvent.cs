using Microsoft.Data.Sqlite;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeRainbowReward(int LowerBound, int ItemId, int Count);

internal sealed class NativeRainbowRewards
{
    internal const string Resource = "event/2013_rainbowsnakeevent.evt";
    private readonly Dictionary<int, NativeRainbowReward[]> _steps = [];

    internal NativeRainbowRewards(NativePvfArchive archive)
    {
        var tokens = archive.Tokens(Resource);
        int at = 0;
        int ReadInt() => at < tokens.Count ? tokens[at++].ScanInt(Resource)
            : throw new InvalidDataException($"彩虹活动奖励段截断：{Resource}");
        while (at < tokens.Count)
        {
            if (tokens[at++] is not { Type: 5, Text: "[step]" }) continue;
            int number = ReadInt();
            var entries = new List<NativeRainbowReward>();
            while (at < tokens.Count && tokens[at].Type is 2 or 3 or 4)
                entries.Add(new(ReadInt(), ReadInt(), ReadInt()));
            entries.Sort((a, b) => a.LowerBound.CompareTo(b.LowerBound));
            if (number is < 1 or > 8 || entries.Count != (number == 8 ? 1 : 9) || entries[0].LowerBound != 0
                || entries.Any(e => e.LowerBound is < 0 or >= 100 || e.ItemId <= 0 || e.Count <= 0)
                || entries.DistinctBy(e => e.LowerBound).Count() != entries.Count || !_steps.TryAdd(number, entries.ToArray()))
                throw new InvalidDataException($"彩虹活动第 {number} 阶段奖励无效：{Resource}");
        }
        if (_steps.Count != 8) throw new InvalidDataException($"彩虹活动阶段数量无效：{Resource}");
    }

    internal NativeRainbowReward Select(int step, int roll)
    {
        if (roll is < 0 or >= 100) throw new ArgumentOutOfRangeException(nameof(roll));
        return _steps[step].Last(entry => entry.LowerBound <= roll);
    }
}

internal sealed partial class LocalStore
{
    // The native event-history database keys type 15 by member ID across all characters.
    internal (byte Stage, ushort Points) GetRainbowPoints(int accountId)
    {
        using var db = Open();
        return GetRainbowPoints(db, null, accountId);
    }

    private static (byte Stage, ushort Points) GetRainbowPoints(SqliteConnection db, SqliteTransaction? tx, int accountId)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT history_1,history_2 FROM event_ingame_history WHERE m_id=$account AND type=15";
        cmd.Parameters.AddWithValue("$account", accountId);
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return (0, 0);
        return ((byte)Math.Clamp(row.GetInt64(0), 0, 8), (ushort)Math.Clamp(row.GetInt64(1), 0, 200));
    }

    internal bool ChangeRainbowPoints(int accountId, short delta)
    {
        if (delta is not (-30 or -1 or 1 or 30)) return false;
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO event_ingame_history(m_id,type,history_1,history_2)
            VALUES ($account,15,0,max(0,$delta))
            ON CONFLICT(m_id,type) DO UPDATE SET
                history_1=max(0,min(8,history_1)),
                history_2=max(0,min(200,max(0,min(200,history_2))+$delta))
            """;
        cmd.Parameters.AddWithValue("$account", accountId);
        cmd.Parameters.AddWithValue("$delta", delta);
        return cmd.ExecuteNonQuery() == 1;
    }

    internal (LoadedCharacter Owner, byte Error, int[] Slots, bool CreatureInventory) ClaimRainbowReward(
        int accountId, int characterId, CharacterTemplate template, NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, resources.Archive);
            var gauge = GetRainbowPoints(db, tx, accountId);
            if (gauge.Points != 200 || gauge.Stage >= 8) return (owner, 1, [], false);
            int step = gauge.Stage + 1;
            var reward = resources.RainbowRewards.Select(step, step == 8 ? 0 : NativeLibcRandom.Shared.NextInt31() % 100);
            var items = NativeItemCatalog.For(resources.Archive);
            if (!items.Contains(reward.ItemId)) return (owner, 1, [], false);
            var def = items.Get(reward.ItemId);
            bool creature = def.EquipmentSlot == 23;
            if (step == 8 && !creature) return (owner, 1, [], false);
            WorldState updated;
            int[] slots;
            if (creature)
            {
                int slot;
                (updated, slot) = InsertRewardCreature(db, tx, owner.State, def, characterId, resources);
                if (slot < 0) return (owner, 1, [], false);
                slots = [slot];
            }
            else if (def.IsSupportedCreatureSupply)
            {
                if (reward.Count > def.StackLimit) return (owner, 1, [], false);
                var feed = NativeItemFactory.Standalone.CreateDefault(def, reward.Count, 0);
                if (!TryInsertCreatureSupply(owner.State, feed, def, out updated, out int slot))
                    return (owner, 1, [], false);
                slots = [slot];
            }
            else
            {
                if (!TryInsertNativeItems(owner.State, [(def.Id, def.Stackable ? reward.Count : 1)], items, out var inserted))
                    return (owner, 1, [], false);
                updated = inserted.State;
                slots = inserted.Changed.Select(row => row.Slot).ToArray();
            }
            ValidateWorldState(owner.Character, updated);
            SaveWorldAndItems(db, tx, characterId, updated);
            using var advance = db.CreateCommand(); advance.Transaction = tx;
            advance.CommandText = "UPDATE event_ingame_history SET history_1=$stage, history_2=0 WHERE m_id=$id AND type=15";
            advance.Parameters.AddWithValue("$stage", step); advance.Parameters.AddWithValue("$id", accountId);
            if (advance.ExecuteNonQuery() != 1) throw new InvalidDataException("彩虹活动领奖缺少账号进度。");
            tx.Commit();
            return (owner with { State = updated }, 0, slots, creature || def.IsSupportedCreatureSupply);
        }
    }

    private (WorldState State, int Slot) InsertRewardCreature(SqliteConnection db, SqliteTransaction tx,
        WorldState state, NativeItemDefinition def, int characterId, NativePvfResources resources)
    {
        int slot = Enumerable.Range(0, 140).FirstOrDefault(i => !state.Items.Any(item => item.Location == "creature" && item.Slot == i), -1);
        if (slot < 0) return (state, -1);
        bool egg = def.CreatureSubtype != 0;
        if (!egg) _ = NativeCreatureCatalog.For(resources.Archive).Get(def.CreatureSpecies);
        using var allocate = db.CreateCommand(); allocate.Transaction = tx;
        allocate.CommandText = "INSERT INTO creature_item_ids(charac_no) VALUES ($id) RETURNING ui_id";
        allocate.Parameters.AddWithValue("$id", characterId);
        int uid = checked((int)(long)allocate.ExecuteScalar()!);
        long expiry = def.PeriodDays != 0 ? _clock.GetUtcNow().ToUnixTimeSeconds() + def.PeriodDays * 86400L : def.ExpirationDate;
        var item = new WorldItem("creature", slot, def.Id, 1, def.Durability, false, 1)
        {
            AdditionalInfo = uid, SealState = def.AttachType == "[sealing]" ? (byte)1 : (byte)0,
            Creature = new(egg, 100, 0, expiry)
        };
        return (state with { Items = [..state.Items, item] }, slot);
    }
}
