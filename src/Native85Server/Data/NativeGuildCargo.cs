using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record GuildCargoTransfer(byte Space, short Slot, int Item, int Quantity, ushort CargoSlot)
{
    internal static GuildCargoTransfer Deposit(byte[] bytes)
    {
        var r = new PacketReader(bytes);
        var value = new GuildCargoTransfer(r.Byte(), unchecked((short)r.U16()), r.I32(), r.I32(), r.U16());
        r.EndWithCipherTail();
        return value;
    }

    internal static GuildCargoTransfer Withdraw(byte[] bytes)
    {
        var r = new PacketReader(bytes);
        ushort slot = r.U16(); int id = r.I32(), quantity = r.I32();
        var value = new GuildCargoTransfer(r.Byte(), -1, id, quantity, slot);
        r.EndWithCipherTail();
        return value;
    }
}

internal sealed record GuildCargoTransferResult(byte Error, LoadedCharacter? Owner = null, int CargoSlot = -1,
    int InventorySlot = -1, int Value = 0);

internal sealed record GuildCargoMove(ushort From, int FromItem, ushort To, int ToItem)
{
    internal static GuildCargoMove Read(byte[] bytes)
    {
        var reader = new PacketReader(bytes);
        var move = new GuildCargoMove(reader.U16(), reader.I32(), reader.U16(), reader.I32());
        reader.EndWithCipherTail();
        return move;
    }

    internal byte[] Reply(byte error)
    {
        using var w = new PacketWriter();
        w.Byte(error == 0 ? (byte)1 : (byte)0);
        if (error != 0) w.Byte(error);
        w.U16(From); w.U16(To);
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    private static (byte Error,int Guild,int Capacity,int Grade) CargoAccess(SqliteCommand cmd, int characterId)
    {
        cmd.CommandText = """
            SELECT m.guild_id,a.capacity,m.grade FROM native_guild_roles m
            LEFT JOIN native_guild_agit a ON a.guild_id=m.guild_id WHERE m.character_id=$role
            """;
        cmd.Parameters.AddWithValue("$role", characterId);
        using var member = cmd.ExecuteReader();
        if (!member.Read()) return (100,0,0,0);
        if (member.IsDBNull(1)) return (181,0,0,0);
        return (0,member.GetInt32(0),member.GetInt32(1),member.GetInt32(2));
    }
    internal byte[] GuildCargo(int characterId)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var (error, guild, capacity, grade) = CargoAccess(cmd, characterId);
        if (error != 0) return [0, error];
        if (grade is not (1 or 2 or 3)) return [0,36];
        cmd.CommandText = "SELECT slot,record FROM native_guild_cargo WHERE guild_id=$guild ORDER BY slot";
        cmd.Parameters.AddWithValue("$guild", guild);
        using var contents = new PacketWriter();
        ushort count = 0;
        using (var rows = cmd.ExecuteReader())
        {
            while (rows.Read())
            {
                byte[] item = (byte[])rows[1];
                if (BinaryPrimitives.ReadUInt32LittleEndian(item.AsSpan(1)) == 0) continue;
                contents.U16(checked((ushort)rows.GetInt32(0)));
                contents.Bytes(item);
                count++;
            }
        }
        using var result = new PacketWriter();
        result.Byte(1); result.I32(capacity); result.U16(count); result.Bytes(contents.ToArray());
        return result.ToArray();
    }

