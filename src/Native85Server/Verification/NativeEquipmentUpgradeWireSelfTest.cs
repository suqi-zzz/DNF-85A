using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeEquipmentUpgradeWireSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var catalog = NativeItemCatalog.For(archive);
        var rules = NativeEquipmentUpgradeRules.For(archive);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));

        foreach (byte job in templates.Keys.Order())
        {
            string login = $"upgrade-wire-{job}";
            var account = store.Login(login, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes($"UpgradeWire{job}"), templates[job]) == 0,
                $"job {job}: create isolated upgrade account");
            var role = store.Characters(account.Id).Single();
            var initial = store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            var weapon = initial.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
            var weaponDefinition = catalog.Get(weapon.ItemId);
            Check(weaponDefinition.CanNormalUpgrade && weaponDefinition.Rarity == 0,
                $"job {job}: native starter weapon qualifies for common reinforcement");
            int targetSlot = weaponDefinition.StorageSlots(initial.State.InventoryCapacity)
                .First(slot => !initial.State.Items.Any(item => item.Location == "main" && item.Slot == slot));
            var cubeDefinition = catalog.Get(3037);
            int materialSlot = cubeDefinition.StorageSlots(initial.State.InventoryCapacity)
                .First(slot => slot != targetSlot && !initial.State.Items.Any(item => item.Location == "main" && item.Slot == slot));
            var target = weapon with { Location = "main", Slot = targetSlot };
            var material = NativeItemFactory.Standalone.CreateDefault(cubeDefinition, 100, materialSlot);
            var seeded = initial.State.Items.Where(i => i != weapon).Append(target).Append(material).ToList();
            WorldItem Stock(int id, int count, byte hiddenType = 0)
            {
                var definition = catalog.Get(id);
                int slot = definition.StorageSlots(initial.State.InventoryCapacity)
                    .First(s => s >= 9 && seeded.All(i => i.Location != "main" || i.Slot != s));
                var created = NativeItemFactory.Standalone.CreateDefault(definition, count, slot);
                var item = hiddenType == 0 ? created : created with { AmplifyType = hiddenType, AmplifyValue = 7 };
                seeded.Add(item);
                return item;
            }
            var rare = Stock(104000023, 1, 0x81);
            var purifier = Stock(1183, 2);
            var cleanser = Stock(10000704, 1);
            var otherRare = Stock(104000023, 1, 0x82);
            var firstBook = Stock(1286, 1);
            var changeBook = Stock(1284, 1);
            var goldBook = Stock(8238, 1);
            var normalTicket = Stock(7273, 1);
            var ampTicket = Stock(8233, 1);
            var ampRules = NativeEquipmentUpgradeRules.For(archive, amplified: true);
            var ampStep = ampRules.Steps[0];
            var ampMaterial = Stock(ampStep.MaterialItemId, ampStep.MaterialCount + 1);
            var before = initial.State with
            {
                Money = 2_000_000,
                Items = seeded.ToArray()
            };
            SaveState(database, role.Id, before);

            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
            await client.Login(login);
            await client.Select();
            await Barrier(client);
            using var request = new PacketWriter();
            request.Byte(0); request.U16(checked((ushort)targetSlot)); request.U32(checked((uint)target.ItemId));
            request.U16(checked((ushort)materialSlot)); request.U16(ushort.MaxValue); request.U32(0);
            int start = client.Seen.Count;
            byte[] frame = client.Encode(80, request.ToArray());
            await client.Write(frame);
            var reply = await client.ReadUntil(1, 80);
            await Barrier(client);
            var committed = store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            int cost = rules.Cost(weaponDefinition, role.Level, 0);
            var packets = client.Seen.Skip(start).ToArray();
            var money = packets.TakeWhile(p => p != reply).Single(p => p.Class == 0
                && p.Id == (ushort)NotificationType.ENUM_NOTIPACKET_UPDATE_ITEM_LIST);
            Check(reply.Body.Length >= 16 && reply.Body[0] == 1 && reply.Body[1] == 0
                && BinaryPrimitives.ReadUInt16LittleEndian(reply.Body.AsSpan(2)) == materialSlot
                && BinaryPrimitives.ReadInt32LittleEndian(reply.Body.AsSpan(4)) == 90
                && BinaryPrimitives.ReadUInt16LittleEndian(reply.Body.AsSpan(8)) == ushort.MaxValue
                && reply.Body[12] == 0 && reply.Body[13] == 1
                && BinaryPrimitives.ReadUInt16LittleEndian(reply.Body.AsSpan(14)) == targetSlot,
                $"job {job}: native CMD80 response {string.Join(' ', reply.Body.Select((value, index) => $"{index}:{value:X2}"))} expectedMaterial={materialSlot} expectedTarget={targetSlot} initial={target.Attributes & 0x1f}");
            Check(committed.State.Money == before.Money - cost
                && committed.State.Items.Single(item => item.Location == "main" && item.Slot == targetSlot).Attributes
                    == (byte)((target.Attributes & 0xe0) | 1)
                && committed.State.Items.Single(item => item.Location == "main" && item.Slot == materialSlot).Count == 90
                && BinaryPrimitives.ReadUInt16LittleEndian(money.Body.AsSpan(3)) == 0
                && BinaryPrimitives.ReadInt32LittleEndian(money.Body.AsSpan(9)) == committed.State.Money,
                $"job {job}: currency slot before CMD80 agrees with the database");
            await client.Write(frame);
            var repeated = await client.ReadUntil(1, 80);
            Check(repeated.Body.AsSpan(0,4).SequenceEqual(new byte[] { 0, 0, 17, 0 })
                && JsonSerializer.Serialize(committed.State) == JsonSerializer.Serialize(
                    store.LoadCharacter(account.Id, role.Id, templates[job], archive).State),
                $"job {job}: a repeated upgrade frame cannot spend again");

            async Task<byte[]> Apply(byte? mode, WorldItem equipment, WorldItem reagent, byte selected = 0)
            {
                using var w = new PacketWriter();
                if (mode.HasValue) w.Byte(mode.Value);
                w.U16((ushort)equipment.Slot); w.U32((uint)equipment.ItemId);
                w.U16((ushort)reagent.Slot); w.U32((uint)reagent.ItemId);
                if (mode.HasValue) w.Byte(selected);
                if (mode == 2) w.Dstr([]);
                ushort opcode = mode.HasValue ? (ushort)205 : (ushort)204;
                await client.Send(opcode, w.ToArray());
                return (await client.ReadUntil(1, opcode)).Body;
            }
            async Task<byte[]> Upgrade(byte mode, WorldItem equipment, WorldItem reagent)
            {
                using var w = new PacketWriter();
                w.Byte(mode); w.U16((ushort)equipment.Slot); w.U32((uint)equipment.ItemId);
                w.U16((ushort)reagent.Slot); w.U16(ushort.MaxValue); w.U32(0);
                await client.Send(80, w.ToArray());
                return (await client.ReadUntil(1, 80)).Body;
            }
            async Task<byte[]> LockCommand(ushort opcode, WorldItem item)
            {
                using var w = new PacketWriter();
                w.Byte(0); w.U16((ushort)item.Slot);
                await client.Send(opcode, w.ToArray());
                return (await client.ReadUntil(1, opcode)).Body;
            }
            byte[] lockAck = await LockCommand(267, rare);
            Check(lockAck[0] == 1 && lockAck[1] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(lockAck.AsSpan(2)) == rare.Slot &&
                (await Apply(null, rare, purifier)).AsSpan(0, 2).SequenceEqual(new byte[] { 0, 213 }) &&
                (await Upgrade(1, rare, ampMaterial)).AsSpan(0, 4).SequenceEqual(new byte[] { 0, 0, 213, 0 }),
                "locked gear rejects purification and amplification on the original connection");
            byte[] unlockAck = await LockCommand(268, rare);
            Check(unlockAck[0] == 1 && BinaryPrimitives.ReadInt32LittleEndian(unlockAck.AsSpan(4)) == LocalStore.UnlockWaitSeconds &&
                (await LockCommand(269, rare))[0] == 1 && (await LockCommand(268, rare))[0] == 1,
                "request, cancel and restart the native three-day wait");
            var locked = store.LoadCharacter(account.Id, role.Id, templates[job], archive);
            long unlockAt = locked.State.Items.Single(i => i.Location == "main" && i.Slot == rare.Slot).UnlockAtUtc!.Value;
            if (job == 0)
            {
                await client.Send(7, []);
                Check((await client.ReadUntil(1, 7)).Body[0] == 1, "return to selection while unlock is pending");
                int selectedAt = client.Seen.Count;
                await client.Select();
                await Barrier(client);
                var list = new PacketReader(client.Seen.Skip(selectedAt).Single(p => p.Class == 0 && p.Id == 251).Body);
                Check(list.U16() == 1 && list.Byte() == 0 && list.U16() == rare.Slot && list.Byte() == 2 &&
                    list.I32() is > 0 and <= LocalStore.UnlockWaitSeconds, "the native login lock list restores the waiting slot and duration");
                var protectedSale = store.SellNpcItem(account.Id, role.Id, templates[job], archive,
                    new(0, (short)rare.Slot, 1, 0));
                Check(protectedSale.Error == 213 && protectedSale.Loaded.State.Money == locked.State.Money,
                    "a pending lock also prevents an NPC sale");
            }
            Check(store.ReleaseDueItemLocks(account.Id, locked, templates[job], archive, unlockAt - 1).Released.Length == 0 &&
                store.ReleaseDueItemLocks(account.Id, locked, templates[job], archive, unlockAt).Released.Single().Identity == rare.Identity &&
                store.ReleaseDueItemLocks(account.Id, locked, templates[job], archive, unlockAt).Released.Length == 0,
                "reopened store preserves the exact expiry second and releases a pending lock once");
            void VerifyApply(byte[] body, byte? mode, WorldItem equipment, WorldItem reagent, int left, byte type, int value)
            {
                var r = new PacketReader(body);
                Check(r.Byte() == 1 && (!mode.HasValue || r.Byte() == mode.Value)
                    && r.U16() == reagent.Slot && r.I32() == left && r.U16() == equipment.Slot
                    && r.Byte() == type && r.U16() == value, $"job {job}: apply reply mode={mode} {Convert.ToHexString(body)}");
                if (mode == 2)
                {
                    int upgrade = r.Byte();
                    Check(catalog.Get(goldBook.ItemId).RandomAmplifyRates!.ContainsKey(upgrade), "golden book uses its own PVF lottery");
                }
                r.EndWithCipherTail();
            }
            var unidentifiedInvest = await Apply(0, rare, firstBook, 3);
            Check(unidentifiedInvest.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 20 }),
                "CMD205 mode 0 rejects an existing hidden ability using the native type-conflict code");
            Check((await Upgrade(1, rare, ampMaterial)).AsSpan(0,4).SequenceEqual(new byte[] {0,0,174,0}),
                "unidentified target rejects amplification before material consumption");
            VerifyApply(await Apply(null, rare, purifier), null, rare, purifier, 1, 1, 7);
            VerifyApply(await Apply(null, otherRare, cleanser), null, otherRare, cleanser, 0, 0, 0);
            var deniedSame = await Apply(1, rare, changeBook, 1);
            Check(deniedSame.AsSpan(0,2).SequenceEqual(new byte[] {0,23}), "reinvestment rejects the current ability");
            VerifyApply(await Apply(0, otherRare, firstBook, 3), 0, otherRare, firstBook, 0, 3, 5);
            VerifyApply(await Apply(1, rare, changeBook, 2), 1, rare, changeBook, 0, 2, 5);
            var ampAck = await Upgrade(1, rare, ampMaterial);
            Check(ampAck[0] == 1 && ampAck[1] == 1 && ampAck[13] == 1, "amplified equipment grows through CMD80 mode 1");
            VerifyApply(await Apply(2, otherRare, goldBook, 4), 2, otherRare, goldBook, 0, 4, 5);
            var after = store.LoadCharacter(account.Id, role.Id, templates[job], archive).State;
            var saved = after.Items.Single(i => i.Location == "main" && i.Slot == rare.Slot);
            Check(saved is { AmplifyType: 2, AmplifyValue: 5 } && (saved.Attributes & 31) == 1 &&
                after.Money == committed.State.Money - ampRules.Cost(catalog.Get(rare.ItemId), role.Level, 0)
                && after.Items.Single(i => i.Location == "main" && i.Slot == ampMaterial.Slot).Count == 1 &&
                after.Items.Single(i => i.Location == "main" && i.Slot == purifier.Slot).Count == 1,
                "the store retains the revealed ability, amplification level, exact gold and remaining materials");
            Check((await Upgrade(0, target, ampTicket)).AsSpan(0, 4).SequenceEqual(new byte[] { 0, 0, 19, 0 }),
                "the ordinary target cannot consume an amplification ticket");
            var fixedReinforcement = await Upgrade(0, target, normalTicket);
            var fixedAmplification = await Upgrade(1, rare, ampTicket);
            var final = store.LoadCharacter(account.Id, role.Id, templates[job], archive).State;
            Check(fixedReinforcement[0] == 1 && fixedReinforcement[10] == 1 && fixedReinforcement[13] == 7 &&
                fixedAmplification[0] == 1 && fixedAmplification[10] == 1 && fixedAmplification[13] == 3 &&
                final.Money == after.Money && final.Items.All(i => i.ItemId != normalTicket.ItemId && i.ItemId != ampTicket.ItemId) &&
                final.Items.Single(i => i.Location == "main" && i.Slot == rare.Slot) is { AmplifyType: 2, AmplifyValue: 5, Attributes: 3 },
                "the two PVF fixed-level tickets spend one item and no gold, set their own exact level and report ticket mode");
        }
        Console.WriteLine("PASS all 12 jobs: encrypted CMD204 purification/removal, CMD205 invest/reinvest/random book and CMD80 reinforcement/amplification");
        Console.WriteLine("PASS all 12 jobs: native equipment lock, unlock wait, cancellation, protected transactions and durable expiry");
    }

    private static void SaveState(string database, int characterId, WorldState state)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character";
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
        command.Parameters.AddWithValue("$character", characterId);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Upgrade wire fixture state write failed.");
    }

    private static async Task Barrier(NativeNetworkRecoverySelfTest.Client client)
    {
        await client.Send(439, []);
        Check((await client.ReadUntil(1, 439)).Body[0] == 1, "ordered upgrade response barrier");
    }

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native equipment upgrade wire selftest failed: " + operation);
    }
}
