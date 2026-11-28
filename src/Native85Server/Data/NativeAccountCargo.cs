using Microsoft.Data.Sqlite;
using System.Text.Json;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeCargoTier(int Capacity, int MoneyLimit, int MaterialCount, int Gold, int CashUpgradeItem);

internal sealed class NativeAccountCargoRules
{
    internal const string Resource = "etc/accountcargo.etc";
    internal int RequiredLevel { get; }
    internal int RequiredItem { get; }
    private readonly SortedDictionary<int, NativeCargoTier> _tiers = [];
    internal NativeCargoTier? Current(int capacity) => _tiers.GetValueOrDefault(capacity);
    internal NativeCargoTier? Next(int capacity) => capacity == 0 || _tiers.ContainsKey(capacity)
        ? _tiers.Values.FirstOrDefault(tier => tier.Capacity > capacity) : null;

    internal NativeAccountCargoRules(NativePvfArchive archive)
    {
        var tokens = archive.Tokens(Resource);
        int at = 0;
        int Read() => at < tokens.Count ? tokens[at++].ScanInt(Resource)
            : throw new InvalidDataException($"账号仓库配置截断：{Resource}");
        while (at < tokens.Count)
        {
            var token = tokens[at++];
            if (token.Type != 5) continue;
            switch (token.Text)
            {
                case "[required level]": RequiredLevel = Read(); break;
                case "[required item]": RequiredItem = Read(); break;
                case "[account cargo end]": return;
                case "[upgrade info]":
                    var fields = new List<int>();
                    while (at < tokens.Count && tokens[at].Type != 5) fields.Add(Read());
                    if (at == tokens.Count || tokens[at++].Text != "[/upgrade info]" || fields.Count == 0)
                        throw new InvalidDataException($"账号仓库阶级表未闭合或为空：{Resource}");
                    bool cashColumn = fields.Count % 5 == 0 && Enumerable.Range(0, fields.Count / 5)
                        .All(row => fields[row * 5 + 4] is -1 or >= 10000000);
                    int stride = cashColumn ? 5 : 4;
                    if (fields.Count % stride != 0) throw new InvalidDataException($"账号仓库阶级表缺列：{Resource}");
                    for (int row = 0; row < fields.Count; row += stride)
                    {
                        var tier = new NativeCargoTier(fields[row], fields[row+1], fields[row+2], fields[row+3],
                            cashColumn ? fields[row+4] : -1);
                        if (tier.Capacity is < 1 or > 56 || tier.MoneyLimit < 0 || tier.MaterialCount < 0 || tier.Gold < 0)
                            throw new InvalidDataException($"账号仓库容量或价格无效：{Resource}");
                        _tiers.TryAdd(tier.Capacity, tier);
                    }
                    break;
            }
        }
        throw new InvalidDataException($"账号仓库缺少结束标记：{Resource}");
    }
}

internal sealed record NativeAccountCargo(int Capacity, int Money)
{
    internal IReadOnlyList<WorldItem> Items { get; init; } = [];
}
internal sealed record NativeCargoAction(LoadedCharacter Loaded, CommandType Reply, byte Error, NativeAccountCargo? Cargo,
    NativeItemRemoval? Material = null);

