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
            var accessories = job == 0 ? new[] { 20013, 22010, 24012, 440000, 450000 }.Select(id => Stock(id, 1)).ToArray() : [];
            if (job == 0)
            {
                var options = new NativeEquipmentOptions(new(1,5,8), new(41,4,2), default, 95, default, 0);
                seeded.Add(NativeItemFactory.Standalone.CreateRandomOptionEquipment(catalog.Get(2200103), 47, options));
                var necklace = NativeItemFactory.Standalone.CreateDefault(catalog.Get(20016),1,45);
                seeded.Add(necklace with { SealState=0, Attributes=35 });
                seeded.Add(necklace with { Slot=46, SealState=0, Attributes=227 });
                Stock(14,8);
                Stock(2660238,1);
                Stock(2660835,1);
                Stock(690000113,6);
                Stock(690001442,1);
                Stock(15,2);
                Stock(897,1);
                Stock(690000114,1);
                seeded.Add(necklace with {Slot=48, SealState=0, Attributes=3});
                seeded.Add(necklace with {Slot=49, SealState=0, Attributes=35});
                Stock(3326,100);
            }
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
            if (job == 0)
            {
                using var named = new PacketWriter();
                named.Byte(0); named.U16(47); named.U32(2200103); named.U16((ushort)materialSlot); named.U16(ushort.MaxValue);
                named.Dstr(System.Text.Encoding.UTF8.GetBytes(new string('魔',42)+"AB"));
                int begin = client.Seen.Count;
                await client.Send(80,named.ToArray()); await Barrier(client);
                var responses = client.Seen.Skip(begin).Where(p => p.Class == 1 && p.Id == 80).ToArray();
                var errors = new List<string>();
                if (responses.Length != 1 || responses[0].Body[0] != 1) errors.Add("128-byte option name");
                var tooLong = named.ToArray();
                tooLong[11] = 129;
                await client.Send(80,[..tooLong,65]);
                Check((await client.ReadUntil(1,80)).Body.AsSpan().StartsWith(NativeTownEconomyPackets.UpgradeUnavailable(19)),
                    "an oversized name releases the upgrade dialog before another operation");
                foreach (var accessory in accessories)
                {
                    byte[] ack = await Upgrade(0,accessory,material);
                    if (ack[0] != 1) errors.Add($"{accessory.ItemId} error={BitConverter.ToUInt16(ack,2)}");
                }
                Check(errors.Count == 0, string.Join(", ",errors));
                var reloaded = store.LoadCharacter(account.Id, role.Id, templates[job], archive).State;
                Check(reloaded.Items.Single(i => i.Location == "main" && i.Slot == 47) is { Attributes:1, RandomOptions.Second.Index:41 }
                    && accessories.All(a => reloaded.Items.Single(i => i.Location == "main" && i.Slot == a.Slot)
                        is { Durability:0, Attributes:1 }), "accessory, support, magic stone and long-name reinforcement persisted");
                async Task<byte[]> Wax(ushort slot,int wax)
                {
                    using var w=new PacketWriter();
                    w.U16(slot); w.I32(20016); w.U16((ushort)seeded.Single(i=>i.ItemId==wax).Slot);
                    int from=client.Seen.Count;
                    await client.Send(81,w.ToArray()); await Barrier(client);
                    var ack=client.Seen.Skip(from).SingleOrDefault(p=>p.Class==1 && p.Id==81);
                    if (ack==null) throw new InvalidDataException("CMD81 did not acknowledge wax");
                    if (ack.Body[0]==1) Check(client.Seen.Skip(from).Any(p=>p.Class==0 && p.Id==14 &&
                        BitConverter.ToUInt16(p.Body,3)==slot && p.Body[16]==1),"resealed equipment slot update");
                    return ack.Body;
                }
                Check((await Wax(45,2660835))[1]==22 && (await Wax(46,14))[1]==13, "wax quantity and seven-use limit");
                using var waxDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
                waxDb.Open();
                using var fault = waxDb.CreateCommand();
                fault.CommandText = "CREATE TRIGGER wax_fault BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'wax fault'); END";
                fault.ExecuteNonQuery();
                try
                {
                    Check((await Wax(45,14))[0]==0,"wax write fault must fail");
                    var rolledBack = store.LoadCharacter(account.Id,role.Id,templates[job],archive).State;
                    Check(rolledBack.Items.Single(i=>i.ItemId==14).Count==8
                        && rolledBack.Items.Single(i=>i.Location=="main" && i.Slot==45).SealState==0,
                        "wax and seal roll back together");
                }
                finally { fault.CommandText="DROP TRIGGER wax_fault"; fault.ExecuteNonQuery(); }
                var waxReply=await Wax(45,14);
                Check(waxReply[0]==1 && BitConverter.ToInt32(waxReply,3)==1 && BitConverter.ToUInt16(waxReply,7)==1,
                    "grade 19 rare equipment on second seal consumes seven wax");
                Check((await Wax(45,2660238))[1]==18 && (await Wax(46,2660238))[0]==1,
                    "one-shot wax refuses sealed equipment and can seal after seven normal uses");
                var sealedItems=store.LoadCharacter(account.Id,role.Id,templates[job],archive).State.Items;
                Check(sealedItems.Single(i=>i.Location=="main" && i.Slot==45) is { SealState:1, Attributes:67 }
                    && sealedItems.Single(i=>i.Location=="main" && i.Slot==46) is { SealState:1, Attributes:227 }
                    && sealedItems.All(i=>i.ItemId!=2660238) && sealedItems.Single(i=>i.ItemId==14).Count==1,
                    "wax charges and equipment state survive reload with reinforcement intact");
                Console.WriteLine("PASS CMD81 wax cost, rollback, retry, seven-seal limit, one-shot wax and persistent equipment update");
                foreach(int box in new[]{15,897,690000114})
                {
                    WorldItem Target()=>store.LoadCharacter(account.Id,role.Id,templates[job],archive).State.Items.Single(i=>i.Location=="main" && i.Slot==47);
                    var prior=Target();
                    var boxSlot=(ushort)seeded.Single(i=>i.ItemId==box).Slot;
                    using var gradeRequest=new PacketWriter();
                    gradeRequest.U16(47);gradeRequest.I32(prior.ItemId);gradeRequest.U16(boxSlot);
                    var command=client.Encode(81,gradeRequest.ToArray());
                    int firstGrade=client.Seen.Count;
                    await client.Write(command);await Barrier(client);
                    var ack=client.Seen.Skip(firstGrade).Single(p=>p.Class==1 && p.Id==81).Body;
                    Check(ack[0]==1 && BitConverter.ToUInt16(ack,1)==boxSlot &&
                        BitConverter.ToInt32(ack,3)==(box==15 ? 1 : 0) && BitConverter.ToUInt16(ack,7)==2,$"CMD81 grade box {box}: {Convert.ToHexString(ack)}");
                    var rolled=Target();
                    Check(rolled.AdditionalInfo!=prior.AdditionalInfo && rolled==prior with {AdditionalInfo=rolled.AdditionalInfo} &&
                        client.Seen.Skip(firstGrade).Any(p=>p.Class==0 && p.Id==14 && BitConverter.ToUInt16(p.Body,3)==47 &&
                        BitConverter.ToInt32(p.Body,9)==rolled.AdditionalInfo),"grade box only updates seed");
                    await client.Write(command);await Barrier(client);
                    Check(Target()==rolled,"grade box replay");
                }
                Check((await Wax(48,690000113))[0]==1 && (await Wax(49,690001442))[0]==1,"event wax and one-shot wax");
                var eventState=store.LoadCharacter(account.Id,role.Id,templates[job],archive).State;
                Check(eventState.Items.Single(i=>i.Location=="main" && i.Slot==48) is {SealState:1,Attributes:35} &&
                    eventState.Items.Single(i=>i.Location=="main" && i.Slot==49) is {SealState:1,Attributes:67} &&
                    eventState.Items.All(i=>i.ItemId is not (690000113 or 690001442 or 897 or 690000114)) &&
                    eventState.Items.Single(i=>i.ItemId==15).Count==1,"event wax, grade box persistence");
                Console.WriteLine("PASS CMD81 15/897/690000114 grade seed, options, replay and both event waxes");
                var ore=seeded.Single(i=>i.ItemId==3326);
                using var forge=new PacketWriter();
                forge.U16((ushort)targetSlot); forge.I32(target.ItemId); forge.U16((ushort)ore.Slot); forge.Ascii("");
                int forgeStart=client.Seen.Count;
                byte[] forgeFrame=client.Encode(436,forge.ToArray());
                await client.Write(forgeFrame); await Barrier(client);
                var result=client.Seen.Skip(forgeStart).SingleOrDefault(p=>p.Class==1 && p.Id==436);
                Check(result!=null && result.Body[0]==1 && BitConverter.ToUInt16(result.Body,1)==ore.Slot &&
                    BitConverter.ToInt32(result.Body,3)==99 && result.Body[7]==0 && result.Body[8]==0 &&
                    result.Body[9]==1 && BitConverter.ToUInt16(result.Body,10)==targetSlot,"first weapon forging receipt");
                await client.Write(forgeFrame); await Barrier(client);
                var forged=store.LoadCharacter(account.Id,role.Id,templates[job],archive).State;
                var forgedWeapon=forged.Items.Single(i=>i.Location=="main" && i.Slot==targetSlot);
                Check(forged.Items.Single(i=>i.ItemId==3326).Count==99 && (forgedWeapon.Attributes & 31)==7 &&
                    InventoryPackets.UpdatedSlot(forged,new(0,targetSlot,0))[30]==1,"forging persists independently of reinforcement and rejects replay");
                using var resources = new NativePvfResources(archive.Path,1);
                var forgeRequest=new ForgeRequest((ushort)targetSlot,(uint)target.ItemId,(ushort)ore.Slot);
                var unlucky=store.ForgeWeapon(role,resources,forgeRequest,_=>100000);
                Check(unlucky.Reply[8]==1 && unlucky.Reply[9]==1 && BitConverter.ToInt32(unlucky.Reply,3)==98,
                    "a missed forging roll consumes ore but preserves the previous level");
                var boundary=store.ForgeWeapon(role,resources,forgeRequest,_=>50000);
                Check(boundary.Reply[8]==0 && boundary.Reply[9]==2 && BitConverter.ToInt32(boundary.Reply,3)==97,
                    "forging succeeds on the inclusive PVF probability boundary");
                Console.WriteLine("PASS CMD436 weapon forging, material debit, failure, success boundary, replay and SQLite reload");
            }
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
