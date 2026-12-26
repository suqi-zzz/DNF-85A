using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record StoreListing(ushort Slot, int Price, byte Space, ushort Source, int Quantity);
internal sealed record StoreGoods(int Slot, int Price, WorldItem Item);
internal sealed record StorePurchase(LoadedCharacter Buyer, int Destination, int Cera, StoreGoods Goods,
    int Total, int Commission, int SellerMoney);
internal sealed record StoreDisplay(byte[] Title, StoreListing[] Rows, ushort DollSlot)
{
    internal static StoreDisplay Read(byte[] body)
    {
        var r = new PacketReader(body);
        var title = r.Dstr(40);
        var rows = new StoreListing[r.Byte()];
        for (int i = 0; i < rows.Length; i++) rows[i] = new(r.U16(), r.I32(), r.Byte(), r.U16(), r.I32());
        ushort doll = r.U16();
        r.EndWithCipherTail();
        return new(title, rows, doll);
    }
}

internal sealed partial class LocalStore
{
    internal (byte Error, LoadedCharacter? Character) DisplayStoreGoods(LocalCharacter role, int? dollId,
        StoreDisplay display, NativePvfResources resources)
    {
        if (display.Title.Contains((byte)0) || resources.CharacterNames.HasInvalidByte(display.Title)
            || HasRestrictedPartyTitle(display.Title)) return (159, null);
        if (display.Rows.Length is 0 or > 14 || display.Rows.Select(r => r.Slot).Distinct().Count() != display.Rows.Length
            || display.Rows.Select(r => r.Source).Distinct().Count() != display.Rows.Length) return (17, null);
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            var items = owner.State.Items.ToList();
            var catalog = NativeItemCatalog.For(resources.Archive);
            if(owner.Character.PrivateStorePermit!=(!dollId.HasValue) || (display.DollSlot==ushort.MaxValue)!=(!dollId.HasValue))
                return (63,null);
            int slotLimit=7;
            if(dollId is int id)
            {
                var doll = items.SingleOrDefault(i => i.Location == "main" && i.Slot == display.DollSlot);
                if (doll == null || doll.ItemId != id || !doll.Stackable || doll.Count <= 0) return (22, null);
                slotLimit=Math.Min(7,NativeExpertJobCatalog.For(resources.Archive).ShopDollSlots(catalog.Get(id).ShopDollIndex));
                Deduct(doll,1);
            }
            var strings = NativeScriptStrings.For(resources.Archive);
            byte[] name = strings.Lookup(4, "game_server_msg_183"u8, true).ToArray();
            byte[] text = strings.Lookup(4, "game_server_msg_186"u8, true).ToArray();
            using var insert = db.CreateCommand(); insert.Transaction = tx;
            insert.CommandText = "INSERT INTO native_private_store_goods VALUES($role,$slot,$price,$item,$name,$text)";
            insert.Parameters.AddWithValue("$role", role.Id);
            insert.Parameters.AddWithValue("$name", name);
            insert.Parameters.AddWithValue("$text", text);
            var slot = insert.Parameters.Add("$slot", SqliteType.Integer);
            var price = insert.Parameters.Add("$price", SqliteType.Integer);
            var document = insert.Parameters.Add("$item", SqliteType.Text);
            void Deduct(WorldItem row, int quantity)
            {
                if (row.Count == quantity) items.Remove(row);
                else items[items.IndexOf(row)] = row with { Count = row.Count - quantity };
            }
            long total = 0;
            foreach (var row in display.Rows)
            {
                if (row.Space != 0 || row.Slot >= slotLimit || row.Price <= 0) return (17, null);
                var original = items.SingleOrDefault(i => i.Location == "main" && i.Slot == row.Source);
                if (original == null || row.Quantity <= 0 || row.Quantity > original.Count) return (17, null);
                total += (long)row.Price * row.Quantity;
                if (total > int.MaxValue) return (17, null);
                if (original.UnlockAtUtc.HasValue) return (213, null);
                var definition = catalog.Get(original.ItemId);
                if (definition.CashPrice > 0 || !CanOfferItem(original, definition)
                    || definition.AttachType is not ("[free]" or "[sealing]" or "[trade limit]")) return (17, null);
                slot.Value = (int)row.Slot; price.Value = row.Price;
                document.Value = JsonSerializer.Serialize(original with { Count = row.Quantity });
                insert.ExecuteNonQuery();
                Deduct(original, row.Quantity);
            }
            var state = owner.State with { Items = items.ToArray() };
            ValidateWorldState(role, state);
            SaveWorldAndItems(db, tx, role.Id, state);
            tx.Commit();
            return (0, owner with { State = state });
        }
    }

    internal IReadOnlyList<StoreGoods> StoreGoodsList(int seller)
    {
        using var db = Open(); using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT slot,price,item FROM native_private_store_goods WHERE character_id=$id ORDER BY slot";
        cmd.Parameters.AddWithValue("$id", seller);
        using var r = cmd.ExecuteReader();
        var rows = new List<StoreGoods>();
        while (r.Read()) rows.Add(new(r.GetInt32(0), r.GetInt32(1),
            JsonSerializer.Deserialize<WorldItem>(r.GetString(2)) ?? throw new InvalidDataException("摊位物品无效。")));
        return rows;
    }

    internal (byte Error, StorePurchase? Receipt) BuyStoreGoods(LocalCharacter buyer, LocalCharacter seller,
        int slot, int requested, NativePvfResources resources, int environment, long dayStart, bool preview)
    {
        if (slot is < 0 or >= 14) return (57, null);
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "SELECT price,item,mail_name FROM native_private_store_goods WHERE character_id=$id AND slot=$slot";
            cmd.Parameters.AddWithValue("$id", seller.Id); cmd.Parameters.AddWithValue("$slot", slot);
            int price; WorldItem original; byte[] name;
            using (var r = cmd.ExecuteReader())
            {
                if (!r.Read()) return (1, null);
                price = r.GetInt32(0);
                original = JsonSerializer.Deserialize<WorldItem>(r.GetString(1)) ?? throw new InvalidDataException("摊位物品无效。");
                name = (byte[])r[2];
            }
            var catalog = NativeItemCatalog.For(resources.Archive);
            var definition = catalog.Get(original.ItemId);
            if (!CanOfferItem(original, definition)) return (17, null);
            int quantity = original.Stackable ? requested : 1;
            if (quantity <= 0 || !original.Stackable && original.WireAddInfo != requested) return (1, null);
            if (quantity > original.Count) return (17, null);
            long gross = (long)price * quantity;
            if (gross <= 0 || gross > int.MaxValue) return (1, null);
            var customer = LoadCharacter(db, tx, buyer.AccountId, buyer.Id, resources.Templates[buyer.Job], resources.Archive);
            var merchant = LoadCharacter(db, tx, seller.AccountId, seller.Id, resources.Templates[seller.Job], resources.Archive);
            if (merchant.State.Money + gross > resources.QuestRewards.MoneyLimit(merchant.Character.Level)) return (22, null);
            if (customer.State.Money < gross) return (10, null);
            int today = customer.State.PlayerTradeDay == dayStart ? customer.State.PlayerTradeGold : 0;
            if (today + gross > 10000L * customer.Character.Level * customer.Character.Level) return (70, null);
            int cera = ReadCeraWallet(db, tx, buyer.AccountId).Cera;
            int commission = (int)(gross * (environment == 3 ? 3 : 4) / 100);
            if (preview) return (0, new(customer, -1, cera, new(slot, price, original), (int)gross, commission, merchant.State.Money));
            var bought = original with { Count = quantity };
            if (definition.AttachType == "[trade limit]") bought = bought with { Attributes = checked((byte)(bought.Attributes - 32)) };
            var state = customer.State with { Money = customer.State.Money - (int)gross,
                PlayerTradeDay = dayStart, PlayerTradeGold = checked(today + (int)gross) };
            if (!TryInsertPreparedItems(state, [bought], catalog, out var inserted)) return (4, null);
            ValidateWorldState(buyer, inserted.State);
            SaveWorldAndItems(db, tx, buyer.Id, inserted.State);
            cmd.CommandText = quantity == original.Count ? "DELETE FROM native_private_store_goods WHERE character_id=$id AND slot=$slot"
                : "UPDATE native_private_store_goods SET item=$item WHERE character_id=$id AND slot=$slot";
            if (quantity < original.Count) cmd.Parameters.AddWithValue("$item", JsonSerializer.Serialize(original with { Count = original.Count - quantity }));
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidDataException("摊位库存写入失败。");
            var now = _clock.GetUtcNow();
            InsertMail(db, tx, seller.Id, 0, name, SaleMail(resources.Archive, definition, quantity, (int)gross, commission),
                (int)gross - commission, null, now.ToUnixTimeSeconds(), MailExpiration(now));
            var receipt = new StorePurchase(customer with { State = inserted.State }, inserted.Changed.First().Slot, cera,
                new(slot, price, bought), (int)gross, commission, merchant.State.Money);
            tx.Commit();
            return (0, receipt);
        }
    }

    private static byte[] SaleMail(NativePvfArchive archive, NativeItemDefinition item, int count, int total, int commission)
    {
        var tokens = archive.Tokens(item.Resource);
        int at = NativePvfSections.FindUnique(tokens, item.Resource, "[name]") + 1;
        var name = System.Text.Encoding.Latin1.GetString(NativeScriptStrings.ReadText(archive, tokens, ref at, item.Resource).Span);
        var key = item.Stackable ? "game_server_msg_185"u8 : "game_server_msg_184"u8;
        string format = System.Text.Encoding.Latin1.GetString(NativeScriptStrings.For(archive).Lookup(4, key, true).Span);
        int[] numbers = item.Stackable ? [count, total, commission, total - commission] : [total, commission, total - commission];
        int i = 0;
        string formatted = System.Text.RegularExpressions.Regex.Replace(format, "%[%sd]", m => m.Value switch
        {
            "%s" => name, "%%" => "%", _ when i < numbers.Length => numbers[i++].ToString(System.Globalization.CultureInfo.InvariantCulture),
            _ => throw new InvalidDataException("摊位邮件格式的数值超出数量。")
        });
        return System.Text.Encoding.Latin1.GetBytes(formatted[..Math.Min(formatted.Length, 254)]);
    }

    internal bool RecallStoreGoods(int characterId)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
            using var cmd = db.CreateCommand(); cmd.Transaction = tx;
            cmd.CommandText = "SELECT item,mail_name,mail_text FROM native_private_store_goods WHERE character_id=$id ORDER BY slot";
            cmd.Parameters.AddWithValue("$id", characterId);
            var now = _clock.GetUtcNow();
            var returned = new List<(WorldItem Item, byte[] Name, byte[] Text)>();
            using (var reader = cmd.ExecuteReader())
                while (reader.Read())
                    returned.Add((JsonSerializer.Deserialize<WorldItem>(reader.GetString(0)) ?? throw new InvalidDataException("摊位物品无效。"),
                        (byte[])reader[1], (byte[])reader[2]));
            if (returned.Count == 0) return false;
            foreach (var row in returned)
                InsertMail(db, tx, characterId, 0, row.Name, row.Text, 0, row.Item, now.ToUnixTimeSeconds(), MailExpiration(now));
            cmd.CommandText = "DELETE FROM native_private_store_goods WHERE character_id=$id";
            cmd.ExecuteNonQuery();
            tx.Commit();
            return true;
        }
    }
}
