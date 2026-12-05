using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeEquipmentUpgradeSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        Directory.CreateDirectory(directory);
        var catalog = NativeItemCatalog.For(archive);
        var rules = NativeEquipmentUpgradeRules.For(archive);
        var equipment = NativeCharacterInitialData.Index(archive, "equipment/equipment.lst").Keys
            .OrderBy(id => id).Select(id => TryGet(catalog, id))
            .FirstOrDefault(item => item is { EquipmentSlot: 11, Rarity: 0, Durability: > 0, CanNormalUpgrade: true });
        Check(equipment != null, "native PVF contains a common upgradeable sword");
        var materialDefinition = catalog.Get(3037);
        Check(materialDefinition.Stackable && materialDefinition.StackLimit >= 1000,
            "Etc/Upgrade.etc material exists in the native stackable catalog");
        var upgradeTokens = archive.Tokens("etc/upgrade.etc");
        int costAt = Enumerable.Range(0, upgradeTokens.Count - 1)
            .Single(index => upgradeTokens[index] is { Type: 5, Text: "[cost]" }) + 1;
        int equipmentGrade = equipment!.UpgradeGradeAt(1);
        string changedPath = Path.Combine(directory, "upgrade-price.pvf");
        byte[] changedUpgrade = NativePvfFixture.ChangeToken(archive, "etc/upgrade.etc",
            upgradeTokens[costAt + equipmentGrade], checked((uint)(upgradeTokens[costAt + equipmentGrade].Integer + 12_345)));
        var ampTicket = catalog.Get(8233);
        string alchemist = "character/"+NativeCharacterInitialData.Index(archive,"character/expertjob.lst")[2];
        var potionTokens=archive.Tokens(alchemist);
        int firstPotion=NativePvfSections.FindUnique(potionTokens,alchemist,"[potion info]")+1;
        int rateAt=Enumerable.Range(firstPotion,potionTokens.Count-firstPotion).TakeWhile(i=>potionTokens[i].Type!=5)
            .Single(i=>(i-firstPotion)%2==0 && potionTokens[i].Integer==2600025)+1;
        int baseFailure=rules.Steps[7].FailureProbability, originalReduction=potionTokens[rateAt].Integer*10;
        Check(baseFailure%10==0 && baseFailure>originalReduction && originalReduction>0,"PVF potion and +7 failure scales");
        NativePvfFixture.Write(archive, changedPath, new Dictionary<string, byte[]>
        {
            ["etc/upgrade.etc"] = changedUpgrade,
            [alchemist] = NativePvfFixture.ChangeToken(archive,alchemist,potionTokens[rateAt],checked((uint)(baseFailure/10))),
            [ampTicket.Resource] = NativePvfFixture.ChangeAfter(archive, ampTicket.Resource,
                "[equipment amplify reinforcement ticket]", 2, 60),
            [equipment.Resource] = NativePvfFixture.AppendCopiedSection(archive, equipment.Resource,
                "[possible kiri protect]", [], archive.Read(equipment.Resource))
        });
        using var changedArchive = new NativePvfArchive(changedPath);
        int oldPrice = rules.Cost(equipment, 1, 0);
        int changedPrice = NativeEquipmentUpgradeRules.For(changedArchive).Cost(equipment, 1, 0);
        Check(changedPrice > oldPrice && NativeItemCatalog.For(changedArchive).Get(equipment.Id).AllowsKiriProtection,
            "the changed PVF publishes the new price and Kiri ticket eligibility");

        string path = Path.Combine(directory, "native85.db");
        var clock = new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var store = new LocalStore(path,clock);
        var account = store.Login("upgrade-owner", 20, 1);
        Check(store.Create(account, "UpgradeOwner"u8.ToArray(), templates[0]) == 0, "create isolated upgrade owner");
        var role = store.Characters(account.Id).Single();
        var initial = store.LoadCharacter(account.Id, role.Id, templates[0], archive);
        int FreeSlot(NativeItemDefinition item) => item.StorageSlots(initial.State.InventoryCapacity)
            .First(slot => !initial.State.Items.Any(i => i.Location == "main" && i.Slot == slot));
        int targetSlot = FreeSlot(equipment), materialSlot = FreeSlot(materialDefinition);
        var target = NativeItemFactory.Standalone.CreateDefault(equipment, 1, targetSlot);
        var material = NativeItemFactory.Standalone.CreateDefault(materialDefinition, 1000, materialSlot);
        var state = initial.State with { Money = 2_000_000, Items = [..initial.State.Items, target, material] };
        SetState(path, role.Id, state);
        var request = new NativeUpgradeRequest(0, checked((short)targetSlot), (uint)target.ItemId,
            checked((short)materialSlot), ushort.MaxValue, []);

        var stale = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive,
            request with { TargetItemId = (uint)(target.ItemId + 1) }, _ => 0);
        Check(stale.Error == 4 && Same(stale.Loaded.State, state),
            "stale target identity rejects before any currency or material mutation");

        var costs = NativeEquipmentUpgradeRules.For(archive);
        int firstCost = costs.Cost(equipment!, role.Level, 0);
        var success = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive, request, _ => 0);
        var firstSaved = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        Check(success.Error == 0 && success.OldUpgrade == 0 && success.NewUpgrade == 1
            && success.Cost == firstCost && firstSaved.Money == state.Money - firstCost
            && firstSaved.Items.Single(item => item.Location == "main" && item.Slot == targetSlot).Attributes == 1
            && firstSaved.Items.Single(item => item.Location == "main" && item.Slot == materialSlot).Count == 990,
            "native level-zero PVF rule commits success, exact gold cost, attributes, and ten cubes atomically");

        SetTarget(path, role.Id, firstSaved, targetSlot, materialSlot, level: 7, materialCount: 1000);
        var beforeDowngrade = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        var downgrade = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive, request, _ => 0);
        var afterDowngrade = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        var expectedCost = costs.Cost(equipment!, role.Level, 7);
        Check(downgrade.Error == 0 && downgrade.Penalty == 2 && downgrade.NewUpgrade == 4
            && downgrade.Cost == expectedCost && afterDowngrade.Money == beforeDowngrade.Money - expectedCost
            && afterDowngrade.Items.Single(item => item.Location == "main" && item.Slot == targetSlot).Attributes == 4
            && afterDowngrade.Items.Single(item => item.Location == "main" && item.Slot == materialSlot).Count == 920,
            "native failed reinforcement applies the PVF decrease, charges gold, and consumes the configured material");

        SetTarget(path, role.Id, afterDowngrade, targetSlot, materialSlot, level: 10, materialCount: 1000);
        var beforeBreak = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        var broken = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive, request, _ => 0);
        var afterBreak = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        Check(broken.Error == 0 && broken.Penalty == 3 && broken.Destroyed && !afterBreak.Items.Any(item => item.Location == "main" && item.Slot == targetSlot)
            && afterBreak.Items.Any(item => item.ItemId == costs.MainCubeByElement[4] && item.Location == "main")
            && afterBreak.Money == beforeBreak.Money - costs.Cost(equipment!, role.Level, 10)
            && broken.RemainingMaterial == 880
            && afterBreak.Items.Single(item => item.Location == "main" && item.Slot == materialSlot).Count == 881,
            "native common-rarity destroy threshold removes the target, pays the current PVF gold and inserts the real disjoint cube while preserving merged material");

        var ticketDefinition = catalog.Get(8239);
        Check(rules.ProtectionTickets.TryGetValue(ticketDefinition.Id, out var ticketRule)
            && ticketRule is { MinimumLevel: 4, MaximumLevel: 11, PenaltyProtection: 0 },
            "native serverparameter supplies the currently active reinforcement protection ticket range");
        var current = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        var ticketSeed = LocalStore.InsertNativeItems(current,
            [(equipment!.Id, 1), (3037, 120), (ticketDefinition.Id, 1)], catalog);
        int protectedTargetSlot = ticketSeed.Changed.Single(item => item.ItemId == equipment.Id).Slot;
        int protectedMaterialSlot = ticketSeed.Changed.Single(item => item.ItemId == 3037).Slot;
        int ticketSlot = ticketSeed.Changed.Single(item => item.ItemId == ticketDefinition.Id).Slot;
        int expectedMaterialLeft = ticketSeed.State.Items.Single(item => item.Location == "main" && item.Slot == protectedMaterialSlot).Count
            - 120;
        var ticketState = ticketSeed.State with
        {
            Money = 2_000_000,
            Items = ticketSeed.State.Items.Select(item => item.Location == "main" && item.Slot == protectedTargetSlot
                ? item with { Attributes = 10 } : item.Location == "main" && item.Slot == ticketSlot
                    ? item with { Count = 2 } : item).ToArray()
        };
        SetState(path, role.Id, ticketState);
        var protectedRequest = new NativeUpgradeRequest(0, checked((short)protectedTargetSlot), (uint)equipment.Id,
            checked((short)protectedMaterialSlot), checked((ushort)ticketSlot), []);
        if (!equipment.AllowsKiriProtection)
        {
            var denied = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive, protectedRequest, _ => 0);
            Check(denied.Error == 234 && Same(denied.Loaded.State, ticketState),
                "an ineligible target rejects an explicit protection ticket without spending");
        }
        var automatic = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive,
            protectedRequest with { TicketSlot = ushort.MaxValue }, _ => 0);
        var afterAuto = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        Check(automatic.Error == 216 && automatic.AutomaticTicketSlot == ticketSlot && !automatic.Destroyed
            && afterAuto.Items.Single(i => i.Location == "main" && i.Slot == ticketSlot).Count == 1
            && afterAuto.Items.Single(i => i.Location == "main" && i.Slot == protectedTargetSlot).Attributes == 0
            && afterAuto.Items.Single(i => i.Location == "main" && i.Slot == protectedMaterialSlot).Count == expectedMaterialLeft
            && afterAuto.Money == ticketState.Money - automatic.Cost,
            "automatic protection spends once, saves the equipment at +0 and reports 216");
        SetState(path, role.Id, ticketState);
        var guarded = store.UpgradeEquipment(account.Id, role.Id, templates[0], changedArchive, protectedRequest, _ => 0);
        var afterGuard = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        Check(guarded.Error == 0 && guarded.Penalty == 1 && guarded.NewUpgrade == 10
            && guarded.TicketSlot == ticketSlot
            && afterGuard.Items.Single(item => item.Location == "main" && item.Slot == ticketSlot).Count == 1
            && afterGuard.Items.Single(item => item.Location == "main" && item.Slot == protectedTargetSlot).Attributes == 10
            && afterGuard.Items.Single(item => item.Location == "main" && item.Slot == protectedMaterialSlot).Count == expectedMaterialLeft,
            "a native 0828 PVF-range protection ticket is consumed only after a failed eligible reinforcement");

        var beforeSuccessWithTicket = afterGuard;
        SetState(path, role.Id, beforeSuccessWithTicket);
        var ticketSuccess = store.UpgradeEquipment(account.Id, role.Id, templates[0], changedArchive,
            protectedRequest, _ => 100_000);
        var afterTicketSuccess = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        Check(ticketSuccess.Error == 0 && ticketSuccess.OldUpgrade == 10 && ticketSuccess.NewUpgrade == 11
            && ticketSuccess.TicketSlot == -1
            && afterTicketSuccess.Items.Single(item => item.Location == "main" && item.Slot == ticketSlot).Count == 1
            && afterTicketSuccess.Items.Single(item => item.Location == "main" && item.Slot == protectedMaterialSlot).Count
                == expectedMaterialLeft - 120,
            "an explicitly selected native protection ticket remains unused when reinforcement succeeds");

        var portableDefinition = catalog.Get(10000321);
        Check(portableDefinition.PortableUpgradeMinimum == 0 && portableDefinition.PortableUpgradeMaximum == 9,
            "portable upgrade limit comes from the current stackable PVF action");
        var portableSeed = LocalStore.InsertNativeItems(afterGuard, [(portableDefinition.Id, 1)], catalog);
        int portableSlot = portableSeed.Changed.Single(change => change.ItemId == portableDefinition.Id).Slot;
        int portableTargetSlot = equipment.StorageSlots(afterGuard.InventoryCapacity)
            .First(slot => !portableSeed.State.Items.Any(item => item.Location == "main" && item.Slot == slot));
        var portableTarget = NativeItemFactory.Standalone.CreateDefault(equipment, 1, portableTargetSlot);
        var portableBefore = portableSeed.State with { Items = portableSeed.State.Items.Append(portableTarget).ToArray() };
        SetState(path, role.Id, portableBefore);
        var outOfRange = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive,
            new(0, checked((short)protectedTargetSlot), (uint)equipment.Id, checked((short)portableSlot), ushort.MaxValue, []),
            _ => 100_000);
        Check(outOfRange.Error == 19 && Same(outOfRange.Loaded.State, portableBefore),
            "a +10 target rejects the portable 0..9 ticket without consuming it");
        var portableRequest = new NativeUpgradeRequest(0, checked((short)portableTargetSlot), (uint)equipment.Id,
            checked((short)portableSlot), ushort.MaxValue, []);
        var portable = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive, portableRequest, _ => 0);
        var afterPortable = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        Check(portable.Error == 0 && portable.Cost == 0 && portable.OldUpgrade == 0 && portable.NewUpgrade == 1
            && portable.RemainingMaterial == 0
            && afterPortable.Money == portableBefore.Money
            && !afterPortable.Items.Any(item => item.Location == "main" && item.Slot == portableSlot)
            && afterPortable.Items.Single(item => item.Location == "main" && item.Slot == portableTargetSlot).Attributes == 1,
            "native portable-upgrade ticket uses the PVF 0..9 target range, costs no gold and consumes one ticket");

        var failMaterialDefinition = catalog.Get(3037);
        int failTargetSlot = protectedTargetSlot;
        int failMaterialSlot = failMaterialDefinition.StorageSlots(afterPortable.InventoryCapacity)
            .First(slot => !afterPortable.Items.Any(item => item.Location == "main" && item.Slot == slot));
        var failMaterial = NativeItemFactory.Standalone.CreateDefault(failMaterialDefinition, 1000, failMaterialSlot);
        var failBefore = afterPortable with
        {
            Items = afterPortable.Items.Select(item =>
                item.Location == "main" && item.Slot == failTargetSlot ? item with { Attributes = 4 } : item)
                .Append(failMaterial).ToArray()
        };
        SetState(path, role.Id, failBefore);
        var failRequest = new NativeUpgradeRequest(0, checked((short)failTargetSlot), (uint)equipment.Id,
            checked((short)failMaterialSlot), ushort.MaxValue, []);
        var ordinaryFailure = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive, failRequest, _ => 0);
        var afterOrdinaryFailure = store.LoadCharacter(account.Id, role.Id, templates[0], archive).State;
        Check(ordinaryFailure.Error == 0 && ordinaryFailure.Penalty == 2 && ordinaryFailure.NewUpgrade == 3
            && afterOrdinaryFailure.Items.Single(item => item.Location == "main" && item.Slot == failTargetSlot).Attributes == 3
            && afterOrdinaryFailure.Money == failBefore.Money - rules.Cost(equipment!, role.Level, 4)
            && afterOrdinaryFailure.Items.Single(item => item.Location == "main" && item.Slot == failMaterialSlot).Count
                == failBefore.Items.Single(item => item.Location == "main" && item.Slot == failMaterialSlot).Count - 50,
            "ordinary reinforcement failure uses the PVF downgrade amount and consumes only its table material count");
        Console.WriteLine("PASS ordinary reinforcement PVF rule load, exact price, success, downgrade, destruction, material debit and rollback");

        var rare = catalog.Get(104000023);
        var ampGem = catalog.Get(3242);
        var ampTarget = NativeItemFactory.Standalone.CreateDefault(rare, 1, targetSlot) with
            { Attributes = 12, AmplifyType = 2, AmplifyValue = 5 };
        var gem = NativeItemFactory.Standalone.CreateDefault(ampGem, 30, materialSlot);
        var ampState = initial.State with { Money = 2000000, Items = [.. initial.State.Items, ampTarget, gem] };
        var ampRequest = request with { Mode = 1, TargetItemId = (uint)rare.Id };
        SetState(path, role.Id, ampState);
        var loss = store.UpgradeEquipment(account.Id, role.Id, templates[0], archive, ampRequest, _ => 0);
        Check(loss.Destroyed && loss.Cost == NativeEquipmentUpgradeRules.For(archive, true).Cost(rare, role.Level, 12) &&
            loss.RemainingMaterial == 17 && loss.Loaded.State.Items.All(i => i.Identity != ampTarget.Identity) &&
            loss.Rewards is { } rewards && rewards.Any(g => g.ItemId == 3243 && g.Count == 4)
                && rewards.Any(g => g.ItemId == 3244 && g.Count == 4),
            "failure at +12 consumes the amplification material and pays both native disjoint bonuses once");
        var fixedState = LocalStore.InsertNativeItems(ampState, [(8233, 2)], catalog);
        SetState(path, role.Id, fixedState.State);
        var bookRequest = ampRequest with { MaterialSlot = checked((short)fixedState.Changed.Single().Slot) };
        var failedBook = store.UpgradeEquipment(account.Id, role.Id, templates[0], changedArchive, bookRequest,
            limit => limit == 99 ? 60u : throw new InvalidDataException("fixed ticket used the ordinary probability scale"));
        Check(failedBook is { Error: 0, FixedLevelTicket: true, Cost: 0, NewUpgrade: 12, Penalty: 1, RemainingMaterial: 1 }
            && failedBook.Loaded.State.Money == ampState.Money, "fixed ticket misses at the exact PVF threshold without a destruction penalty");
        var passedBook = store.UpgradeEquipment(account.Id, role.Id, templates[0], changedArchive, bookRequest, _ => 59);
        Check(passedBook is { Error: 0, FixedLevelTicket: true, NewUpgrade: 3, Penalty: 0, RemainingMaterial: 0 } &&
            passedBook.Loaded.State.Items.Single(i => i.Identity == ampTarget.Identity).AmplifyValue == 5,
            "successful fixed ticket sets its absolute level and retains the intrinsic attribute");

        SetTarget(path,role.Id,state,targetSlot,materialSlot,7,1000);
        var stock=store.PickupMonsterStackable(account.Id,role.Id,templates[0],archive,
            NativeItemFactory.Standalone.CreateDefault(catalog.Get(2600025),1,0));
        Check(stock.Error==0,"grant reinforcement potion");
        string livePath=Path.Combine(directory,"town.pvf");
        File.Copy(archive.Path,livePath);
        using var startup=new NativePvfArchive(livePath);
        using var log=new StringWriter();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host=new ServerHost(startup,directory,log,clock);
        startup.Dispose();
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        await using(var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await client.Login(account.Login);await client.Select();
            using var use=new PacketWriter();
            use.U16(checked((ushort)stock.DestinationSlot));use.Byte(0);use.I32(1);use.I32(2600025);use.I32(0);
            await client.Send(44,use.ToArray());
            var reply=(await client.ReadUntil(1,44)).Body;
            Check(reply[0]==1,$"town reinforcement potion CMD44: {Convert.ToHexString(reply)}");
        }
        await using var reconnect=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await reconnect.Login(account.Login);await reconnect.Select();
        int duration=NativeStackableUseCatalog.For(archive).Get(2600025).EffectDurationMilliseconds!.Value/1000;
        var notice=new PacketReader(reconnect.Seen.Single(p=>p.Class==0 && p.Id==174).Body);
        var active=store.LoadCharacter(account.Id,role.Id,templates[0],archive).State;
        Check(notice.Byte()==1 && notice.I32()==2600025 && notice.I32()==duration && active.Items.All(i=>i.ItemId!=2600025),
            "consumed potion retains its PVF duration across selection");
        uint boundary=(uint)(baseFailure-originalReduction);
        var miss=store.UpgradeEquipment(account.Id,role.Id,templates[0],archive,request,_=>boundary-1);
        Check(miss.Error==0 && miss.NewUpgrade==4,"original potion misses below adjusted threshold");
        SetState(path,role.Id,active);
        var hit=store.UpgradeEquipment(account.Id,role.Id,templates[0],archive,request,_=>boundary);
        Check(hit.Error==0 && hit.NewUpgrade==8,"original potion succeeds at adjusted threshold");
        SetState(path,role.Id,active);
        var certain=store.UpgradeEquipment(account.Id,role.Id,templates[0],changedArchive,request,
            _=>throw new InvalidDataException("zero failure threshold consumed a random draw"));
        Check(certain is {Error:0,NewUpgrade:8},"revised potion eliminates +7 failure");
        SetState(path,role.Id,active);
        string next=Path.Combine(directory,"next.pvf");
        File.Copy(changedPath,next);File.Move(next,livePath,true);
        using var upgrade=new PacketWriter();
        upgrade.Byte(0);upgrade.U16((ushort)targetSlot);upgrade.U32((uint)target.ItemId);
        upgrade.U16((ushort)materialSlot);upgrade.U16(ushort.MaxValue);upgrade.U32(0);
        await reconnect.Send(80,upgrade.ToArray());
        var result=new PacketReader((await reconnect.ReadUntil(1,80)).Body);
        var saved=store.LoadCharacter(account.Id,role.Id,templates[0],changedArchive).State;
        int cubes=saved.Items.Single(i=>i.Location=="main" && i.Slot==materialSlot).Count;
        Check(result.Byte()==1 && result.Byte()==0 && result.U16()==materialSlot && result.I32()==cubes
            && result.U16()==ushort.MaxValue && result.Byte()==0 && result.Byte()==7 && result.Byte()==0
            && result.Byte()==8 && result.U16()==targetSlot && saved.Items.Single(i=>i.Location=="main" && i.Slot==targetSlot).Attributes==8
            && saved.Money==active.Money-NativeEquipmentUpgradeRules.For(changedArchive).Cost(equipment,role.Level,7)
            && cubes==1000-rules.Steps[7].MaterialCount,
            "CMD80 after PVF publication commits +8, gold and cubes");
        await reconnect.DisposeAsync();
        SetState(path,role.Id,fixedState.State with {EffectItems=active.EffectItems});
        var fixedMiss=store.UpgradeEquipment(account.Id,role.Id,templates[0],changedArchive,bookRequest,
            limit=>limit==99 ? 60u : throw new InvalidDataException("potion changed fixed ticket random scale"));
        Check(fixedMiss is {Error:0,FixedLevelTicket:true,NewUpgrade:12,Penalty:1},"potion preserves fixed ticket miss");
        SetState(path,role.Id,ampState with {EffectItems=active.EffectItems});
        uint ampBoundary=checked((uint)(NativeEquipmentUpgradeRules.For(archive,true).Steps[12].FailureProbability-originalReduction));
        var ampHit=store.UpgradeEquipment(account.Id,role.Id,templates[0],archive,ampRequest,_=>ampBoundary);
        Check(ampHit is {Error:0,NewUpgrade:13,Destroyed:false},"normal amplification uses the potion");
        SetState(path,role.Id,active);
        clock.Advance(duration*1000L);
        var expired=store.UpgradeEquipment(account.Id,role.Id,templates[0],changedArchive,request,_=>boundary);
        Check(expired is {Error:0,NewUpgrade:4},"at expiry the original draw fails again");
        await using var afterExpiry=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await afterExpiry.Login(account.Login);await afterExpiry.Select();
        Check(afterExpiry.Seen.Single(p=>p.Class==0 && p.Id==174).Body[0]==0 &&
            store.LoadCharacter(account.Id,role.Id,templates[0],changedArchive).State.EffectItems.Length==0,
            "expired reinforcement effect removed on selection");
        Console.WriteLine($"PASS reinforcement potion: {duration}s, +7 failure threshold {baseFailure}->{boundary}->0, CMD80 hot reload, amplification, fixed ticket and expiry; PVF {changedArchive.ContentHash}");

        static NativeItemDefinition? TryGet(NativeItemCatalog catalog, int id)
        {
            try { return catalog.Get(id); }
            catch (InvalidDataException) { return null; }
        }
        static bool Same(WorldState left, WorldState right) => JsonSerializer.Serialize(left) == JsonSerializer.Serialize(right);
        static void SetState(string database, int character, WorldState value)
        {
            using var connection = new SqliteConnection($"Data Source={database}");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character";
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(value));
            command.Parameters.AddWithValue("$character", character);
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("upgrade test state write failed");
        }
        static void SetTarget(string database, int character, WorldState current, int targetSlot, int materialSlot,
            int level, int materialCount)
        {
            var items = current.Items.Select(item => item.Location == "main" && item.Slot == targetSlot
                ? item with { Attributes = (byte)((item.Attributes & 0xe0) | level) }
                : item.Location == "main" && item.Slot == materialSlot ? item with { Count = materialCount } : item).ToArray();
            SetState(database, character, current with { Items = items });
        }
        static void Check(bool value, string operation)
        {
            if (!value) throw new InvalidDataException("Native equipment upgrade selftest failed: " + operation);
        }
    }
}
