using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeEquipmentUpgradeSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory,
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
        NativePvfFixture.Write(archive, changedPath, new Dictionary<string, byte[]>
        {
            ["etc/upgrade.etc"] = changedUpgrade,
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
        var store = new LocalStore(path);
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