internal sealed partial class LocalStore
{
    private static NativeAccountCargo? ReadAccountCargo(SqliteConnection db, SqliteTransaction? tx, int account)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT capacity,money FROM account_cargo WHERE m_id=$account";
        cmd.Parameters.AddWithValue("$account", account);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? new(reader.GetInt32(0), reader.GetInt32(1)) : null;
    }

    internal NativeAccountCargo? AccountCargo(int account)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: true);
        var cargo = ReadAccountCargo(db, tx, account);
        return cargo == null ? null : cargo with { Items = ReadCargoItems(db, tx, account, cargo.Capacity) };
    }

    private static List<WorldItem> ReadCargoItems(SqliteConnection db, SqliteTransaction tx, int account, int capacity)
    {
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "SELECT slot, document FROM account_cargo_items WHERE m_id=$id ORDER BY slot";
        cmd.Parameters.AddWithValue("$id", account);
        using var reader = cmd.ExecuteReader(); var items = new List<WorldItem>();
        while (reader.Read())
        {
            var item = JsonSerializer.Deserialize<WorldItem>(reader.GetString(1));
            if (item == null || item.Slot != reader.GetInt32(0) || item.Slot >= capacity || item.Location != "account-cargo"
                || item.ItemId <= 0 || item.Count <= 0 || !item.Stackable && item.Count != 1)
                throw new InvalidDataException("账号仓库物品记录无效。");
            items.Add(item);
        }
        return items;
    }

    internal NativeCargoAction? ChangeAccountCargo(int account, int character, CharacterTemplate template,
        NativePvfResources settings, CommandType action, int amount)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var loaded = LoadCharacter(db, tx, account, character, template, settings.Archive);
        var cargo = ReadAccountCargo(db, tx, account);
        var rules = settings.AccountCargo;
        var state = loaded.State;
        NativeItemRemoval? material = null;
        NativeCargoAction Reject(byte error, CommandType? reply = null) => new(loaded, reply ?? action, error, cargo);
        switch (action)
        {
            case CommandType.ENUM_CMDPACKET_CREATE_ACCOUNT_CARGO:
            case CommandType.ENUM_CMDPACKET_UPGRADE_ACCOUNT_CARGO:
                if (action == CommandType.ENUM_CMDPACKET_CREATE_ACCOUNT_CARGO)
                {
                    if (cargo != null) return Reject(20);
                    if (loaded.Character.Level < rules.RequiredLevel) return Reject(14);
                }
                else if (cargo == null) return Reject(21, CommandType.ENUM_CMDPACKET_CREATE_ACCOUNT_CARGO);
                var tier = rules.Next(cargo?.Capacity ?? 0);
                if (tier == null) return Reject(19);
                if (state.Money < tier.Gold) return Reject(22);
                if (tier.MaterialCount > 0)
                {
                    var catalog = NativeItemCatalog.For(settings.Archive);
                    // GetInvenData uses the item's own page before the quickbar.
                    var page = NativeOwnPage(catalog.Get(rules.RequiredItem), state).ToHashSet();
                    var stack = state.Items.Where(item => item.Location == "main" && item.ItemId == rules.RequiredItem
                        && (page.Contains(item.Slot) || item.Slot is >= 3 and <= 8))
                        .OrderBy(item => !page.Contains(item.Slot)).ThenBy(item => item.Slot).FirstOrDefault();
                    if (stack == null || !stack.Stackable || stack.Count < tier.MaterialCount) return Reject(22);
                    var items = state.Items.ToList();
                    int index = items.IndexOf(stack);
                    if (stack.Count == tier.MaterialCount) items.RemoveAt(index);
                    else items[index] = stack with { Count = stack.Count - tier.MaterialCount };
                    material = new(0, stack.Slot, tier.MaterialCount);
                    state = state with { Items = items.ToArray() };
                }
                state = state with { Money = state.Money - tier.Gold };
                cargo = new(tier.Capacity, cargo?.Money ?? 0);
                break;
            case CommandType.ENUM_CMDPACKET_DEPOSIT_MONEY:
                if (cargo == null) return null;
                if (amount < 0 || amount > state.Money) return Reject(10);
                if (rules.Current(cargo.Capacity) is not { } current || (long)cargo.Money + amount > current.MoneyLimit) return Reject(95);
                cargo = cargo with { Money = cargo.Money + amount };
                state = state with { Money = state.Money - amount };
                break;
            case CommandType.ENUM_CMDPACKET_WITHDRAW_MONEY:
                if (cargo == null) return null;
                if (amount < 0 || amount > cargo.Money) return Reject(10);
                if ((long)state.Money + amount > settings.QuestRewards.MoneyLimit(loaded.Character.Level))
                    return Reject(94, CommandType.ENUM_CMDPACKET_DEPOSIT_MONEY);
                cargo = cargo with { Money = cargo.Money - amount };
                state = state with { Money = state.Money + amount };
                break;
            default: throw new ArgumentOutOfRangeException(nameof(action));
        }
        using var save = db.CreateCommand(); save.Transaction = tx;
        save.CommandText = """
            INSERT INTO account_cargo(m_id,capacity,money) VALUES($account,$capacity,$money)
            ON CONFLICT(m_id) DO UPDATE SET capacity=excluded.capacity,money=excluded.money
            """;
        save.Parameters.AddWithValue("$account", account); save.Parameters.AddWithValue("$capacity", cargo.Capacity);
        save.Parameters.AddWithValue("$money", cargo.Money);
        if (save.ExecuteNonQuery() != 1) throw new InvalidDataException("账号仓库写入失败。");
        ValidateWorldState(loaded.Character, state);
        SaveWorldAndItems(db, tx, character, state); tx.Commit();
        return new(loaded with { State = state }, action, 0, cargo, material);
    }

    private InventoryMoveResult MoveAccountCargoItems(SqliteConnection db, SqliteTransaction tx, LoadedCharacter loaded,
        NativeItemCatalog catalog, InventoryMoveRequest move)
    {
        InventoryMoveResult Reject(byte error) => new(loaded, error, move.DestinationSlot);
        if (move.SourceSpace is not (0 or 2 or 12) || move.DestinationSpace is not (0 or 2 or 12)) return Reject(1);
        int account = loaded.Character.AccountId;
        var cargo = ReadAccountCargo(db, tx, account);
        if (cargo == null) return Reject(19);
        var shared = ReadCargoItems(db, tx, account, cargo.Capacity);
        var state = loaded.State;
        var local = state.Items.ToList();
        bool fromShared = move.SourceSpace == 12, toShared = move.DestinationSpace == 12;
        var sourceItems = fromShared ? shared : local;
        string sourceLocation = fromShared ? "account-cargo" : move.SourceSpace == 0 ? "main" : "cargo";
        var source = sourceItems.FirstOrDefault(i => i.Location == sourceLocation && i.Slot == move.SourceSlot);
        int slot = move.DestinationSlot;
        if ((source?.ItemId ?? 0) != move.SourceItem) return Reject(17);
        if (fromShared && toShared)
        {
            if (slot < 0 || slot >= cargo.Capacity || move.SourceSlot < 0 || move.SourceSlot >= cargo.Capacity ||
                slot == move.SourceSlot) return Reject(17);
            var target = shared.Find(i => i.Slot == slot);
            if ((target?.ItemId ?? 0) != move.DestinationItem) return Reject(17);
            int sourceIndex = source == null ? -1 : shared.IndexOf(source);
            if (target != null) shared[shared.IndexOf(target)] = target with { Slot = move.SourceSlot };
            if (source != null) shared[sourceIndex] = source with { Slot = slot };
        }
        else
        {
            if (source == null || move.SourceCount <= 0 || move.SourceCount > source.Count) return Reject(17);
            var definition = catalog.Get(source.ItemId);
            if (source.Stackable != definition.Stackable) return Reject(17);
            int count = move.SourceCount;
            var moving = source with { Count = count, StackLimit = definition.StackLimit };
            if (toShared)
            {
                if (!definition.Packagable || source.UnlockAtUtc.HasValue || source.ItemId is > 0x1963 and <= 0x1b57
                    || definition.InventoryCategory is >= 4 and <= 8 || definition.AttachType is "[trade]" or "[trade delete]"
                    || definition.AttachType == "[sealing]" && source.SealState != 1) return Reject(17);
                if ((definition.PeriodDays != 0 || definition.ExpirationDate != 0)
                    && 1151683200L + source.Durability * 86400L <= _clock.GetUtcNow().ToUnixTimeSeconds() && !GameMasterLevel(account).HasValue)
                    return Reject(17);
            }
            if (move.DestinationSpace == 0)
            {
                if (!TryInsertPreparedItems(state, [moving], catalog, out var inserted)) return Reject(17);
                local = inserted.State.Items.ToList();
                slot = inserted.Changed.Single().Slot;
            }
            else
            {
                var dest = toShared ? shared : local;
                string location = toShared ? "account-cargo" : "cargo";
                int limit = toShared ? cargo.Capacity : Math.Min((int)state.CargoCapacity, PersonalCargoSlots);
                var slots = dest.Where(i => i.Location == location).ToDictionary(i => i.Slot);
                var stack = source.Stackable ? slots.Values.Where(i => i.ItemId == source.ItemId).MinBy(i => i.Slot) : null;
                if (stack != null) slot = stack.Slot;
                else if (slot < 0 || !source.Stackable && (slot >= limit || slots.ContainsKey(slot)))
                    slot = Enumerable.Range(0, limit).FirstOrDefault(i => !slots.ContainsKey(i), -1);
                if (slot < 0 || slot >= limit || (long)count + (stack?.Count ?? 0) > definition.StackLimit) return Reject(4);
                if (stack == null)
                {
                    if (slots.ContainsKey(slot)) return Reject(4);
                    dest.Add(moving with { Location = location, Slot = slot });
                }
                else
                {
                    if (!stack.CanStackWith(moving)) return Reject(4);
                    dest[dest.IndexOf(stack)] = stack with { Count = stack.Count + count, StackLimit = definition.StackLimit };
                }
            }
            if (count == source.Count) sourceItems.Remove(source);
            else sourceItems[sourceItems.IndexOf(source)] = source with { Count = source.Count - count };
        }
        using var cmd = db.CreateCommand(); cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM account_cargo_items WHERE m_id=$account";
        cmd.Parameters.AddWithValue("$account", account); cmd.ExecuteNonQuery();
        cmd.CommandText = "INSERT INTO account_cargo_items(m_id,slot,document) VALUES($account,$slot,$document)";
        var slotParam = cmd.Parameters.Add("$slot", SqliteType.Integer);
        var document = cmd.Parameters.Add("$document", SqliteType.Text);
        foreach (var item in shared)
        {
            slotParam.Value = item.Slot; document.Value = JsonSerializer.Serialize(item);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("账号仓库物品写入失败。");
        }
        var after = state with { Items = local.ToArray() };
        ValidateWorldState(loaded.Character, after);
        SaveWorldAndItems(db, tx, loaded.Character.Id, after); tx.Commit();
        return new(loaded with { State = after }, 0, checked((short)slot));
    }
}
