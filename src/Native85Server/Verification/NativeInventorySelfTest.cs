using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeInventorySelfTest
{
    internal static async Task Mileage(NativePvfArchive archive,string directory)
    {
        Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,"native85.db");
        var store=new LocalStore(path);
        var account=store.Login("mileage",20,1);
        var other=store.Login("unrelated",20,1);
        var template=CharacterTemplates.Load(archive)[0];
        Check(store.Create(account,"Mileage"u8.ToArray(),template)==0,"create mileage fixture");
        var role=store.Characters(account.Id).Single();
        var wallet=store.CreditCeraWallet(account.Id,new(9,3,5),"mileage-start","isolated balance");
        var gift=NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(1999),2,0);
        var grant=store.PickupMonsterStackable(account.Id,role.Id,template,archive,gift);
        Check(grant.Error==0,"grant two mileage items");
        int Stock()=>store.LoadCharacter(account.Id,role.Id,template,archive).State.Items.Where(i=>i.ItemId==1999).Sum(i=>i.Count);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path}.ToString());db.Open();
        using var sql=db.CreateCommand();
        using var trace=new StringWriter();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(archive,directory,trace);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        using var use=new PacketWriter();
        use.U16((ushort)grant.DestinationSlot);use.Byte(0);use.I32(1);use.I32(1999);use.I32(0);
        byte[] frame=client.Encode(44,use.ToArray());
        sql.CommandText="CREATE TRIGGER reject_mileage BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'mileage test'); END";
        sql.ExecuteNonQuery();
        await client.Write(frame);
        Check((await client.ReadUntil(1,44)).Body[0]==0 && Stock()==2 && store.GetCeraWallet(account.Id)==wallet,"1999 atomic rollback");
        sql.CommandText="DROP TRIGGER reject_mileage";sql.ExecuteNonQuery();
        int mark=client.Seen.Count;
        await client.Write(frame);
        var result=(await client.ReadUntil(1,44)).Body;
        var credited=wallet with {Mileage=4};
        Check(result[0]==1 && BitConverter.ToUInt16(result,1)==grant.DestinationSlot &&
            Stock()==1 && store.GetCeraWallet(account.Id)==credited,"1999 must debit one and credit exactly one mileage");
        Check(client.Seen.Skip(mark).Single(p=>p.Class==0 && p.Id==53).Body.AsSpan().StartsWith(NativeCeraPackets.Balance(credited)),
            "1999 balance notification");
        await client.Write(frame);
        Check((await client.ReadUntil(1,44)).Body[0]==0 && Stock()==1 && store.GetCeraWallet(account.Id)==credited,"1999 replay");
        sql.CommandText="SELECT COUNT(*) FROM native_cera_ledger WHERE mileage_delta=1 AND cera_delta=0 AND cera_point_delta=0";
        Check((long)sql.ExecuteScalar()! == 1 && store.GetCeraWallet(other.Id).Mileage==0,"1999 ledger and account isolation");
        await client.DisposeAsync();
        await using var again=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await again.Login(account.Login);await again.Select();
        await again.Send((ushort)CommandType.ENUM_CMDPACKET_CERA,[]);await again.ReadUntil(0,53);
        Check(again.Seen.Any(p=>p.Class==0 && p.Id==53 && p.Body.AsSpan().StartsWith(NativeCeraPackets.Balance(credited))),"1999 reselect wallet");
        store.CreditCeraWallet(account.Id,new(Mileage:int.MaxValue-4),"cap","isolated cap");
        await again.Send(44,use.ToArray());
        Check((await again.ReadUntil(1,44)).Body[0]==0 && Stock()==1 && store.GetCeraWallet(account.Id).Mileage==int.MaxValue,
            "1999 capped balance preserves voucher");
        Console.WriteLine("PASS mileage item 1999: rollback, same-frame retry, exact ledger, notification, replay, relog, account and cap");
    }

    internal static void Run(NativePvfArchive archive, string directory, CharacterTemplate template)
    {
        Directory.CreateDirectory(directory);
        VerifySkippedCharacterWrites(Path.Combine(directory, "character-writes.db"), template);
        string path = Path.Combine(directory, "native85.db");
        var store = new LocalStore(path);
        var account = store.Login("inventory-regression", 20, 1);
        LoadedCharacter Create(string name)
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), template) == 0, "create inventory fixture");
            var character = store.Characters(account.Id).Last();
            return store.LoadCharacter(account.Id, character.Id, template, archive);
        }
        LoadedCharacter Reload(LoadedCharacter role) => store.LoadCharacter(account.Id, role.Character.Id, template, archive);
        var role = Create("InventoryNew");
        Check(role.State.LuckPoint == 0 && Reload(role).State.LuckPoint == 0,
            "new 85A roles start with native zero LuckPoint and keep it across world-state persistence");
        var definitions = NativeItemCatalog.For(archive);
        var pickupRole = Create("PickupInventory");
        var potionDefinition = definitions.Get(8474);
        var groundPotion = new NativeItemFactory(1, 5489).CreateMonsterStackable(potionDefinition, 1).Item;
        var picked = store.PickupMonsterStackable(account.Id, pickupRole.Character.Id, template, archive, groundPotion);
        Check(picked.Error == 0 && picked.DestinationSlot == 3
            && Reload(pickupRole).State.Items.Single(item => item.ItemId == 8474).Count == 1,
            "ground stackable pickup commits the first native quick-slot insertion before reporting its slot");
        var mergedPickup = store.PickupMonsterStackable(account.Id, pickupRole.Character.Id, template, archive,
            groundPotion with { Count = 2 });
        Check(mergedPickup.Error == 0 && mergedPickup.DestinationSlot == picked.DestinationSlot
            && Reload(pickupRole).State.Items.Single(item => item.ItemId == 8474).Count == 3,
            "ground stackable pickup persists a same-slot quantity merge transactionally");
        var cargoMove = new InventoryMoveRequest(0, picked.DestinationSlot, 8474, 2, 2, 7, 0, 0, 0, 0);
        InventoryMoveResult Transfer(InventoryMoveRequest move) =>
            store.MoveInventory(account.Id, pickupRole.Character.Id, template, archive, move);
        var cube = new NativeItemFactory(1, 5489).CreateMonsterStackable(definitions.Get(3037), 4).Item;
        var pickedCube = store.PickupMonsterStackable(account.Id, pickupRole.Character.Id, template, archive, cube);
        Check(pickedCube.Error == 0 && definitions.Get(3037).StorageSlots(pickupRole.State.InventoryCapacity)
            .Contains(pickedCube.DestinationSlot), "material pickup uses its PVF inventory page");
        var drag = new InventoryMoveRequest(0, pickedCube.DestinationSlot, 3037, cube.Count, 0, 8, 0, 0, 0, 0);
        Check(Transfer(drag with { DestinationSlot = 2 }).Error != 0 && Transfer(drag).Error == 0
            && Reload(pickupRole).State.Items.Single(i => i.ItemId == 3037) == (cube with { Slot = 8 }),
            "manual CMD19 moves material into quick slot six while reserving the currency slots");
        Check(Transfer(drag with { SourceSlot = 8, DestinationSlot = pickedCube.DestinationSlot }).Error == 0
            && Reload(pickupRole).State.Items.Single(i => i.ItemId == 3037) == (cube with { Slot = pickedCube.DestinationSlot }),
            "dragging the material back preserves the entire stack after reloading from SQLite");
        Check(Transfer(drag).Error==0,"move material to quickbar before a further pickup");
        var extraCube=store.PickupMonsterStackable(account.Id,pickupRole.Character.Id,template,archive,cube);
        Check(extraCube.Error==0 && extraCube.DestinationSlot==8 &&
            Reload(pickupRole).State.Items.Single(i=>i.ItemId==3037) is { Slot:8,Count:8 },
            "ground pickup merges with an existing quickbar material");
        var fullCubeStack=Reload(pickupRole).State;
        fullCubeStack=fullCubeStack with { Items=fullCubeStack.Items.Select(i=>i.ItemId==3037 ? i with { Count=i.StackLimit } : i).ToArray() };
        Check(!LocalStore.TryInsertNativeItems(fullCubeStack,[(3037,1)],definitions,out var refused) && refused.State==fullCubeStack,
            "a full compatible quickbar stack cannot create a second material stack");
        Check(Transfer(cargoMove) is { Error: 0, DestinationSlot: 7 }
            && Reload(pickupRole).State.Items.Single(i => i.Location == "main" && i.ItemId == 8474).Count == 1,
            "a partial cargo deposit removes only the specified quantity from the bag");
        Check(Transfer(cargoMove with { SourceCount = 1, DestinationSlot = 0 }) is { Error: 0, DestinationSlot: 7 },
            "a later cargo deposit merges with the original stack even when an empty slot was requested");
        var withdraw = new InventoryMoveRequest(2, 7, 8474, 4, 0, -1, 0, 0, 0, 0);
        var beforeFailedWithdrawal = JsonSerializer.Serialize(Reload(pickupRole).State);
        Check(Transfer(withdraw).Error == 17 && Transfer(withdraw with { SourceCount = 0 }).Error == 17
            && JsonSerializer.Serialize(Reload(pickupRole).State) == beforeFailedWithdrawal,
            "rejected cargo withdrawals preserve both authoritative inventories");
        Check(Transfer(withdraw with { SourceCount = 1 }).DestinationSlot == picked.DestinationSlot
            && Transfer(withdraw with { SourceCount = 2 }).DestinationSlot == picked.DestinationSlot
            && Reload(pickupRole).State.Items.Single(i => i.ItemId == 8474) is { Location: "main", Count: 3 },
            "withdrawing a partial cargo stack and then the remainder restores the quickbar stack");
        string beforeUnsupportedPickup = JsonSerializer.Serialize(Reload(pickupRole).State);
        Check(store.PickupMonsterStackable(account.Id, pickupRole.Character.Id, template, archive,
                groundPotion with { ItemId = int.MaxValue }).Error == 23
            && JsonSerializer.Serialize(Reload(pickupRole).State) == beforeUnsupportedPickup,
            "invalid ground item identity is rejected without mutating the durable inventory");
        var timedPotion = groundPotion with { Durability = 8000 };
        var pickedTimed = store.PickupMonsterStackable(account.Id, pickupRole.Character.Id, template, archive, timedPotion);
        Check(pickedTimed.Error == 0 && pickedTimed.DestinationSlot != picked.DestinationSlot
            && Reload(pickupRole).State.Items.Single(item => item.Slot == pickedTimed.DestinationSlot && item.Location == "main")
                == timedPotion with { Slot = pickedTimed.DestinationSlot }
            && Reload(pickupRole).State.Items.Single(item => item.Slot == picked.DestinationSlot && item.Location == "main").Count == 3,
            "pickup preserves a separate expiration encoding instead of overwriting it with the existing stack");
        var pickupConflict = Create("PickupOldType");
        var boots = definitions.Get(100260012);
        var groundBoots = new NativeItemFactory(1, 5490).CreateMonsterEquipment(boots, rarity: 0,
            gradeAddInfo: 23207, upgrade: 0, damagedEquipmentRatio: NativeItemFarmingRules.For(archive).DamagedEquipmentRatio);
        var oldKinds = pickupConflict.State with
        {
            Items = [.. pickupConflict.State.Items,
                groundPotion with { Location = "main", Slot = 9, Stackable = false, StackLimit = 1 },
                groundBoots with { Location = "main", Slot = 65, Stackable = true, Identity = null }]
        };
        string oldKindsDocument = JsonSerializer.Serialize(oldKinds);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
            command.Parameters.AddWithValue("$document", oldKindsDocument);
            command.Parameters.AddWithValue("$id", pickupConflict.Character.Id);
            Check(command.ExecuteNonQuery() == 1, "seed records from before an item kind changed");
        }
        Check(store.PickupMonsterStackable(account.Id, pickupConflict.Character.Id, template, archive, groundPotion).Error == 19
            && store.PickupMonsterEquipment(account.Id, pickupConflict.Character.Id, template, archive, groundBoots).Error == 19
            && JsonSerializer.Serialize(Reload(pickupConflict).State) == oldKindsDocument,
            "both pickup paths preserve old item records when current definitions conflict with their stackability");
        var goldRole = Create("PickupGold");
        var goldPickup = store.PickupMonsterGold(account.Id, goldRole.Character.Id, template, archive, 1234);
        int expectedGold = Math.Min(1234, NativeGoldLimits.Load(archive).AtLevel(goldRole.Character.Level));
        Check(goldPickup.Error == 0 && goldPickup.Gained == expectedGold
            && Reload(goldRole).State.Money == expectedGold,
            "ground currency pickup applies the current PVF per-level money limit in its own durable transaction");
        var initialWeaponDefinition = definitions.Get(role.State.Items.Single(item => item.Slot == 11).ItemId);
        Check(role.State.InventoryCapacity == 0
            && initialWeaponDefinition.StorageSlots(0).SequenceEqual(Enumerable.Range(9, 40))
            && initialWeaponDefinition.StorageSlots(8).SequenceEqual(Enumerable.Range(9, 48))
            && initialWeaponDefinition.StorageSlots(16).SequenceEqual(Enumerable.Range(9, 56)),
            "native expansion values0/8/16 expose40/48/56 slots without granting locked positions");
        var weapon = role.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id", role.Character.Id);
            cmd.Parameters.AddWithValue("$state", JsonSerializer.Serialize(role.State with
                { Items = role.State.Items.Select(item => item == weapon ? item with { Attributes = 0xad } : item).ToArray() }));
            Check(cmd.ExecuteNonQuery() == 1, "seed +13 weapon with five reseals");
        }
        Check(!role.State.Items.Any(item => item.Location == "main") && role.State.InventoryRevision == 1,
            "new weapon is equipped once with no inventory duplicate");
        var unequip = new InventoryMoveRequest(3, 11, (uint)weapon.ItemId, 0, 0, 9, 0, 0, 0, 0);
        var removed = store.MoveInventory(account.Id, role.Character.Id, template, archive, unequip);
        Check(removed.Error == 0 && Reload(role).State.Items.Single(item => item.ItemId == weapon.ItemId).Slot == 9
            && !Reload(role).State.Items.Any(item => item.Location == "equipment" && item.Slot == 11),
            "manual unequip survives reload without forced re-equipping");
        var roster = new LocalStore(path).Characters(account.Id);
        Check(roster.Select(character => character.Slot).SequenceEqual(roster.Select(character => character.Slot).Distinct().Order())
            && roster.Single(character => character.Id == role.Character.Id).EquipmentView.All(item => item.Slot != 11)
            && roster.Single(character => character.Id == pickupRole.Character.Id).EquipmentView
                .SequenceEqual(pickupRole.State.Items.Where(item => item.Location == "equipment" && item.Slot <= 12)
                    .OrderBy(item => item.Slot).Select(item => new EquipmentAppearance(item.Slot, item.ItemId, item.Attributes))),
            "roster includes unequipped characters and associates sorted visible equipment with the correct role");
        string beforeLockedMove = JsonSerializer.Serialize(Reload(role).State);
        Check(store.MoveInventory(account.Id, role.Character.Id, template, archive,
            new(0, 9, (uint)weapon.ItemId, 0, 0, 49, 0, 0, 0, 0)).Error != 0
            && JsonSerializer.Serialize(Reload(role).State) == beforeLockedMove,
            "an unexpanded inventory cannot move an owned item into the first locked equipment-page slot");
        var equip = new InventoryMoveRequest(0, 9, (uint)weapon.ItemId, 0, 3, 11, 0, 0, 0, 0);
        string beforeReject = JsonSerializer.Serialize(Reload(role).State);
        Check(store.MoveInventory(account.Id, role.Character.Id, template, archive, equip with { SourceItem = 1 }).Error != 0
            && store.MoveInventory(account.Id, role.Character.Id, template, archive, equip with { DestinationSlot = 13 }).Error != 0
            && JsonSerializer.Serialize(Reload(role).State) == beforeReject, "invalid item identity and equipment slot preserve inventory");
        Check(store.MoveInventory(account.Id, role.Character.Id, template, archive, equip).Error == 0,
            "owned starting weapon can be equipped again");
        var reselected = Reload(role);
        var rosterRole = store.LobbyRoster(account).Roles.Single(c => c.Id == role.Character.Id);
        var channel = ChannelCatalog.Enabled(archive).First();
        var names = new NativeCharacterNames(archive);
        var pvp = channel with { Environment = 15 };
        var rules = new NativePvpChannelRules(archive).CharacterDisplay(pvp);
        var pvpMinimum = WorldPackets.Minimum(reselected, 1, pvp, account, display: rules);
        var pvpDetail = WorldPackets.Detail(reselected, 1, display: rules);
        Check(pvpMinimum[11 + rosterRole.Name.Length] == 70 &&
            BinaryPrimitives.ReadInt32LittleEndian(pvpDetail.AsSpan(5)) == NativeCharacterInitialData.LevelExperience(archive, 70)
            && reselected.Character.Level == 1, "PvP level revision changes the town presentation independently of saved progress");
        foreach (bool suppress in new[] { false, true })
        {
            var list = LobbyPackets.Roster(account, [rosterRole], names, default, suppress);
            var minimum = WorldPackets.Minimum(reselected, 1, channel, account, display: new(suppress, null));
            var detail = WorldPackets.Detail(reselected, 1, display: new(suppress, null));
            int nameLength = rosterRole.Name.Length;
            int listSlot = 23 + nameLength, townSlot = 16 + nameLength;
            int detailSlot = 16 + reselected.State.Stats.Length;
            Check(list[listSlot] == 11 && minimum[townSlot] == 11 && detail[detailSlot] == 11
                && list[listSlot + 13] == (suppress ? 0 : 26) && minimum[townSlot + 13] == (suppress ? 0 : 26)
                && detail[detailSlot + 9] == (suppress ? 0xa0 : 0xad),
                "re-equipped +13 weapon preserves reseals and uses the selected channel in all three USERINFO modes");
        }
        int durabilityBefore = Reload(role).State.Items.Single(item => item.Slot == 11).Durability;
        Check(store.UseEquipment(account.Id, role.Character.Id, template, archive, 11).Error == 0
            && Reload(role).State.Items.Single(item => item.Slot == 11).Durability == durabilityBefore - 1
            && store.UseEquipment(account.Id, role.Character.Id, template, archive, 26).Error == 19
            && store.UseEquipment(account.Id, role.Character.Id, template, archive, 27).Error == 1,
            "native equipment use persists one durability decrement and rejects empty or invalid slots");

        // Reproduce both historical stores: an old sidecar has main slot 9,
        // whereas the earlier creation-only table recorded its gift at slot 0.
        foreach (bool sidecar in new[] { true, false })
        {
            var legacy = Create(sidecar ? "LegacySidecar" : "LegacyRows");
            using var db = new SqliteConnection($"Data Source={path}"); db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT id FROM character_items WHERE character_id=$id AND slot=11 AND location='equipment'";
            command.Parameters.AddWithValue("$id", legacy.Character.Id);
            long rowId = Convert.ToInt64(command.ExecuteScalar());
            command.CommandText = "UPDATE character_items SET location='main',slot=$slot WHERE id=$row";
            command.Parameters.AddWithValue("$slot", sidecar ? 9 : 0); command.Parameters.AddWithValue("$row", rowId);
            command.ExecuteNonQuery();
            command.Parameters.Clear(); command.Parameters.AddWithValue("$id", legacy.Character.Id);
            if (sidecar)
            {
                var old = legacy.State with { InventoryRevision = 0, Items = legacy.State.Items.Select(item => item.Slot == 11
                    ? item with { Location = "main", Slot = 9, Durability = 7 } : item).ToArray() };
                command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
                command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(old));
            }
            else command.CommandText = "DELETE FROM character_world_state WHERE character_id=$id";
            command.ExecuteNonQuery();
            var migrated = Reload(legacy);
            command.Parameters.Clear(); command.Parameters.AddWithValue("$row", rowId);
            command.CommandText = "SELECT location||':'||slot||':'||count FROM character_items WHERE id=$row";
            Check(Equals(command.ExecuteScalar(), "equipment:11:1")
                && migrated.State.Items.Count(item => item.ItemId == weapon.ItemId) == 1
                && (!sidecar || migrated.State.Items.Single(item => item.Slot == 11).Durability == 7),
                "legacy starting weapon migration retains row identity, quantity and durability");
        }

        var rewards = NativeTutorialRewards.Load(archive);
        var itemCatalog = NativeItemCatalog.For(archive);
        var oldStack = role.State with { Items = [..role.State.Items, new WorldItem("main", 3, 8474, 7, 0, true, 1000)] };
        var mergedReward = LocalStore.InsertNativeItems(oldStack, [(8474, 1)], itemCatalog);
        Check(mergedReward.State.Items.Single(item => item.ItemId == 8474).Count == 8
            && mergedReward.Changed.Single() == new ItemGrant(3, 8474, 1),
            "native grant ACK reports the added quantity separately from the resulting stack total");
        var previousStock = timedPotion with { Slot = 3, Count = 7 };
        var separated = LocalStore.InsertNativeItems(role.State with { Items = [..role.State.Items, previousStock] },
            [(8474, 1)], itemCatalog);
        Check(separated.State.Items.Contains(previousStock)
            && separated.State.Items.Single(item => item.ItemId == 8474 && item.Slot != 3).Durability == groundPotion.Durability
            && separated.Changed.Single().Slot != 3,
            "new grants preserve the stored expiration of earlier stock and report the newly used slot");
        var realQuestItems = LocalStore.InsertNativeItems(role.State, [(1055, 3), (1004, 3), (100260012, 1)], itemCatalog);
        var questBoots = realQuestItems.State.Items.Single(item => item.ItemId == 100260012);
        Check(realQuestItems.State.Items.Single(item => item.ItemId == 1055).Count == 3
            && realQuestItems.State.Items.Single(item => item.ItemId == 1004).Count == 3
            && questBoots.Location == "main" && questBoots.Slot == 9 && questBoots.Durability == 20
            && itemCatalog.Get(100260012).CanEquip(role.Character, 16)
            && !itemCatalog.Get(100260012).CanEquip(role.Character, 11),
            "real first-quest items resolve through stackable/equipment lists with native shoes slot16 and durability");
        var awarded = store.SetTutorialFlag(account.Id, role.Character.Id, 38, rewards, 1);
        var potion = awarded.RewardItems!.Single();
        byte[] ack = InventoryPackets.TutorialReward(awarded.RewardItems!, awarded.State);
        Check(awarded.Changed && potion.Slot == 3 && potion.ItemId == 8474 && potion.Count == 1
            && Reload(role).State.Items.Single(item => item.ItemId == 8474).StackLimit == 1000
            && ack.Length == 12 && ack[0] == 1 && ack[1] == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(2)) == 3
            && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(4)) == 8474
            && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(8)) == 1,
            "PVF flag38 inserts one HP potion into quickslot3 with native reward ACK");
        Check(store.SetTutorialFlag(account.Id, role.Character.Id, 38, rewards, 1).RewardItems == null
            && Reload(role).State.Items.Single(item => item.ItemId == 8474).Count == 1,
            "repeated reward request does not duplicate the potion");
        // Reproduce an owned stack built by ordinary gameplay, then exercise
        // the actual persisted split and merge owners rather than a model.
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var command = db.CreateCommand();
            var existing = Reload(role).State;
            var stacked = existing with { Items = [..existing.Items.Select(item => item.ItemId == 8474 ? item with { Count = 8 } : item),
                new WorldItem("main", 65, 8474, 3, 0, true, 1000)] };
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id; UPDATE character_items SET count=8 WHERE character_id=$id AND item_id=8474; INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',65,8474,3)";
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(stacked)); command.Parameters.AddWithValue("$id", role.Character.Id);
            command.ExecuteNonQuery();
        }
        var stackSwap = new InventoryMoveRequest(0, 3, 8474, 8, 0, 65, 8474, 0, 0, 0);
        Check(store.MoveInventory(account.Id, role.Character.Id, template, archive, stackSwap).Error == 0
            && Reload(role).State.Items.Single(item => item.Location == "main" && item.Slot == 3).Count == 3
            && Reload(role).State.Items.Single(item => item.Location == "main" && item.Slot == 65).Count == 8,
            "native CMD19 swaps both complete stacks even when their item IDs match");
        var missed = Create("MissedReward");
        store.SetTutorialFlag(account.Id, missed.Character.Id, 38);
        VerifySkippedTutorialRewardReceipt(path, store, missed, rewards);
        Check(store.SetTutorialFlag(account.Id, missed.Character.Id, 38, rewards, 1, true).RewardItems == null,
            "replaying successful recovery does not issue the reward twice");
        var consume = new InventoryConsumeRequest(0, [new(0, 3, 8474, 1)], 0);
        Check(store.ConsumeItems(account.Id, missed.Character.Id, template, archive,
                consume with { Items = [new(0, 3, 8474, 2)] }) == null
            && Reload(missed).State.Items.Single(item => item.ItemId == 8474).Count == 1,
            "over-consumption leaves the owned potion intact");
        VerifySkippedInventoryDelete(path, store, missed, template, archive, consume);
        Check(store.ConsumeItems(account.Id, missed.Character.Id, template, archive, consume) == null
            && store.SetTutorialFlag(account.Id, missed.Character.Id, 38, rewards, 1, true).RewardItems == null,
            "consumption commits once and its receipt prevents reward recovery after use");

        var cooldownRole = Create("StackableCooldown");
        var cooldownInsert = LocalStore.InsertNativeItems(cooldownRole.State, [(2600027, 2)], itemCatalog);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.Parameters.AddWithValue("$id", cooldownRole.Character.Id);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(cooldownInsert.State));
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; command.ExecuteNonQuery();
            foreach (var grant in cooldownInsert.Changed)
            {
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", cooldownRole.Character.Id);
                command.Parameters.AddWithValue("$slot", grant.Slot); command.Parameters.AddWithValue("$item", grant.ItemId);
                command.Parameters.AddWithValue("$count", grant.Count);
                command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,$count)";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        var cooldownItem = cooldownInsert.Changed.Single();
        var cooldownRequest = new NativeStackableUseRequest(checked((ushort)cooldownItem.Slot), 0, 1, 2600027, 0);
        var stackableUseTime = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        foreach(var (id,amount) in new[]{(690000428,1),(690000461,5),(690000462,10),(690000658,5)})
        {
            var creditRole=cooldownRole.Character;
            var wallet=store.GetCeraWallet(account.Id);
            var grant=store.PickupMonsterStackable(account.Id,creditRole.Id,template,archive,
                NativeItemFactory.Standalone.CreateDefault(itemCatalog.Get(id),1,0));
            Check(grant.Error==0,$"D point grant {id}");
            var use=new NativeStackableUseRequest((ushort)grant.DestinationSlot,0,1,id,0);
            if(id==690000428)
            {
                using var failureDb=new SqliteConnection($"Data Source={path}");
                failureDb.Open(); using var fail=failureDb.CreateCommand();
                fail.CommandText="CREATE TRIGGER fail_credit BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'D point rollback'); END";
                fail.ExecuteNonQuery();
                bool failed=false;
                try {store.UseStackable(account.Id,creditRole.Id,template,archive,use,3,4,true,stackableUseTime);}
                catch(SqliteException e) when(e.SqliteExtendedErrorCode==1811) {failed=true;}
                finally {fail.CommandText="DROP TRIGGER fail_credit";fail.ExecuteNonQuery();}
                Check(failed && store.GetCeraWallet(account.Id)==wallet && Reload(cooldownRole).State.Items.Any(i=>i.ItemId==id),
                    "D point balance and item rollback");
                fail.CommandText="SELECT count(*) FROM native_cera_ledger WHERE reference LIKE 'dpoint:%'";
                Check(Convert.ToInt32(fail.ExecuteScalar())==0,"D point ledger rollback");
            }
            var result=store.UseStackable(account.Id,creditRole.Id,template,archive,use,3,4,true,stackableUseTime);
            Check(result.Error==0 && Reload(cooldownRole).State.Items.All(i=>i.ItemId!=id) &&
                store.GetCeraWallet(account.Id)==wallet with {CeraPoint=wallet.CeraPoint+amount},$"D point redemption {id}");
            Check(store.UseStackable(account.Id,creditRole.Id,template,archive,use,3,4,true,stackableUseTime).Error==23,
                "D point spent slot cannot be reused");
        }
        var cooldownUse = store.UseStackable(account.Id, cooldownRole.Character.Id, template, archive,
            cooldownRequest, 5, 2, false, stackableUseTime);
        long cooldownExpiry = cooldownUse.Loaded.State.CoolTimeItems.Single().ExpireUtcSecond;
        Check(cooldownUse.Error == 0 && cooldownUse.CoolTimeChanged && cooldownExpiry == 1800001800
            && Reload(cooldownRole).State.Items.Single(item => item.ItemId == 2600027).Count == 1,
            "CMD44 inventory transaction consumes one item and saves PVF 1800-second cooldown");
        var deniedCooldown = store.UseStackable(account.Id, cooldownRole.Character.Id, template, archive,
            cooldownRequest, 5, 2, false, stackableUseTime.AddSeconds(599));
        Check(deniedCooldown.Error == 19
            && Reload(cooldownRole).State.Items.Single(item => item.ItemId == 2600027).Count == 1,
            "CMD44 cooldown denies early reuse without consuming inventory");
        var expiredCooldown = store.UseStackable(account.Id, cooldownRole.Character.Id, template, archive,
            cooldownRequest, 5, 2, false, DateTimeOffset.FromUnixTimeSeconds(cooldownExpiry));
        Check(expiredCooldown.Error == 0
            && expiredCooldown.Loaded.State.CoolTimeItems.Single().ExpireUtcSecond == cooldownExpiry + 1800
            && !Reload(cooldownRole).State.Items.Any(item => item.ItemId == 2600027),
            "CMD44 accepts reuse at the exact native expire_tick equality boundary");

        var overflowRole = Create("StackableCooldownOverflow");
        var overflowInsert = LocalStore.InsertNativeItems(overflowRole.State, [(2600027, 2)], itemCatalog);
        var fullCooldownState = overflowInsert.State with
        {
            CoolTimeItems = Enumerable.Range(100000, 50)
                .Select(id => new WorldCoolTimeItem(id, 1800000300)).ToArray()
        };
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.Parameters.AddWithValue("$id", overflowRole.Character.Id);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(fullCooldownState));
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; command.ExecuteNonQuery();
            foreach (var grant in overflowInsert.Changed)
            {
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", overflowRole.Character.Id);
                command.Parameters.AddWithValue("$slot", grant.Slot); command.Parameters.AddWithValue("$item", grant.ItemId);
                command.Parameters.AddWithValue("$count", grant.Count);
                command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,$count)";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        var overflowSlot = checked((ushort)overflowInsert.Changed.Single().Slot);
        var overflowRequest = new NativeStackableUseRequest(overflowSlot, 0, 1, 2600027, 0);
        var overflowUse = store.UseStackable(account.Id, overflowRole.Character.Id, template, archive,
            overflowRequest, 5, 2, false, stackableUseTime);
        Check(overflowUse.Error == 0 && overflowUse.SessionCooldown?.ItemId == 2600027
            && overflowUse.Loaded.State.CoolTimeItems.Length == 50
            && overflowUse.Loaded.State.Items.Single(item => item.ItemId == 2600027).Count == 1
            && Reload(overflowRole).State.Items.Single(item => item.ItemId == 2600027).Count == 1,
            "native 50-entry cooldown table keeps a 51st cooldown in session memory while persisting the consumed inventory count");
        var overflowReuse = store.UseStackable(account.Id, overflowRole.Character.Id, template, archive,
            overflowRequest, 5, 2, false, stackableUseTime,
            [overflowUse.SessionCooldown!]);
        Check(overflowReuse.Error == 19 && overflowReuse.Loaded.State.CoolTimeItems.Length == 50,
            "native unpersisted overflow cooldown still blocks same-session reuse");

        var unlimitedWasteRole = Create("UnlimitedWasteUse");
        var unlimitedWasteInsert = LocalStore.InsertNativeItems(unlimitedWasteRole.State, [(1143, 1)], itemCatalog);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.Parameters.AddWithValue("$id", unlimitedWasteRole.Character.Id);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(unlimitedWasteInsert.State));
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; command.ExecuteNonQuery();
            foreach (var grant in unlimitedWasteInsert.Changed)
            {
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", unlimitedWasteRole.Character.Id);
                command.Parameters.AddWithValue("$slot", grant.Slot); command.Parameters.AddWithValue("$item", grant.ItemId);
                command.Parameters.AddWithValue("$count", grant.Count);
                command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,$count)";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        var unlimitedWasteItem = unlimitedWasteInsert.Changed.Single();
        var unlimitedWasteUse = store.UseStackable(account.Id, unlimitedWasteRole.Character.Id, template, archive,
            new(checked((ushort)unlimitedWasteItem.Slot), 0, 1, 1143, 0),
            5, 2, false, stackableUseTime);
        Check(unlimitedWasteUse.Error == 0
            && Reload(unlimitedWasteRole).State.Items.Single(item => item.ItemId == 1143).Count == 1,
            "native unlimited-waste use returns success without decrementing the owned item");

        var failureRole = Create("StackableFailure");
        var failureInsert = LocalStore.InsertNativeItems(failureRole.State, [(2600027, 1)], itemCatalog);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.Parameters.AddWithValue("$id", failureRole.Character.Id);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(failureInsert.State));
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; command.ExecuteNonQuery();
            foreach (var grant in failureInsert.Changed)
            {
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", failureRole.Character.Id);
                command.Parameters.AddWithValue("$slot", grant.Slot); command.Parameters.AddWithValue("$item", grant.ItemId);
                command.Parameters.AddWithValue("$count", grant.Count);
                command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,$count)";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        var beforeUseFailure = Reload(failureRole);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var trigger = db.CreateCommand();
            trigger.CommandText = "CREATE TRIGGER isolated_use_stackable_failure BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated CMD44 transaction failure'); END";
            trigger.ExecuteNonQuery();
            try
            {
                bool useFailed = false;
                try { store.UseStackable(account.Id, failureRole.Character.Id, template, archive,
                    cooldownRequest with { Slot = checked((ushort)failureInsert.Changed.Single().Slot), Argument2 = 2600027 },
                    5, 2, false, stackableUseTime); }
                catch (SqliteException) { useFailed = true; }
                var afterUseFailure = Reload(failureRole);
                Check(useFailed && JsonSerializer.Serialize(beforeUseFailure.State) == JsonSerializer.Serialize(afterUseFailure.State),
                    "CMD44 database failure rolls back both stack decrement and cooldown expiry");
            }
            finally { trigger.CommandText = "DROP TRIGGER isolated_use_stackable_failure"; trigger.ExecuteNonQuery(); }
        }

        var effectRole = Create("StackableEffectMaintenance");
        var effectInsert = LocalStore.InsertNativeItems(effectRole.State, [(1148, 1)], itemCatalog);
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.Parameters.AddWithValue("$id", effectRole.Character.Id);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(effectInsert.State));
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; command.ExecuteNonQuery();
            foreach (var grant in effectInsert.Changed)
            {
                command.Parameters.Clear(); command.Parameters.AddWithValue("$id", effectRole.Character.Id);
                command.Parameters.AddWithValue("$slot", grant.Slot); command.Parameters.AddWithValue("$item", grant.ItemId);
                command.Parameters.AddWithValue("$count", grant.Count);
                command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,$item,$count)";
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        var effectRequest = new NativeStackableUseRequest(checked((ushort)effectInsert.Changed.Single().Slot), 0, 1, 1148, 0);
        var effectUsed = store.UseStackable(account.Id, effectRole.Character.Id, template, archive,
            effectRequest, 5, 2, false, stackableUseTime);
        var afterEffect = Reload(effectRole).State;
        Check(effectUsed.Error == 0 && !afterEffect.Items.Any(item => item.ItemId == 1148)
            && afterEffect.EffectItems.Single() == new WorldEffectItem(1148,stackableUseTime.ToUnixTimeSeconds()+60,true)
            && afterEffect.CoolTimeItems.Single().ExpireUtcSecond == stackableUseTime.ToUnixTimeSeconds()+600,
            "the stat potion's one-minute effect and ten-minute cooldown persist independently");

        var full = Create("InventoryFull");
        var filled = full.State with { Items = full.State.Items.Concat(Enumerable.Range(3, 6).Concat(Enumerable.Range(65, 40 + full.State.InventoryCapacity))
            .Select(slot => new WorldItem("main", slot, 8474, 1000, 0, true, 1000))).ToArray() };
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(filled)); command.Parameters.AddWithValue("$id", full.Character.Id);
            command.ExecuteNonQuery();
            command.Parameters.Clear(); command.Parameters.AddWithValue("$id", full.Character.Id);
            command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,'main',$slot,8474,1000)";
            var slotParameter = command.Parameters.Add("$slot", SqliteType.Integer);
            foreach (var item in filled.Items.Where(item => item.Location == "main")) { slotParameter.Value = item.Slot; command.ExecuteNonQuery(); }
        }
        bool rejected = false;
        try { store.SetTutorialFlag(account.Id, full.Character.Id, 38, rewards, 1); }
        catch (InvalidDataException) { rejected = true; }
        using (var db = new SqliteConnection($"Data Source={path}"))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM character_tutorial_rewards WHERE character_id=$id";
            command.Parameters.AddWithValue("$id", full.Character.Id);
            Check(rejected && Convert.ToInt32(command.ExecuteScalar()) == 0
                && JsonSerializer.Serialize(Reload(full).State) == JsonSerializer.Serialize(filled),
                "full inventory rolls back tutorial flag, reward receipt and item changes together");
        }
        var fullGroundState = JsonSerializer.Serialize(Reload(full).State);
        var groundRegistry = new NativeGroundItemRegistry(400);
        var throwItem = NativeItemFactory.Standalone.CreateMonsterStackable(definitions.Get(6004), 1).Item;
        var groundThrow = groundRegistry.Register(throwItem, 62525, amplifierResolved: true);
        var fullPickup = store.PickupMonsterStackable(account.Id, full.Character.Id, template, archive, groundThrow.Item);
        Check(fullPickup.Error == 4 && groundRegistry.TryGet(groundThrow.UniqueId, out var stillGround)
            && ReferenceEquals(stillGround, groundThrow)
            && JsonSerializer.Serialize(Reload(full).State) == fullGroundState,
            "full-bag CMD43 returns native error4, preserves the ground UID and leaves the durable inventory unchanged");
        VerifyMalformedState(path, store, role, template, archive);
        Console.WriteLine("PASS native inventory migration, equip transactions, PVF reward delivery, recovery and rollback");
    }

    private static void VerifySkippedCharacterWrites(string path, CharacterTemplate template)
    {
        var store = new LocalStore(path);
        var account = store.Login("character-write-fixture", 20, 1);
        byte[] name = "WriteFixture"u8.ToArray();
        Check(template.StartingItems.Count > 0, "the character write fixture has a mandatory initial item");
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        using var sql = db.CreateCommand();
        void Execute(string statement)
        {
            sql.CommandText = statement;
            sql.ExecuteNonQuery();
        }
        long Scalar(string statement)
        {
            sql.CommandText = statement;
            return (long)sql.ExecuteScalar()!;
        }
        byte Create() => store.Create(account, name, template);
        foreach (string table in new[] { "characters", "character_items", "character_world_state" })
        {
            Execute($"CREATE TRIGGER isolated_skip_character_write BEFORE INSERT ON {table} BEGIN SELECT RAISE(IGNORE); END");
            try
            {
                Check(Create() == 19 && Scalar("SELECT COUNT(*) FROM characters") == 0
                    && Scalar("SELECT COUNT(*) FROM character_items") == 0 && Scalar("SELECT COUNT(*) FROM character_world_state") == 0,
                    $"a skipped insert into {table} rejects creation without leaving a role or its items");
            }
            finally { Execute("DROP TRIGGER isolated_skip_character_write"); }
        }
        Check(Create() == 0 && Create() == 24, "the same name succeeds after storage recovers and remains reserved");
        var role = store.Characters(account.Id).Single();
        (long Id, string Location, long Slot, long ItemId, long Count)[] ReadItems()
        {
            sql.CommandText = "SELECT id,location,slot,item_id,count FROM character_items ORDER BY id";
            using var rows = sql.ExecuteReader();
            var items = new List<(long, string, long, long, long)>();
            while (rows.Read())
                items.Add((rows.GetInt64(0), rows.GetString(1), rows.GetInt64(2), rows.GetInt64(3), rows.GetInt64(4)));
            return items.ToArray();
        }
        var initialItems = ReadItems();
        Check(role.EquipmentView.SequenceEqual(initialItems.Where(i => i.Location == "equipment" && i.Slot <= 12)
            .OrderBy(i => i.Slot).Select(i => new EquipmentAppearance((int)i.Slot, (int)i.ItemId, 0))),
            "first roster reads the equipment committed at character creation");
        Check(initialItems.Select(item => (item.Location, item.Slot, item.ItemId, item.Count))
            .SequenceEqual(template.StartingItems.Select(i => (i.Location, (long)i.Slot, (long)i.ItemId, (long)i.Count))),
            "retried creation saves the complete initial inventory");
        var created = DateTimeOffset.FromUnixTimeSeconds(Scalar("SELECT created_utc FROM characters"));
        DateTimeOffset deleteAt = created.AddDays(2);
        byte Delete(DateTimeOffset time) => store.Delete(account.Id, role.Id, name, time);
        Check(Delete(created) == 22, "same-day deletion remains prohibited");
        Execute("CREATE TRIGGER isolated_skip_character_delete BEFORE INSERT ON character_deletions BEGIN SELECT RAISE(IGNORE); END");
        try
        {
            Check(Delete(deleteAt) == 2 && Scalar("SELECT COUNT(*) FROM character_deletions") == 0
                && Scalar("SELECT slot FROM characters") == role.Slot && ReadItems().SequenceEqual(initialItems),
                "a skipped deletion receipt preserves the roster slot and inventory");
        }
        finally { Execute("DROP TRIGGER isolated_skip_character_delete"); }
        Check(Delete(deleteAt) == 0 && Delete(deleteAt) == 21
            && store.Characters(account.Id).Count == 0 && Scalar("SELECT slot FROM characters") == -role.Id
            && Scalar("SELECT COUNT(*) FROM character_deletions") == 1
            && Scalar("SELECT character_id FROM character_deletions") == role.Id
            && Scalar("SELECT original_slot FROM character_deletions") == role.Slot
            && Scalar("SELECT deleted_utc FROM character_deletions") == deleteAt.ToUnixTimeSeconds()
            && ReadItems().SequenceEqual(initialItems), "the same delete commits one receipt, preserves items and cannot be applied twice");
    }

    private static void VerifySkippedTutorialRewardReceipt(string path, LocalStore store, LoadedCharacter role,
        NativeTutorialRewards rewards)
    {
        int characterId = role.Character.Id;
        TutorialFlagUpdate Recover() => store.SetTutorialFlag(role.Character.AccountId, characterId, 38, rewards, 1, true);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        using var read = db.CreateCommand();
        read.CommandText = """
            SELECT document,
                (SELECT COALESCE(SUM(count),0) FROM character_items WHERE character_id=$character AND item_id=8474),
                (SELECT COUNT(*) FROM character_tutorial_rewards WHERE character_id=$character AND flag=38)
            FROM character_world_state WHERE character_id=$character
            """;
        read.Parameters.AddWithValue("$character", characterId);
        (string Document, long Items, long Receipts) ReadSaved()
        {
            using var row = read.ExecuteReader();
            Check(row.Read(), "read isolated reward persistence");
            return (row.GetString(0), row.GetInt64(1), row.GetInt64(2));
        }
        var before = ReadSaved();
        Check(before is { Items: 0, Receipts: 0 }, "the isolated recovery starts without the item or a receipt");

        using var trigger = db.CreateCommand();
        trigger.CommandText = FormattableString.Invariant($"""
            CREATE TRIGGER isolated_skip_tutorial_reward_receipt BEFORE INSERT ON character_tutorial_rewards
            WHEN NEW.character_id = {characterId}
            BEGIN SELECT RAISE(IGNORE); END
            """);
        trigger.ExecuteNonQuery();
        try
        {
            bool rejected = false;
            try { _ = Recover(); }
            catch (InvalidDataException error) when (error.Message == "教程奖励回执写入失败。") { rejected = true; }
            Check(rejected && ReadSaved() == before,
                "a skipped reward receipt rolls back the world document, inventory and receipt");
        }
        finally
        {
            trigger.CommandText = "DROP TRIGGER isolated_skip_tutorial_reward_receipt";
            trigger.ExecuteNonQuery();
        }
        var recovered = Recover();
        var saved = ReadSaved();
        Check(recovered.RewardItems?.Single() is { ItemId: 8474, Count: 1 }
            && saved is { Items: 1, Receipts: 1 } && saved.Document == JsonSerializer.Serialize(recovered.State),
            "identical recovery succeeds once in both inventory representations with a matching receipt");
    }

    private static void VerifySkippedInventoryDelete(string path, LocalStore store, LoadedCharacter role,
        CharacterTemplate template, NativePvfArchive archive, InventoryConsumeRequest consume)
    {
        int characterId = role.Character.Id;
        long itemId = consume.Items.Single().ItemId;
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        db.Open();
        using var read = db.CreateCommand();
        read.Parameters.AddWithValue("$character", characterId);
        string ReadDocument()
        {
            read.CommandText = "SELECT document FROM character_world_state WHERE character_id=$character";
            return (string)read.ExecuteScalar()!;
        }
        List<(long Id, string Location, int Slot, long ItemId, int Count)> ReadItems()
        {
            read.CommandText = "SELECT id,location,slot,item_id,count FROM character_items WHERE character_id=$character ORDER BY id";
            using var rows = read.ExecuteReader();
            var items = new List<(long, string, int, long, int)>();
            while (rows.Read()) items.Add((rows.GetInt64(0), rows.GetString(1), rows.GetInt32(2), rows.GetInt64(3), rows.GetInt32(4)));
            return items;
        }
        string beforeDocument = ReadDocument();
        var beforeItems = ReadItems();
        var consumed = beforeItems.Single(row => row.ItemId == itemId);
        Check(consumed is { Location: "main", Count: 1 },
            "the isolated item row starts with one unit");

        using var trigger = db.CreateCommand();
        trigger.CommandText = FormattableString.Invariant($"""
            CREATE TRIGGER isolated_skip_item_delete BEFORE DELETE ON character_items
            WHEN OLD.id = {consumed.Id}
            BEGIN SELECT RAISE(IGNORE); END
            """);
        trigger.ExecuteNonQuery();
        try
        {
            bool rejected = false;
            try { _ = store.ConsumeItems(role.Character.AccountId, characterId, template, archive, consume); }
            catch (InvalidDataException error) when (error.Message == "物品事务删除失败。") { rejected = true; }
            Check(rejected && ReadDocument() == beforeDocument && ReadItems().SequenceEqual(beforeItems),
                "a skipped deletion rolls back all staged rows and preserves the original world document for retry");
        }
        finally
        {
            trigger.CommandText = "DROP TRIGGER isolated_skip_item_delete";
            trigger.ExecuteNonQuery();
        }
        var retried = store.ConsumeItems(role.Character.AccountId, characterId, template, archive, consume);
        Check(retried != null && !retried.State.Items.Any(item => item.ItemId == itemId)
            && ReadDocument() == JsonSerializer.Serialize(retried.State)
            && ReadItems().SequenceEqual(beforeItems.Where(row => row.Id != consumed.Id)),
            "retry consumes the last unit in both representations and preserves every other row");
    }

    private static void VerifyMalformedState(string path, LocalStore store, LoadedCharacter role,
        CharacterTemplate template, NativePvfArchive archive)
    {
        int accountId = role.Character.AccountId, characterId = role.Character.Id;
        string valid = JsonSerializer.Serialize(store.LoadCharacter(accountId, characterId, template, archive).State);
        using var db = new SqliteConnection($"Data Source={path}");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$id", characterId);
        var document = cmd.Parameters.Add("$document", SqliteType.Text);
        void Replace(string value)
        {
            cmd.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
            document.Value = value;
            Check(cmd.ExecuteNonQuery() == 1, "install isolated persisted-state fixture");
        }
        foreach (var corrupt in new[] { "{", """{"Stats":null}""",
            JsonSerializer.Serialize(role.State with { Items = [null!] }),
            JsonSerializer.Serialize(role.State with { Coins = -1 }) })
        {
            Replace(corrupt);
            bool Rejected(Action action)
            {
                try { action(); return false; }
                catch (InvalidDataException error) { return error.Message.Contains(characterId.ToString(), StringComparison.Ordinal); }
            }
            Check(Rejected(() => store.LoadCharacter(accountId, characterId, template, archive))
                && Rejected(() => store.SetTutorialFlag(accountId, characterId, 38)),
                "invalid persisted state is identified at both the read and direct mutation entry points");
            cmd.CommandText = "SELECT document FROM character_world_state WHERE character_id=$id";
            Check(Equals(cmd.ExecuteScalar(), corrupt), "a rejected mutation preserves the malformed record for diagnosis");
        }
        Replace(valid);

        void VerifyBinaryField(string field, string text)
        {
            byte[] originalBytes = System.Text.Encoding.UTF8.GetBytes(text);
            cmd.CommandText = $"UPDATE character_world_state SET {field}=$document WHERE character_id=$id";
            document.SqliteType = SqliteType.Blob;
            document.Value = originalBytes;
            Check(cmd.ExecuteNonQuery() == 1, "install isolated BLOB world-state fixture");

            bool Rejected(Action action)
            {
                try { action(); return false; }
                catch (InvalidDataException error) { return error.Message.Contains($"角色 {characterId}", StringComparison.Ordinal); }
            }
            Check(Rejected(() => store.LoadCharacter(accountId, characterId, template, archive))
                && Rejected(() => store.SetTutorialFlag(accountId, characterId, 38)),
                $"both world-state entry points reject {field} stored as BLOB");
            cmd.CommandText = $"SELECT {field} FROM character_world_state WHERE character_id=$id";
            Check(cmd.ExecuteScalar() is byte[] saved && saved.SequenceEqual(originalBytes),
                $"rejected operations preserve the SQLite type and bytes of {field}");

            cmd.CommandText = $"UPDATE character_world_state SET {field}=$document WHERE character_id=$id";
            document.SqliteType = SqliteType.Text;
            document.Value = text;
            Check(cmd.ExecuteNonQuery() == 1
                && JsonSerializer.Serialize(store.LoadCharacter(accountId, characterId, template, archive).State) == valid,
                $"restoring {field} as SQLite text makes the same role usable again");
        }
        VerifyBinaryField("document", valid);
        VerifyBinaryField("format", "native85-world-v1");

        cmd.Parameters.Remove(document);
        const string readInitialSql = "SELECT initial_stats FROM characters WHERE id=$id";
        cmd.CommandText = readInitialSql;
        string originalInitial = (string)cmd.ExecuteScalar()!;
        var initial = cmd.Parameters.AddWithValue("$initial", originalInitial);
        void ReplaceInitial(object value)
        {
            cmd.CommandText = "UPDATE characters SET initial_stats=$initial WHERE id=$id";
            initial.SqliteType = value is byte[] ? SqliteType.Blob : SqliteType.Text;
            initial.Value = value;
            Check(cmd.ExecuteNonQuery() == 1, "install isolated initial-stat fixture");
        }
        foreach (object corrupt in new object[] { "{", "[]", "null", "{}"u8.ToArray() })
        {
            ReplaceInitial(corrupt);
            bool rejected = false;
            try { _ = store.LoadCharacter(accountId, characterId, template, archive); }
            catch (InvalidDataException error) when (error.Message.Contains($"角色 {characterId}", StringComparison.Ordinal)
                && error.Message.Contains("初始属性", StringComparison.Ordinal)) { rejected = true; }
            cmd.CommandText = readInitialSql;
            object? saved = cmd.ExecuteScalar();
            bool preserved = corrupt is byte[] blob ? saved is byte[] stored && stored.SequenceEqual(blob) : Equals(saved, corrupt);
            Check(rejected && preserved, "initial stats with invalid JSON or SQLite type are rejected and preserved exactly");
        }
        ReplaceInitial(originalInitial);
        Check(JsonSerializer.Serialize(store.LoadCharacter(accountId, characterId, template, archive).State) == valid,
            "restoring the initial stats allows the same role to load with its existing world state");
    }
    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native inventory selftest failed: " + operation);
    }
}
