using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeNetworkEquipmentPickupSelfTest
{
    private sealed record DropRow(ushort Uid, int ItemId, int Grade, int Durability, byte Attributes);
    private sealed class CreationTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 11, 0, 0, 0, TimeSpan.Zero);
    }
    private static NativeItemFactory ItemFactory() => new(17, 1, new CreationTime());

    internal static async Task IndependentSealed(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        (int Monster,int Item)[] cases=[(50071,27111),(56116,34003),(56117,27564),(50066,20129)];
        const string path="etc/independent_drop.etc";
        var tokens=source.Tokens(path);
        var bytes=source.Read(path);
        foreach(var (mob,item) in cases)
        {
            int row=Enumerable.Range(0,tokens.Count-16).Single(i=>tokens[i].Type==2 && tokens[i].Integer==0 &&
                tokens[i+1].Type==2 && tokens[i+1].Integer==mob && tokens[i+2].Type==2 && tokens[i+2].Integer==item);
            NativePvfFixture.ChangeToken(source,path,tokens[row+3],1000001,bytes);
        }
        string pvf=Path.Combine(directory,"independent.pvf");
        var changes=new Dictionary<string,byte[]>{[path]=bytes};
        foreach(string file in new[]{"etc/worlddroppcroom.etc","etc/worlddroppcroom2.etc"})
        {
            var table=source.Tokens(file);
            int at=Enumerable.Range(0,table.Count-4).Single(i=>table[i].Integer==60 &&
                table[i+2].Integer is 7455 or 8461 && table[i+4].Integer==-1);
            changes[file]=NativePvfFixture.ChangeToken(source,file,table[at+3],100001);
        }
        NativePvfFixture.Write(source,pvf,changes);
        using var archive=new NativePvfArchive(pvf);
        var dungeon=NativeDungeonCatalog.For(archive).Get(10000);
        var maze=dungeon.Mazes.First(m=>m.QuestType==-1);
        var scene=NativeDungeonSceneLoader.Load(archive,0,dungeon,maze,maze.Starts[0],maze.Bosses[0]);
        int map=scene.StartMaps[0];
        var monsters=scene.Monsters.ToDictionary();
        var lowMonster=new TutorialMonster(1,3,0,100,0,0,1);
        var goldRange=NativeClearRewardRules.Load(archive).GoldRanges[lowMonster.Level];
        bool foundGold=false;
        for(uint seed=1;seed<=128 && !foundGold;seed++)
        {
            WorldItem[] Roll(int playerLevel)=>NativeTutorialMonsterDropGenerator.CreateForTest(archive,seed,ItemFactory())
                .Generate(scene,map,lowMonster,0,characterLevel:playerLevel).ToArray();
            var low=Roll(3);
            if(!low.Any(i=>i.ItemId==0)) continue;
            var high=Roll(85);
            Check(high.Select(i=>(i.ItemId,i.Count)).SequenceEqual(low.Select(i=>(i.ItemId,i.Count))) &&
                high.Where(i=>i.ItemId==0).All(i=>Math.Abs(i.Count-goldRange.Base)<=goldRange.Base*goldRange.Deviation/100),
                "same level 3 monster uses its own gold and item pool even for level 85");
            foundGold=true;
        }
        Check(foundGold,"level 3 monster generated gold in the seeded sample");
        monsters[map]=cases.Select((entry,i)=>new TutorialMonster(entry.Monster,60,0,100,i,0,0)).ToArray();
        scene=scene with {StartMaps=[map],Monsters=monsters};
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var template=CharacterTemplates.Load(archive)[0];
        var account=store.Login("assigned-weapons",20,1);
        store.GmSetEvent(22,true,0,0);
        store.GmSetEvent(48,true,0,0);
        Check(store.PcDropEvents(true)==(true,true) && store.PcDropEvents(false)==(false,false),"PC event eligibility");
        store.GmSetEvent(22,false,0,0);store.GmSetEvent(48,false,0,0);
        Check(store.PcDropEvents(true)==(false,false),"ended PC events");
        store.GmSetEvent(22,true,1,0);store.GmSetEvent(48,true,0,0);
        Check(store.PcDropEvents(false)==(true,false),"all-account event applies only to first PC pool");
        store.GmSetEvent(22,false,0,0);store.GmSetEvent(22,true,0,0);
        Check(store.Create(account,"AssignedGear"u8.ToArray(),template)==0,"create assigned-drop owner");
        var role=store.Characters(account.Id).Single();
        using var pcRules=new NativePvfResources(pvf,1);
        store.GmPcRoomDay(role,pcRules);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        var catalog=NativeItemCatalog.For(archive);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log,
            tutorialDropGenerator:a=>NativeTutorialMonsterDropGenerator.CreateForTest(a,1,ItemFactory()),
            tutorialSceneFactoryForTest:(_,_)=>scene,tutorialStartMapForTest:map);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        await client.Send(15,[]);await client.ReadUntil(0,27);
        using var select=new PacketWriter();
        select.U16(10000);select.Byte(0);select.Byte(0);select.Byte(0);
        await client.Send(16,select.ToArray());
        var startMap=await client.ReadUntil(0,29);
        await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
        var savedItems=new List<WorldItem>();
        for(int i=0;i<cases.Length;i++)
        {
            var (mob,item)=cases[i];
            var enemy=ParseEnemy(startMap.Body,i);
            Check(enemy.TemplateId==mob,$"spawn for independent table {mob}");
            await client.Send(39,DieMonster(enemy.Uid,enemy.TemplateId));
            var death=await client.ReadUntil(0,38);
            Check(death.Body.AsSpan().IndexOf(BitConverter.GetBytes(7455))>=0 &&
                death.Body.AsSpan().IndexOf(BitConverter.GetBytes(8461))>=0,"both active PC room events add their own PVF drops");
            Check(death.Body[2]>0,$"monster {mob} emitted no independent item {item}");
            var row=ParseEquipmentDrop(death.Body,catalog,item);
            await client.Send(43,Pickup(row.Uid));
            var notice=await client.ReadUntil(0,39);
            Check((await client.ReadUntil(1,43)).Body[0]==1 && BinaryPrimitives.ReadUInt16LittleEndian(notice.Body)==row.Uid,"claimed ground UID");
            var slot=BinaryPrimitives.ReadUInt16LittleEndian(notice.Body.AsSpan(14));
            var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State.Items.Single(entry=>entry.Location=="main" && entry.Slot==slot);
            Check(saved.ItemId==item && saved.AdditionalInfo==row.Grade && saved.AdditionalInfo>=0 && saved.SealState==1 &&
                saved.Durability==row.Durability && saved.Durability<=catalog.Get(item).Durability && saved.Identity!=null,
                $"sealed instance for {item}, add_info={saved.AdditionalInfo}");
            savedItems.Add(saved);
            var room=new TutorialRoom(scene.StartX,scene.StartY,map,1234,row.Uid,[]);
            var retained=room.GroundItems.Register(saved,(ushort)mob,true);
            var snapshot=WorldPackets.TutorialMap(scene,room);
            Check(snapshot[17]==1 && BinaryPrimitives.ReadUInt16LittleEndian(snapshot.AsSpan(19))==row.Uid &&
                BinaryPrimitives.ReadInt32LittleEndian(snapshot.AsSpan(21))==item &&
                BinaryPrimitives.ReadInt32LittleEndian(snapshot.AsSpan(25))==row.Grade &&
                BinaryPrimitives.ReadUInt16LittleEndian(snapshot.AsSpan(29))==row.Durability &&
                snapshot[31]==retained.Item.DisplayAmplifyType &&
                BinaryPrimitives.ReadUInt16LittleEndian(snapshot.AsSpan(32))==retained.Item.DisplayAmplifyValue,
                $"revisited map retains the sealed weapon {item}");
        }
        await client.DisposeAsync();
        await using var relog=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await relog.Login(account.Login);await relog.Select();
        var state=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var inventory=relog.Seen.Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==0);
        foreach(var item in savedItems)
        {
            using var prefix=new PacketWriter();
            prefix.U16((ushort)item.Slot);prefix.I32(item.ItemId);prefix.I32(item.AdditionalInfo);
            prefix.Byte(item.Attributes);prefix.U16((ushort)item.Durability);prefix.Byte(1);
            Check(state.Items.Contains(item) && inventory.Body.AsSpan().IndexOf(prefix.ToArray())>=0,
                $"saved instance and seal byte in NOTI13 after reselection for {item.ItemId}");
        }
        Check(savedItems.Select(i=>i.Identity).Distinct().Count()==cases.Length,"distinct equipment identities for weapons and accessories");
        var prototype=catalog.Get(cases[0].Item);
        var created=ItemFactory().CreateObjectSpecificEquipment(prototype,100,archive);
        Check(created.AdditionalInfo==new NativeLibcRandom(1).GetRandInt(0) && created.Durability==prototype.Durability,
            "assigned equipment draws its native add_info before the damage roll");
        Console.WriteLine($"PASS sealed independent drops 27111/34003/27564, CMD39/43, ground and inventory fields, GUIDs and relog; PVF {archive.ContentHash}");
    }

    internal static async Task Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates, ChannelDefinition channel)
    {
        Directory.CreateDirectory(directory);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var template = templates[0];
        var account = store.Login("wire-equip-drop", 20, 1);
        if (store.Create(account, "WireEquipment"u8.ToArray(), template) != 0)
            throw new InvalidDataException("Could not create isolated TCP equipment-pickup character.");
        var character = store.Characters(account.Id).Single();

        var (scene, seed, expectedEquipment, spawnOrder) = FindEquipmentSeed(archive);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log,
            tutorialDropGenerator: currentArchive => NativeTutorialMonsterDropGenerator.CreateForTest(currentArchive, seed, ItemFactory()),
            tutorialSceneFactoryForTest: (_, job) => job == 0 ? scene
                : throw new InvalidDataException($"Unexpected tutorial job in equipment wire fixture: {job}"),
            tutorialStartMapForTest: 61006,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, timeout.Token);
        try { await client.Login("wire-equip-drop"); }
        catch (Exception error) when (error is OperationCanceledException or IOException or InvalidDataException)
        { throw new InvalidDataException($"Equipment wire login did not receive its native ACK; server log={log}", error); }
        await client.Select();
        await client.Send(15, []);
        await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_ENTER_SELECT_DUNGEON);
        using (var select = new PacketWriter())
        {
            select.U16(10000); select.Byte(0); select.Byte(0); select.Byte(0);
            await client.Send(16, select.ToArray());
        }
        NativePacket startMap;
        try { startMap = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_START_MAP); }
        catch (Exception error) when (error is OperationCanceledException or IOException or InvalidDataException)
        { throw new InvalidDataException($"Equipment wire fixture failed to start selected PVF map 61006; server task={client.Serving.Exception}; packets={string.Join(',', client.Seen.Select(packet => $"{packet.Class}/{packet.Id}"))}; server log={log}", error); }
        var monster = ParseEnemy(startMap.Body, spawnOrder);
        using (var finishLoading = new PacketWriter())
        {
            finishLoading.U32(0); finishLoading.U32(0);
            await client.Send(37, finishLoading.ToArray());
        }
        await client.ReadUntil(1, 37);
        await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);
        await client.Send(39, DieMonster(monster.Uid, monster.TemplateId));
        var death = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_DIE_MONSTER);
        var drop = ParseEquipmentDrop(death.Body, NativeItemCatalog.For(archive));
        ushort worldUid = ReadWorldUid(client.Seen);
        Check(drop.ItemId == expectedEquipment.ItemId && drop.Grade == expectedEquipment.AdditionalInfo
            && drop.Durability == expectedEquipment.Durability && drop.Attributes == expectedEquipment.Attributes,
            "the encrypted drop row comes from the predicted PVF prototype and independent deterministic creation streams");

        // Explicitly isolated inventory-capacity fixtures. Both world JSON and
        // the inventory mirror are changed in one transaction; no runtime DB is used.
        var baseline = store.LoadCharacter(account.Id, character.Id, template, archive);
        var definitions = NativeItemCatalog.For(archive);
        var fillerFactory = new NativeItemFactory(23, 7, new CreationTime());
        var occupiedPage = baseline.State.Items.ToList();
        foreach (int slot in definitions.Get(drop.ItemId).StorageSlots(baseline.State.InventoryCapacity))
            if (!occupiedPage.Any(item => item.Location == "main" && item.Slot == slot))
                occupiedPage.Add(fillerFactory.CreateDefault(definitions.Get(drop.ItemId), 1, slot));
        var pageFull = baseline.State with { Items = occupiedPage.ToArray() };
        var bothFull = pageFull with { Items = [..pageFull.Items,
            ..Enumerable.Range(3, 6).Select(slot => fillerFactory.CreateDefault(definitions.Get(8474), 1, slot))] };
        PersistFixture(bothFull);
        string fullSnapshot = Snapshot(); int beforeFull = client.Seen.Count;
        await client.Send(43, Pickup(drop.Uid));
        var fullError = await client.ReadUntil(1, 43);
        Check(fullError.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 4 })
            && Snapshot() == fullSnapshot && NoPickupNotice(beforeFull),
            "full equipment page and quickslots reject pickup without inventory changes or NOTI39");

        PersistFixture(pageFull);
        Execute("CREATE TRIGGER equipment_pickup_fixture_abort BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated equipment pickup failure'); END");
        string failedSnapshot = Snapshot(); int beforeFailure = client.Seen.Count;
        await client.Send(43, Pickup(drop.Uid));
        var failed = await client.ReadUntil(1, 43);
        Check(failed.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 1 })
            && Snapshot() == failedSnapshot && NoPickupNotice(beforeFailure),
            "failed equipment SQL commit rolls back the inventory mirror and world JSON without publishing NOTI39");
        Execute("DROP TRIGGER equipment_pickup_fixture_abort");

        await client.Send(43, Pickup(drop.Uid));
        var notification = await client.ReadUntil(0, (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM);
        var ack = await client.ReadUntil(1, 43);
        Check(ack.Body.Length != 0 && ack.Body[0] == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(notification.Body) == drop.Uid
            && BinaryPrimitives.ReadUInt16LittleEndian(notification.Body.AsSpan(2)) == worldUid
            && notification.Body.AsSpan(4, 8).ToArray().All(value => value == 0)
            && BinaryPrimitives.ReadUInt16LittleEndian(notification.Body.AsSpan(12)) == worldUid
            && BinaryPrimitives.ReadUInt16LittleEndian(notification.Body.AsSpan(14)) == 3 && notification.Body[16] == 0,
            "the same UID retries after capacity/SQL failures and uses native equipment-page-to-quickslot fallback before NOTI39/ACK");

        var loaded = new LocalStore(database).LoadCharacter(account.Id, character.Id, template, archive);
        var stored = loaded.State.Items.SingleOrDefault(item => item.Location == "main" && item.ItemId == drop.ItemId
            && item.Identity != null && item.AdditionalInfo == drop.Grade
            && item.Durability == drop.Durability && item.Attributes == drop.Attributes);
        Check(stored != null && stored == (expectedEquipment with { Location = "main", Slot = 3 }),
            "encrypted equipment pickup preserves the exact ground GUID, grade, upgrade and endurance in quickslot3");
        int beforeReplay = client.Seen.Count;
        await client.Send(43, Pickup(drop.Uid));
        var replay = await client.ReadUntil(1, 43);
        var afterReplay = new LocalStore(database).LoadCharacter(account.Id, character.Id, template, archive);
        Check(replay.Body.AsSpan(0, 2).SequenceEqual(new byte[] { 0, 21 })
            && afterReplay.State.Items.Single(item => item.Identity == stored!.Identity) == stored && NoPickupNotice(beforeReplay),
            "replayed encrypted equipment UID is rejected without duplicating or mutating the equipment instance");
        string beforeNegativeMove = Snapshot();
        using (var invalidMove = new PacketWriter())
        {
            invalidMove.Byte(0); invalidMove.U16(3); invalidMove.U32((uint)drop.ItemId); invalidMove.I32(-1);
            invalidMove.Byte(0); invalidMove.U16(3); invalidMove.U32((uint)drop.ItemId);
            invalidMove.I32(0); invalidMove.Byte(0); invalidMove.Byte(0);
            await client.Send(19, invalidMove.ToArray());
        }
        // Native check_error rejects a negative source_add_info without an
        // ACK. A following valid no-op CMD19 must be the next response and
        // prove the invalid frame neither changed inventory nor broke TCP.
        using (var validMove = new PacketWriter())
        {
            validMove.Byte(0); validMove.U16(3); validMove.U32((uint)drop.ItemId); validMove.I32(0);
            validMove.Byte(0); validMove.U16(3); validMove.U32((uint)drop.ItemId);
            validMove.I32(0); validMove.Byte(0); validMove.Byte(0);
            await client.Send(19, validMove.ToArray());
        }
        var validMoveAck = await client.ReadUntil(1, 19);
        Check(validMoveAck.Body.Length >= 1 && validMoveAck.Body[0] == 1
            && Snapshot() == beforeNegativeMove,
            "negative CMD19 source_add_info is silently rejected without mutation and the same connection accepts the next valid swap");
        var dropDefinition = definitions.Get(drop.ItemId);
        var priorEquipment = afterReplay.State.Items.SingleOrDefault(item => item.Location == "equipment"
            && item.Slot == dropDefinition.EquipmentSlot);
        using (var move = new PacketWriter())
        {
            move.Byte(0); move.U16(3); move.U32((uint)drop.ItemId); move.I32(0);
            move.Byte(3); move.U16(checked((ushort)dropDefinition.EquipmentSlot));
            move.U32(checked((uint)(priorEquipment?.ItemId ?? 0))); move.I32(0); move.Byte(0); move.Byte(0);
            await client.Send(19, move.ToArray());
        }
        Check((await client.ReadUntil(1, 19)).Body[0] == 1,
            "picked equipment in a fallback quickslot can be worn through the actual encrypted inventory swap");
        var wornState = store.LoadCharacter(account.Id, character.Id, template, archive).State;
        Check(wornState.Items.Single(item => item.Identity == stored!.Identity)
                == (stored! with { Location = "equipment", Slot = dropDefinition.EquipmentSlot })
            && (priorEquipment == null || wornState.Items.Single(item => item.Location == "main" && item.Slot == 3)
                == (priorEquipment with { Location = "main", Slot = 3 })),
            "equipping from the fallback quickslot preserves the drop instance and returns the previous equipment to that slot");
        Console.WriteLine($"PASS encrypted TCP ordinary equipment CMD39→NOTI38→CMD43→NOTI39/ACK item={drop.ItemId} UID={drop.Uid}");
        bool NoPickupNotice(int start) => !client.Seen.Skip(start).Any(packet => packet.Class == 0
            && packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_GET_ITEM);
        void Execute(string sql)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open(); using var command = db.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
        }
        void PersistFixture(WorldState state)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
            command.Parameters.AddWithValue("$id", character.Id); command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state));
            command.ExecuteNonQuery(); command.Parameters.RemoveAt("$document");
            command.CommandText = "DELETE FROM character_items WHERE character_id=$id"; command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,$location,$slot,$item,$count)";
            var location = command.Parameters.Add("$location", SqliteType.Text); var slot = command.Parameters.Add("$slot", SqliteType.Integer);
            var itemId = command.Parameters.Add("$item", SqliteType.Integer); var count = command.Parameters.Add("$count", SqliteType.Integer);
            foreach (var item in state.Items)
            { location.Value = item.Location; slot.Value = item.Slot; itemId.Value = item.ItemId; count.Value = item.Count; command.ExecuteNonQuery(); }
            transaction.Commit();
        }
        string Snapshot()
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "SELECT document FROM character_world_state WHERE character_id=$id";
            command.Parameters.AddWithValue("$id", character.Id); string state = (string)command.ExecuteScalar()!;
            command.CommandText = "SELECT id,location,slot,item_id,count FROM character_items WHERE character_id=$id ORDER BY id";
            using var reader = command.ExecuteReader(); var rows = new List<object[]>();
            while (reader.Read()) { var values = new object[5]; reader.GetValues(values); rows.Add(values); }
            return JsonSerializer.Serialize(new { state, rows });
        }
    }

    private static (TutorialScene Scene, uint Seed, WorldItem Equipment, int SpawnOrder) FindEquipmentSeed(NativePvfArchive archive)
    {
        var dungeon = NativeDungeonCatalog.For(archive).Get(10000);
        var maps = NativeMapCatalog.For(archive);
        foreach (var maze in dungeon.Mazes.Where(maze => maze.QuestType == -1))
        foreach (var start in maze.Starts)
        foreach (var boss in maze.Bosses)
        {
            var loadedScene = NativeDungeonSceneLoader.Load(archive, 0, dungeon, maze, start, boss, maps);
            if (!loadedScene.Monsters.ContainsKey(61006)) continue;
            // The wire test enters this real PVF tutorial map directly. Only
            // the isolated test scene's start list is changed; production
            // dungeon/map selection and run routing are untouched.
            var scene = loadedScene with { StartMaps = [61006] };
            var monsters = scene.Monsters[61006].Where(value => value.Team == 100).ToArray();
            if (monsters.Length == 0) throw new InvalidDataException("PVF generic tutorial map 61006 has no enemy.");
            foreach (var monster in monsters)
            for (uint seed = 1; seed <= 4096; seed++)
            {
                try
                {
                    var generated = NativeTutorialMonsterDropGenerator.CreateForTest(archive, seed, ItemFactory())
                        .Generate(scene, 61006, monster, suppressRandomDrop: 0, characterLevel: 1, characterMoney: 0);
                    var equipment = generated.FirstOrDefault(item => item.ItemId != 0 && !item.Stackable);
                    if (equipment != null) return (scene, seed, equipment, monster.SpawnOrder);
                }
                catch (NotSupportedException) { }
            }
        }
        throw new InvalidDataException("No fixed native seed produced ordinary equipment on PVF generic tutorial map 61006.");
    }

    private static DropRow ParseEquipmentDrop(byte[] body, NativeItemCatalog items,int? expected=null)
    {
        if (body.Length < 3) throw new InvalidDataException("Native equipment NOTI38 body is truncated.");
        for (int index = 0; index < body[2]; index++)
        {
            int at = 3 + index * 29;
            if (body.Length < at + 29) throw new InvalidDataException("Native equipment NOTI38 row is truncated.");
            int itemId = BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(at + 2));
            if (itemId <= 0 || items.Get(itemId).Stackable || expected.HasValue && itemId!=expected) continue;
            return new(BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(at)), itemId,
                BinaryPrimitives.ReadInt32LittleEndian(body.AsSpan(at + 7)),
                BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(at + 11)), body[at + 6]);
        }
        throw new InvalidDataException("CMD39 did not serialize the fixed-seed ordinary equipment drop.");
    }

    private static (ushort Uid, ushort TemplateId) ParseEnemy(byte[] body, int spawnOrder)
    {
        using var stream = new MemoryStream(body); using var reader = new BinaryReader(stream);
        _ = reader.ReadBytes(3); _ = reader.ReadInt32(); _ = reader.ReadBytes(2); _ = reader.ReadInt32();
        _ = reader.ReadByte(); _ = reader.ReadUInt16();
        int count = reader.ReadByte();
        for (int index = 0; index < count; index++)
        {
            _ = reader.ReadUInt16(); int spawn = reader.ReadInt32();
            ushort uid = reader.ReadUInt16(); ushort monster = checked((ushort)reader.ReadInt32());
            _ = reader.ReadByte(); byte kind = reader.ReadByte(); _ = reader.ReadBytes(2);
            if (kind == 0 && spawn == spawnOrder) return (uid, monster);
        }
        throw new InvalidDataException("Tutorial equipment wire map has no ordinary enemy.");
    }

    private static byte[] DieMonster(ushort uid, ushort templateId)
    {
        using var writer = new PacketWriter();
        writer.U16(uid); writer.U16(templateId); writer.U32(0); writer.U32(0);
        writer.U32(0); writer.U32(0); writer.Byte(0);
        writer.U16(0); writer.U16(0); writer.Byte(0); writer.Byte(0); writer.Byte(0); writer.Byte(0);
        writer.U16(0); writer.Byte(0); writer.I32(0); writer.I32(0);
        for (int index = 0; index < 7; index++) writer.U16(0);
        return writer.ToArray();
    }

    private static byte[] Pickup(ushort uid)
    {
        using var writer = new PacketWriter();
        writer.U16(uid); writer.Byte(0); writer.Byte(0);
        writer.U16(0); writer.U16(0); writer.U16(0);
        writer.U16(0); writer.U16(0); writer.U16(0);
        return writer.ToArray();
    }

    private static ushort ReadWorldUid(IReadOnlyList<NativePacket> packets)
    {
        var packet = packets.FirstOrDefault(value => value.Class == 0
            && value.Id == (ushort)NotificationType.ENUM_NOTIPACKET_USER_STATE)
            ?? throw new InvalidDataException("Selected equipment-pickup character lacks USER_STATE.");
        if (packet.Body.Length < 3) throw new InvalidDataException("Equipment-pickup world UID is truncated.");
        return BinaryPrimitives.ReadUInt16LittleEndian(packet.Body.AsSpan(1));
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidDataException("Native equipment network selftest failed: " + name);
    }
}
