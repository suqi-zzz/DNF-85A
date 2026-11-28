using Microsoft.Data.Sqlite;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeOrdinaryHellMapSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory, bool blood=false, bool fight=false,bool hell=false)
    {
        using var resources = new NativePvfResources(archive.Path, 1);
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log = File.CreateText(Path.Combine(directory, "normal-mode.log"));
        log.AutoFlush = true;
        await using var host = new ServerHost(archive, directory, log);
        var cases = hell ? new[]{(36,(byte)0,"SealHunter")} : blood ? new[] { (11006,(byte)4,"BloodTemple"),(11007,(byte)8,"Ultimate") }
            : new[] { (36, (byte)0, "Underfoot"), (44, (byte)11, "IcePalace") };
        foreach (var (id, job, name) in cases)
        {
            var dungeon = resources.Dungeons.Get(id);
            var gate = (from town in resources.Towns.Towns.Values from area in town.Areas.Values
                        where resources.WorldMaps.AtArea(resources.Towns, town.Id, area.Id)?.HasDungeon(id) == true
                        select (town, area)).First();
            var account = store.Login(name, 20, 1);
            if (store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), resources.Templates[job]) != 0)
                throw new InvalidDataException("普通地下城夹具建角失败。");
            var role = store.Characters(account.Id).Single();
            store.SetTutorialFlag(account.Id, role.Id, 31);
            var state = store.LoadCharacter(account.Id, role.Id, resources.Templates[job], archive).State;
            var flags = state.ClearedQuests.ToArray();
            foreach (int quest in (gate.town.JobPermissions.GetValueOrDefault(job) ?? gate.town.Permission).CompletedQuests)
                flags[quest] = 1;
            var world=resources.WorldMaps.AtArea(resources.Towns,gate.town.Id,gate.area.Id)!;
            if(hell) foreach(int quest in world.HellQuests) flags[quest]=1;
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = "UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$state WHERE character_id=$id";
            sql.Parameters.AddWithValue("$level", dungeon.MinimumRequiredLevel);
            sql.Parameters.AddWithValue("$id", role.Id);
            int startingMoney = blood ? 40000 : state.Money;
            sql.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state with { Money=startingMoney,Village = gate.town.Id,
                Area = gate.area.Id, ClearedQuests = flags }));
            sql.ExecuteNonQuery();
            if(hell)
            {
                var pass=world.FreePassItems[0];
                var items=NativeItemCatalog.For(archive);
                var grant=NativeItemFactory.Standalone.CreateDefault(items.Get(pass.Item),pass.Count,0);
                if(store.PickupMonsterStackable(account.Id,role.Id,resources.Templates[job],archive,grant).Error!=0)
                    throw new InvalidDataException("深渊测试入场券未入包。");
            }
            var channel = resources.Channels.First(c => c.ChannelId == 11);
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
            await client.Login(account.Login);
            await client.Select();
            byte[] travel = NativeTownDirectionWireSelfTest.Area((byte)gate.area.Id, 5);
            travel[0] = (byte)gate.town.Id;
            await client.Send(36, travel);
            await client.Send(439, []);
            await client.ReadUntil(1, 439);
            await client.Send(15, []);
            await client.ReadUntil(0, 27);
            using var pick = new PacketWriter();
            pick.U16((ushort)id);
            pick.Byte((byte)(dungeon.FixedDifficulty ?? 0));
            pick.Byte(hell ? (byte)1 : (byte)0);
            pick.Byte(0);
            await client.Send(16, pick.ToArray());
            if(hell)
            {
                var entry=(await client.ReadUntil(0,28)).Body;
                var layout=dungeon.Mazes[entry[3]];
                if(entry[6]!=layout.SealX || entry[7]!=layout.SealY) throw new InvalidDataException("选图未给出封印坐标。");
                var startRoom=(await client.ReadUntil(0,29)).Body;
                if(startRoom[7]==0) throw new InvalidDataException("首房未设置深渊难度。");
                var loaded=store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive);
                if(loaded.State.Items.Any(i=>i.ItemId==world.FreePassItems[0].Item)) throw new InvalidDataException("深渊入场券未扣。");
                var scene=NativeSoloDungeon.Load(resources,loaded,dungeon,0,hell:true);
                var seal=scene.Monsters[layout.SealMap].Where(m=>m.HellGroupOrder!=0).ToArray();
                if(seal.Length==0 || seal.Any(m=>m.HellDifficulty!=scene.HellDifficulty))
                    throw new InvalidDataException("封印房怪物未按难度生成。");
                Console.WriteLine($"PASS active Hell Party: actual CMD16, consumed pass, seal coordinates {layout.SealX},{layout.SealY}, map {layout.SealMap}, {seal.Length} group members");
                continue;
            }
            if (blood)
            {
                var info = new PacketReader((await client.ReadUntil(0,212)).Body);
                if (info.U16()!=id || info.Byte()!=0) throw new InvalidDataException("祭坛选择信息错误。");
                var first = new PacketReader((await client.ReadUntil(0,211)).Body);
                first.Byte(); first.Byte(); first.I32();
                if (first.Byte()!=0 || first.Byte()!=1)
                    throw new InvalidDataException("祭坛房间未初始化。");
                int mapId=first.U16();
                if (!resources.Maps.BelongsToDungeon(mapId,id))
                    throw new InvalidDataException("祭坛入房数据错误。");
                WorldState Reload() => store.LoadCharacter(account.Id,role.Id,resources.Templates[job],archive).State;
                if (Reload().UsedDungeonEntries.GetValueOrDefault(id)!=0 || Reload().Money!=startingMoney)
                    throw new InvalidDataException("首房载入前提前扣费。");
                await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
                await client.Send(37,new byte[8]); await client.Send(439,[]); await client.ReadUntil(1,439);
                int fee = id==11006 ? NativeBloodAdmission.For(archive).Fee(dungeon.MinimumRequiredLevel,0) : 0;
                var loaded=Reload();
                if (loaded.UsedDungeonEntries.GetValueOrDefault(id)!=1 || loaded.Money!=startingMoney-fee ||
                    id==11006 && loaded.BloodWeek?.Entries!=1 || loaded.Fatigue!=state.Fatigue)
                    throw new InvalidDataException("祭坛载入扣次、费用或疲劳错误。");
                if(fight)
                {
                    var waves=resources.Maps.BloodWaves(mapId);
                    await client.Send(258,[]); await client.Send(258,[]);
                    var countdown=new PacketReader((await client.ReadUntil(0,215)).Body);
                    if(countdown.Byte()!=1 || countdown.I32()!=waves.Phases[0].Delay)
                        throw new InvalidDataException("首轮倒计时与地图不符。");
                    var spawn=new PacketReader((await client.ReadUntil(0,210)).Body);
                    int count=spawn.U16();
                    var ids=new List<ushort>();
                    var rows=waves.Phases.Take(Math.Max(1,waves.Phases[0].TimerCount)).ToArray();
                    for(int i=0;i<count;i++)
                    {
                        spawn.Byte(); ids.Add(spawn.U16()); int monster=spawn.I32();
                        spawn.Byte(); byte level=spawn.Byte(); ushort rate=spawn.U16(), x=spawn.U16(), y=spawn.U16(), range=spawn.U16();
                        if (level!=(waves.Ultimate ? 70 : 60) || !rows.Any(p=>p.Monster.Id==monster &&
                            p.Monster.X==x && p.Monster.Y==y && p.Monster.Range==range && (ushort)(p.Rate*1000)==rate))
                            throw new InvalidDataException("实际刷怪与本图配置不符。");
                    }
                    if (ids.Count==0 || ids.Distinct().Count()!=ids.Count) throw new InvalidDataException("祭坛怪物标识无效。");
                    using var kills=new PacketWriter(); kills.Byte((byte)ids.Count); foreach(var uid in ids) kills.U16(uid);
                    await client.Send(255,kills.ToArray());
                    if (waves.Ultimate)
                    {
                        var choice=new PacketReader((await client.ReadUntil(0,294)).Body);
                        if(choice.Byte()!=0 || choice.Byte()!=1 || choice.U16()!=10) throw new InvalidDataException("未收到第二轮难度选择。");
                        await client.Send(314,[2]);
                        if(!(await client.ReadUntil(1,314)).Body.AsSpan().StartsWith(new byte[]{1,2}))
                            throw new InvalidDataException("选择极限祭坛困难档失败。");
                        await client.ReadUntil(0,215);
                        var next=new PacketReader((await client.ReadUntil(0,210)).Body);
                        if(next.U16()==0) throw new InvalidDataException("困难档未刷怪。");
                        next.Byte();next.U16();int monster=next.I32();
                        if(!waves.Phases.Any(p=>p.Round==1 && p.Difficulty==2 && p.Monster.Id==monster))
                            throw new InvalidDataException("刷怪未用所选难度。");
                    }
                    Console.WriteLine($"PASS altar battle: dungeon {id}, native room {mapId}, first spawn {count}, deaths and round choice");
                }
                Console.WriteLine($"PASS altar {id}: selection, actual start map, first load, single debit {fee}, duplicate load");
                continue;
            }
            var header = await client.ReadUntil(0, 28);
            var room = await client.ReadUntil(0, 29);
            int map = BitConverter.ToUInt16(room.Body, 14);
            if (BitConverter.ToUInt16(header.Body) != id || !resources.Maps.BelongsToDungeon(map, id)
                || dungeon.Mazes.Any(maze => maze.SealMap == map))
                throw new InvalidDataException($"普通模式首房错误，地下城 {id} 地图 {map}。");
            await client.Send(37, new byte[8]);
            await client.ReadUntil(0, 30);
            Console.WriteLine($"PASS normal-mode selection, admission and room load: dungeon {id}, map {map}, job {job}");
        }
    }
}