    internal byte[] GuildCargoHistory(int characterId)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: true);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var access = CargoAccess(cmd, characterId);
        if (access.Error != 0) return [0, access.Error];
        if (access.Grade is not (1 or 2 or 3)) return [0, 36];
        cmd.CommandText = """
            SELECT created,behavior,name,item,quantity,options FROM native_guild_cargo_log
            WHERE guild_id=$guild ORDER BY id DESC LIMIT 50
            """;
        cmd.Parameters.AddWithValue("$guild", access.Guild);
        using var entries = new PacketWriter();
        int count = 0;
        using var rows = cmd.ExecuteReader();
        while (rows.Read())
        {
            byte[] name = (byte[])rows[2];
            if (name.Length >= 30) throw new InvalidDataException("仓库历史的角色姓名超过客户端字段宽度。");
            entries.U32(checked((uint)rows.GetInt64(0)));
            entries.Byte(rows.GetByte(1)); entries.Bytes(name); entries.Zeros(30 - name.Length);
            entries.I32(rows.GetInt32(3)); entries.I32(rows.GetInt32(4)); entries.Bytes((byte[])rows[5]);
            count++;
        }
        using var reply = new PacketWriter();
        reply.Byte(1); reply.I32(count); reply.Bytes(entries.ToArray());
        return reply.ToArray();
    }

    internal byte MoveGuildCargo(int characterId, GuildCargoMove move)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var access = CargoAccess(cmd, characterId);
        if (access.Error != 0) return access.Error;
        if (access.Grade is not (1 or 2 or 3)) return 36;
        if (move.From == move.To || move.From >= access.Capacity || move.To >= access.Capacity) return 196;
        cmd.Parameters.AddWithValue("$guild", access.Guild);
        cmd.Parameters.AddWithValue("$from", move.From);
        cmd.Parameters.AddWithValue("$to", move.To);
        cmd.CommandText = "SELECT slot,record,document FROM native_guild_cargo WHERE guild_id=$guild AND slot IN ($from,$to)";
        byte[]? from = null, to = null;
        string? fromDocument = null, toDocument = null;
        using (var rows = cmd.ExecuteReader())
            while (rows.Read())
            {
                var document = rows.IsDBNull(2) ? null : rows.GetString(2);
                if (rows.GetInt32(0) == move.From) (from, fromDocument) = ((byte[])rows[1], document);
                else (to, toDocument) = ((byte[])rows[1], document);
            }
        static int Key(byte[]? record) => record == null ? 0 : BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(1));
        if (Key(from) != move.FromItem || Key(to) != move.ToItem) return 202;
        cmd.CommandText = "DELETE FROM native_guild_cargo WHERE guild_id=$guild AND slot IN ($from,$to)";
        cmd.ExecuteNonQuery();
        cmd.CommandText = "INSERT INTO native_guild_cargo(guild_id,slot,record,document) VALUES($guild,$slot,$record,$doc)";
        var slot = cmd.Parameters.Add("$slot", SqliteType.Integer);
        var item = cmd.Parameters.Add("$record", SqliteType.Blob);
        var doc = cmd.Parameters.Add("$doc", SqliteType.Text);
        void Place(ushort target, byte[]? record, string? document)
        {
            if (record == null) return;
            slot.Value = target;
            item.Value = record;
            doc.Value = (object?)document ?? DBNull.Value;
            cmd.ExecuteNonQuery();
        }
        Place(move.To, from, fromDocument);
        Place(move.From, to, toDocument);
        tx.Commit();
        return 0;
    }

    private static byte[] CargoRecord(WorldItem item)
    {
        using var w = new PacketWriter();
        w.Byte(0); w.I32(item.ItemId); w.Byte(item.Attributes); w.I32(item.WireAddInfo);
        w.U16(checked((ushort)item.Durability)); w.I32(item.Enchantment); w.Byte(item.AmplifyType); w.U16(item.AmplifyValue);
        w.I32(item.Identity?.ServerId ?? 0); w.I32(item.Identity?.CreatedUtc ?? 0); w.U16(item.Identity?.Sequence ?? 0);
        if (item.RandomOptions is { } options)
        {
            options.First.Write(w); options.Second.Write(w); options.Third.Write(w);
            w.Byte(options.InitialSeed); options.Changed.Write(w); w.Byte(options.ChangedSeed);
        }
        else w.Zeros(14);
        w.Zeros(10);
        return w.ToArray();
    }

    internal (byte Error, LoadedCharacter? Owner, short MaterialSlot) UpgradeGuildCargo(LocalCharacter role,
        NativePvfResources resources, int? displayedCapacity)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var access = CargoAccess(cmd, role.Id);
        if (access.Error != 0) return (access.Error,null,-1);
        if (access.Grade != 1) return (36,null,-1);
        if (displayedCapacity != access.Capacity || !resources.GuildGrowth.CargoUpgrades.TryGetValue(access.Capacity, out var cost))
            return (1,null,-1);
        cmd.Parameters.AddWithValue("$guild", access.Guild);
        cmd.CommandText = "SELECT points FROM native_guild_war_points WHERE guild_id=$guild";
        if (Convert.ToInt64(cmd.ExecuteScalar()) < cost.WarPoints) return (179,null,-1);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var material = owner.State.Items.Where(i=>i.Location=="main" && i.ItemId==3261).MinBy(i=>i.Slot);
        if (cost.Materials > 0 && (material == null || !material.Stackable || material.Count < cost.Materials))
            return (185,null,-1);
        cmd.CommandText = "SELECT fund FROM native_guild_finance WHERE guild_id=$guild";
        if (Convert.ToInt64(cmd.ExecuteScalar()) < cost.Fund) return (186,null,-1);
        if (cost.Materials > 0)
        {
            var state = owner.State with { Items = owner.State.Items.Where(i=>i != material || i.Count > cost.Materials)
                .Select(i=>i == material ? i with {Count=i.Count-cost.Materials} : i).ToArray() };
            ValidateWorldState(role,state);
            SaveWorldAndItems(db,tx,role.Id,state);
            owner = owner with {State=state};
        }
        cmd.Parameters.AddWithValue("$slots",cost.Slots);
        cmd.Parameters.AddWithValue("$points",cost.WarPoints);
        cmd.Parameters.AddWithValue("$fund",cost.Fund);
        cmd.CommandText = """
            UPDATE native_guild_agit SET capacity=capacity+$slots WHERE guild_id=$guild;
            UPDATE native_guild_war_points SET points=points-$points WHERE guild_id=$guild;
            UPDATE native_guild_finance SET fund=fund-$fund WHERE guild_id=$guild
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
        return (0,owner,cost.Materials > 0 ? checked((short)material!.Slot) : (short)-1);
    }

    internal GuildCargoTransferResult TransferGuildItem(LocalCharacter role, NativePvfResources resources,
        GuildCargoTransfer request, bool deposit)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        var access = CargoAccess(cmd, role.Id);
        if (access.Error != 0) return new(access.Error);
        if (access.Grade is not (1 or 2 or 3)) return new(36);
        if (request.CargoSlot >= access.Capacity) return new(196);
        var catalog = NativeItemCatalog.For(resources.Archive);
        if (!catalog.Contains(request.Item) || request.Quantity <= 0) return new(197);
        var definition = catalog.Get(request.Item);
        var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
        int cargoSlot = request.CargoSlot, inventorySlot = request.Slot;
        var state = owner.State;
        cmd.Parameters.AddWithValue("$guild", access.Guild);
        cmd.Parameters.AddWithValue("$slot", cargoSlot);
        cmd.CommandText = "SELECT slot,record,document FROM native_guild_cargo WHERE guild_id=$guild ORDER BY slot";
        WorldItem? previous = null;
        bool occupied = false;
        using (var rows = cmd.ExecuteReader())
            while (rows.Read())
            {
                int slot = rows.GetInt32(0);
                var raw = (byte[])rows[1];
                int id = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(1));
                if (slot == request.CargoSlot && id != 0) occupied = true;
                if (id != request.Item || previous != null || slot != request.CargoSlot && !(deposit && definition.Stackable)) continue;
                if (rows.IsDBNull(2))
                {
                    // Keep unknown instance metadata in imported slots intact.
                    if (!definition.Stackable || raw.AsSpan(12).ContainsAnyExcept((byte)0)) return new(197);
                    previous = new("guild", slot, id, BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(6)),
                        BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10)), true, definition.StackLimit)
                        { Attributes = raw[5], SealState = raw[0] };
                }
                else previous = JsonSerializer.Deserialize<WorldItem>(rows.GetString(2)) ?? throw new InvalidDataException("公会仓库缺少物品记录。");
                cargoSlot = slot;
            }
        WorldItem transferred;
        WorldItem? remaining;
        if (deposit)
        {
            string? location = request.Space switch { 0 => "main", 3 => "equipment", 7 => "creature", _ => null };
            var item = state.Items.SingleOrDefault(i => i.Location == location && i.Slot == inventorySlot);
            if (item == null || item.ItemId != request.Item || item.Stackable != definition.Stackable) return new(197);
            if (item.UnlockAtUtc.HasValue) return new(213);
            if (!definition.Packagable || definition.CashPrice != 0 || definition.CannotStoreInCharacterCargo
                || definition.AttachType is "[account]" or "[trade]" or "[trade delete]" or "[trade limit]"
                || definition.AttachType == "[sealing]" && item.SealState != 1 || item.RentalType != 0
                || definition.InventoryCategory is 5 or 8
                || (definition.PeriodDays != 0 || definition.ExpirationDate != 0) &&
                    1151683200L + item.Durability * 86400L <= _clock.GetUtcNow().ToUnixTimeSeconds()) return new(197);
            if (!item.Stackable && request.Quantity != 1 || request.Quantity > item.Count) return new(198);
            if (occupied && (previous == null || !definition.Stackable)) return new(201);
            transferred = item with { Location = "guild", Slot = cargoSlot, Count = request.Quantity };
            if (previous != null && (!definition.Stackable || !previous.CanStackWith(transferred)
                || previous.Count > definition.StackLimit - request.Quantity)) return new(200);
            remaining = transferred with { Count = (previous?.Count ?? 0) + request.Quantity };
            state = state with { Items = state.Items.Where(i => i != item || i.Count > request.Quantity)
                .Select(i => i == item ? i with { Count = i.Count - request.Quantity } : i).ToArray() };
        }
        else
        {
            if (previous == null) return new(202);
            if (previous.Stackable != definition.Stackable || (!definition.Stackable && request.Quantity != 1)
                || request.Quantity > previous.Count) return new(199);
            transferred = previous with { Count = request.Quantity };
            remaining = previous.Count == request.Quantity ? null : previous with { Count = previous.Count - request.Quantity };
            if (definition.IsCreatureArtifact)
            {
                inventorySlot = Enumerable.Range(140,49).FirstOrDefault(s => !state.Items.Any(i => i.Location == "creature" && i.Slot == s), -1);
                if (inventorySlot < 0) return new(203);
                state = state with { Items = [..state.Items, transferred with { Location="creature",Slot=inventorySlot }] };
            }
            else if (definition.IsSupportedCreatureSupply)
            {
                if (!TryInsertCreatureSupply(state, transferred, definition, out state, out inventorySlot)) return new(203);
            }
            else
            {
                if (definition.InventoryCategory is 5 or 7 or 8) return new(197);
                if (!TryInsertPreparedItems(state, [transferred], catalog, out var result)) return new(203);
                state = result.State; inventorySlot = result.Changed.Single().Slot;
            }
        }
        cmd.Parameters["$slot"].Value = cargoSlot;
        if (remaining == null) cmd.CommandText = "DELETE FROM native_guild_cargo WHERE guild_id=$guild AND slot=$slot";
        else
        {
            cmd.CommandText = """
                INSERT INTO native_guild_cargo(guild_id,slot,record,document) VALUES($guild,$slot,$raw,$doc)
                ON CONFLICT(guild_id,slot) DO UPDATE SET record=excluded.record,document=excluded.document
                """;
            cmd.Parameters.AddWithValue("$raw", CargoRecord(remaining));
            cmd.Parameters.AddWithValue("$doc", JsonSerializer.Serialize(remaining));
        }
        cmd.ExecuteNonQuery();
        cmd.CommandText = """
            INSERT INTO native_guild_cargo_log(guild_id,created,behavior,name,item,quantity,options)
                VALUES($guild,$now,$behavior,$name,$item,$quantity,$options);
            DELETE FROM native_guild_cargo_log WHERE guild_id=$guild AND id NOT IN
                (SELECT id FROM native_guild_cargo_log WHERE guild_id=$guild ORDER BY id DESC LIMIT 50)
            """;
        cmd.Parameters.AddWithValue("$now", _clock.GetUtcNow().ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$behavior", deposit ? 1 : 2);
        cmd.Parameters.AddWithValue("$name", role.Name);
        cmd.Parameters.AddWithValue("$item", transferred.ItemId);
        cmd.Parameters.AddWithValue("$quantity", request.Quantity);
        cmd.Parameters.AddWithValue("$options", CargoRecord(transferred)[29..43]);
        cmd.ExecuteNonQuery();
        ValidateWorldState(role, state);
        SaveWorldAndItems(db, tx, role.Id, state);
        tx.Commit();
        return new(0, owner with { State=state }, cargoSlot, inventorySlot, transferred.WireAddInfo);
    }
}
