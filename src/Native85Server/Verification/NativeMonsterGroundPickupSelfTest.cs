using System.Buffers.Binary;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeMonsterGroundPickupSelfTest
{
    internal static void SealedDrop(NativePvfArchive source,string directory)
    {
        const string path="etc/itemdropinfo_monseter.etc";
        var tokens=source.Tokens(path);
        int threshold=NativePvfSections.FindUnique(tokens,path,"[basis of rarity dicision]")+1;
        int probability=NativePvfSections.FindUnique(tokens,path,"[drop prob]")+1;
        var raw=source.Read(path);
        for(int i=0;i<6;i++) NativePvfFixture.ChangeToken(source,path,tokens[threshold+6+i],i<2 ? 0u : 1000000u,raw);
        NativePvfFixture.ChangeToken(source,path,tokens[probability+4],10000,raw);
        string pvf=Path.Combine(directory,"sealed-drop.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> { [path]=raw });
        using var resources=new NativePvfResources(pvf,1);
        var archive=resources.Archive;
        var catalog=NativeItemCatalog.For(archive);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("sealed-drop",20,1);
        var template=resources.Templates[11];
        Check(store.Create(account,"SealDrop"u8.ToArray(),template)==0,"create character");
        var role=store.Characters(account.Id).Single();
        var scene=NativeTutorial.Load(archive,11,resources.Maps) with {BasisLevel=15};
        var monster=scene.Monsters[61022].First(m=>m.Team==100) with {Kind=0,RandomDropCount=1};
        for(uint seed=1;seed<=100;seed++)
        {
            var points=new NativeLootLuck([(15,20000),(15,90000)]);
            var result=NativeTutorialMonsterDropGenerator.CreateForTest(archive,seed).Generate(scene,61022,monster,0,15,
                characterLuckPoint:90000,partyLuck:points.Points,lootLuck:points);
            var item=result.FirstOrDefault(i=>!i.Stackable && catalog.Get(i.ItemId).RandomOption);
            if(item==null) continue;
            var selected=catalog.Get(item.ItemId);
            Check(item.RandomOptions==null && item.Identity!=null && item.HasGroundEquipmentLayout(selected),"unopened drop");
            var registry=new NativeGroundItemRegistry(1500);
            var drop=registry.Register(item,(ushort)monster.Id,true);
            Check(MonsterDropPackets.EquipmentRow(drop,selected).Length==29,"compact drop");
            var picked=store.PickupMonsterEquipment(account.Id,role.Id,template,archive,drop.Item);
            Check(picked.Error==0 && registry.RemoveAfterCommit(drop.UniqueId,drop),"pickup");
            var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State.Items.Single(i=>i.Identity==item.Identity);
            Check(saved.RandomOptions==null && saved.SealState==item.SealState && saved.AdditionalInfo==item.AdditionalInfo,"item persisted");
            int deduction=resources.Luck.RareDeduction(15,Math.Abs(selected.Grade-15));
            Check(points.Points[0]==20000 && points.Points[1]==90000-unchecked(90000*deduction)/10000,"highest luck member");
            Console.WriteLine($"PASS monster magic-sealed drop: item {item.ItemId}, PVF-selected unopened equipment, ground UID and inventory instance preserved, party luck {points.Points[1]}");
            return;
        }
        throw new InvalidDataException("configured normal monster did not produce a magic-sealed drop");
    }

    internal static void Run(NativePvfArchive archive, string directory)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("monster-ground-pickup", 20, 1);
        var template = CharacterTemplates.Load(archive)[11];
        if (store.Create(account, "GroundPickup"u8.ToArray(), template) != 0)
            throw new InvalidDataException("Could not create isolated ground-pickup character.");
        var character = store.Characters(account.Id).Single();
        var loaded = store.LoadCharacter(account.Id, character.Id, template, archive);
        var scene = NativeTutorial.Load(archive, 11, NativeMapCatalog.For(archive));
        var monster = scene.Monsters[61022].First(value => value.Team == 100);
        WorldItem FindDrop(Func<WorldItem, bool> predicate, string owner)
        {
            for (uint seed = 1; seed <= 4096; seed++)
            {
                IReadOnlyList<WorldItem> generated;
                try
                {
                    generated = NativeTutorialMonsterDropGenerator.CreateForTest(archive, seed)
                        .Generate(scene, 61022, monster, suppressRandomDrop: 0,
                            characterLevel: loaded.Character.Level, characterMoney: loaded.State.Money,
                            characterLuckPoint: loaded.State.LuckPoint);
                }
                catch (NotSupportedException)
                {
                    continue;
                }
                var result = generated.FirstOrDefault(predicate);
                if (result != null) return result;
            }
            throw new InvalidDataException($"The verified tutorial generator did not yield {owner} in 4096 independent native seeds.");
        }
        var generatedStackable = FindDrop(item => item.ItemId != 0 && item.Stackable, "a stackable item");
        var generatedGold = FindDrop(item => item.ItemId == 0, "gold currency");

        var registry = new NativeGroundItemRegistry(0);
        var drops = registry.Prepare([generatedStackable, generatedGold], checked((ushort)monster.Id), amplifierResolved: true);
        byte[] die = MonsterDropPackets.TutorialDieMonster(0x4567, 0, drops, NativeItemCatalog.For(archive));
        Check(die[2] == drops.Length && drops.Any(drop => drop.Item.ItemId == generatedStackable.ItemId)
            && drops.Any(drop => drop.Item.ItemId == 0),
            "CMD39 NOTI38 serializes the actual prepared weighted PVF drop rows");
        Check(registry.CommitPrepared(drops), "room map atomically commits prepared map-local drop UIDs");
        var room = new TutorialRoom(scene.StartX, scene.StartY, 61022, 1234, 0,
            new Dictionary<ushort, TutorialMonster>());
        Check(room.GroundItems.CommitPrepared(drops), "revisited tutorial room retains the committed map item registry");
        byte[] revisitPacket = WorldPackets.TutorialMap(scene, room);
        Check(revisitPacket[17] == 2
            && BinaryPrimitives.ReadUInt16LittleEndian(revisitPacket.AsSpan(19)) == drops[0].UniqueId
            && BinaryPrimitives.ReadInt32LittleEndian(revisitPacket.AsSpan(21)) == drops[0].Item.ItemId
            && BinaryPrimitives.ReadInt32LittleEndian(revisitPacket.AsSpan(25)) == drops[0].Item.WireAddInfo
            && revisitPacket[50] == 0 && revisitPacket[51] == 0 && revisitPacket[52] == byte.MaxValue,
            "native NOTI29 re-entry packet publishes retained map items with PutItem field order before hell/ridable/seat tail");
        byte[] firstMapItem = revisitPacket.AsSpan(18, 16).ToArray();
        Check(firstMapItem[0] == 0
            && BinaryPrimitives.ReadUInt16LittleEndian(firstMapItem.AsSpan(1)) == drops[0].UniqueId
            && BinaryPrimitives.ReadInt32LittleEndian(firstMapItem.AsSpan(3)) == drops[0].Item.ItemId
            && BinaryPrimitives.ReadInt32LittleEndian(firstMapItem.AsSpan(7)) == drops[0].Item.WireAddInfo
            && BinaryPrimitives.ReadUInt16LittleEndian(firstMapItem.AsSpan(11)) == drops[0].Item.Durability
            && firstMapItem[13] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(firstMapItem.AsSpan(14)) == 0,
            "NOTI29 START_MAP re-entry rows match client sub_58A7C0 item reader and native MapInfo::items_ PutItem");
        var target = drops.Single(drop => drop.Item.ItemId == generatedStackable.ItemId);
        Check(registry.TryGet(target.UniqueId, out var registered) && ReferenceEquals(registered, target),
            "CMD43 resolves the server-owned ground item from the current room UID registry");

        var picked = store.PickupMonsterStackable(account.Id, character.Id, template, archive, target.Item);
        Check(picked.Error == 0 && picked.DestinationSlot >= 0,
            "CMD43 inserts the selected ground stackable into the actual inventory transaction");
        Check(registry.RemoveAfterCommit(target.UniqueId, target)
            && !registry.TryGet(target.UniqueId, out _),
            "the map UID is consumed only after the durable inventory commit");
        Check(room.GroundItems.RemoveAfterCommit(target.UniqueId, target)
            && WorldPackets.TutorialMap(scene, room)[17] == 1,
            "re-entering the room after pickup republishes only the remaining ground item");
        byte[] get = MonsterItemPickupPackets.SuccessNotification(target, 0x1234,
            picked.DestinationSlot, picked.NotificationCategory);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(get) == target.UniqueId
            && BinaryPrimitives.ReadUInt16LittleEndian(get.AsSpan(2)) == 0x1234
            && BinaryPrimitives.ReadUInt16LittleEndian(get.AsSpan(14)) == picked.DestinationSlot,
            "NOTI39 acknowledges the committed pickup slot with the room UID and picking world UID");

        var gold = drops.Single(drop => drop.Item.ItemId == 0);
        var goldPickup = store.PickupMonsterGold(account.Id, character.Id, template, archive, gold.Item.Count);
        Check(goldPickup.Error == 0 && goldPickup.Gained <= gold.Item.Count
            && registry.RemoveAfterCommit(gold.UniqueId, gold)
            && !registry.TryGet(gold.UniqueId, out _),
            "key-zero gold commits through the PVF level limit before its room UID is consumed");
        byte[] goldGet = MonsterItemPickupPackets.GoldSuccessNotification(gold, 0x1234, goldPickup.Gained);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(goldGet) == gold.UniqueId
            && BinaryPrimitives.ReadInt32LittleEndian(goldGet.AsSpan(5)) == goldPickup.Gained,
            "NOTI39 currency receiver payload reports the durable gold amount");

        var reloaded = store.LoadCharacter(account.Id, character.Id, template, archive);
        Check(reloaded.State.Items.Any(item => item.ItemId == target.Item.ItemId
                && item.Count >= target.Item.Count && item.Slot == picked.DestinationSlot)
            && reloaded.State.Money == loaded.State.Money + goldPickup.Gained,
            "the end-to-end monster drop/pickup durably commits its stackable and key-zero currency item");

        var boots = NativeItemCatalog.For(archive).Get(100260012);
        var equipment = new NativeItemFactory(1, 5490).CreateMonsterEquipment(
            boots, rarity: 0, gradeAddInfo: 23207, upgrade: 0,
            damagedEquipmentRatio: NativeItemFarmingRules.For(archive).DamagedEquipmentRatio);
        var equipmentRegistry = new NativeGroundItemRegistry(600);
        var equipmentDrop = equipmentRegistry.Register(equipment, checked((ushort)monster.Id), amplifierResolved: true);
        var equipmentMapRoom = new TutorialRoom(scene.StartX, scene.StartY, 61022, 5678, 600,
            new Dictionary<ushort, TutorialMonster>());
        Check(equipmentMapRoom.GroundItems.CommitPrepared([equipmentDrop]),
            "equipment map UID is reserved in the room's native UID sequence");
        var upgradedPreview = new NativeItemFactory(2, 5491).CreateMonsterEquipment(
            boots, rarity: 0, gradeAddInfo: 23207, upgrade: 3,
            damagedEquipmentRatio: NativeItemFarmingRules.For(archive).DamagedEquipmentRatio);
        var previewDrop = new NativeGroundItemRegistry(601).Register(upgradedPreview,
            checked((ushort)monster.Id), amplifierResolved: true);
        var previewRoom = new TutorialRoom(scene.StartX, scene.StartY, 61022, 5679, 601,
            new Dictionary<ushort, TutorialMonster>());
        Check(previewRoom.GroundItems.CommitPrepared([previewDrop]),
            "equipment map-preview UID is reserved for the native PutItem row fixture");
        byte[] equipmentMapPacket = WorldPackets.TutorialMap(scene, equipmentMapRoom);
        var equipmentMapRow = equipmentMapPacket.AsSpan(18, 16);
        byte[] upgradedPreviewPacket = WorldPackets.TutorialMap(scene, previewRoom);
        var upgradedPreviewRow = upgradedPreviewPacket.AsSpan(18, 16);
        Check(equipmentMapPacket[17] == 1 && equipmentMapRow[13] == 0
            && BinaryPrimitives.ReadInt32LittleEndian(equipmentMapRow[7..]) == equipment.AdditionalInfo,
            "NOTI29 item rows use the native amplifier prefix instead of the equipment item's durability");
        Check(upgradedPreviewPacket[17] == 1 && upgradedPreviewRow[13] == 0
            && upgradedPreviewRow[13] != upgradedPreview.Attributes
            && BinaryPrimitives.ReadInt32LittleEndian(upgradedPreviewRow[7..]) == upgradedPreview.AdditionalInfo,
            "NOTI29 native PutItem does not serialize CMD39 item-attribute upgrade bits in its amplifier-type byte");
        var equipmentPickup = store.PickupMonsterEquipment(account.Id, character.Id, template, archive,
            equipmentDrop.Item);
        Check(equipmentPickup.Error == 0 && equipmentPickup.DestinationSlot >= 9
            && equipmentDrop.Item.Identity != null,
            "CMD43 inserts a type1 equipment drop with its native item identity into an ordinary equipment page");
        Check(equipmentPickup.Error == 0 && equipmentRegistry.RemoveAfterCommit(equipmentDrop.UniqueId, equipmentDrop)
            && !equipmentRegistry.TryGet(equipmentDrop.UniqueId, out _),
            "the equipment map UID is consumed only after its durable inventory transaction");
        byte[] equipmentGet = MonsterItemPickupPackets.SuccessNotification(equipmentDrop, 0x1234,
            equipmentPickup.DestinationSlot, 0);
        var persistedEquipment = new LocalStore(database).LoadCharacter(account.Id, character.Id, template, archive)
            .State.Items.Single(item => item.ItemId == boots.Id && item.Location == "main");
        Check(BinaryPrimitives.ReadUInt16LittleEndian(equipmentGet.AsSpan(14)) == equipmentPickup.DestinationSlot
            && persistedEquipment.Identity == equipment.Identity
            && persistedEquipment.AdditionalInfo == 23207 && persistedEquipment.Attributes == 0
            && persistedEquipment.Durability == equipment.Durability,
            "CMD43 equipment pickup preserves the GUID, PVF grade, upgrade attribute and damaged durability after SQLite reload");
        Console.WriteLine($"PASS tutorial CMD39/CMD43 stackable, currency and ordinary equipment pickup; stackable={target.Item.ItemId} equipment={boots.Id} gold={goldPickup.Gained}");
    }

    private static void Check(bool condition, string operation)
    {
        if (!condition) throw new InvalidDataException("Native monster-ground-pickup selftest failed: " + operation);
    }
}
