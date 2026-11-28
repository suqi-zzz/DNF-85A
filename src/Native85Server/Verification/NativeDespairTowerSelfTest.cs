using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDespairTowerSelfTest
{
    private sealed class TestClock : TimeProvider
    {
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    internal static async Task Run(NativePvfArchive source, string directory, bool namedFloor = false)
    {
        const int rewardId = 3055;
        const string probabilities = "etc/itemdropinfo_clearreward.etc";
        int testFloor = namedFloor ? 10 : 1;
        string firstFloorFile = NativeDungeonCatalog.For(source).Get(new NativeDespairTower(source).Dungeon(testFloor)).Resource;
        var replacements = new Dictionary<string,byte[]>();
        uint itemTag = NativePvfFixture.EnsureString(source,replacements,"[item]");
        replacements[firstFloorFile] = NativePvfFixture.AppendIntegerSection(source.Read(firstFloorFile),itemTag,rewardId,101);
        replacements[probabilities] = NativePvfFixture.ChangeAfter(source,probabilities,"[drop kind prob]",1,0);
        string path = Path.Combine(directory,"despair.pvf");
        NativePvfFixture.Write(source,path,replacements);
        using var resources = new NativePvfResources(path,1);
        string database = Path.Combine(directory,"native85.db");
        var clock = new TestClock();
        var store = new LocalStore(database,clock);
        var account = store.Login("despair",20,1);
        var template = resources.Templates[0];
        if (store.Create(account,"TowerHero"u8.ToArray(),template)!=0) throw new InvalidDataException("进塔夹具建角失败。");
        var role = store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,role.Id,31);
        var gate = (from town in resources.Towns.Towns.Values
                    from area in town.Areas.Values
                    where resources.WorldMaps.AtArea(resources.Towns,town.Id,area.Id)?.HasDungeon(resources.Tower.BaseDungeon)==true
                    select (Town:town, Area:area)).First();
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,resources.Archive).State;
        var state = Reload();
        byte[] flags = state.ClearedQuests.ToArray();
        foreach (var q in (gate.Town.JobPermissions.GetValueOrDefault(role.Job)??gate.Town.Permission).CompletedQuests) flags[q]=1;
        using (var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open(); using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE characters SET level=70 WHERE id=$id; UPDATE character_world_state SET document=$s WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$s",JsonSerializer.Serialize(state with { Village=gate.Town.Id,Area=gate.Town.GateArea,
                ClearedQuests=flags, Despair=state.Despair with { LastFloor=testFloor-1 } }));
            cmd.ExecuteNonQuery();
        }
        int Owned(WorldState s)=>s.Items.Where(i=>i.ItemId==rewardId).Sum(i=>i.Count);
        int before=Owned(Reload());
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var log=new StringWriter();
        await using var host=new ServerHost(resources.Archive,directory,log,clock);
        var channel=resources.Channels.First(c=>c.ChannelId==11);
        byte[] selectFloor=[(byte)(resources.Tower.BaseDungeon&255),(byte)(resources.Tower.BaseDungeon>>8),0,0,0];
        async Task ToGate(NativeNetworkRecoverySelfTest.Client client)
        {
            await client.Login(account.Login);await client.Select();
            byte[] area=NativeTownDirectionWireSelfTest.Area((byte)gate.Area.Id,5);
            area[0]=(byte)gate.Town.Id;
            await client.Send(36,area);await client.Send(439,[]);await client.ReadUntil(1,439);
            await client.Send(15,[]);await client.ReadUntil(0,27);
        }
        if (namedFloor)
        {
            var modelAccount=store.Login("tower-model",20,1);
            if (store.Create(modelAccount,"TowerModel"u8.ToArray(),resources.Templates[11])!=0)
                throw new InvalidDataException("动态 APC 夹具建角失败。");
            var model=store.Characters(modelAccount.Id).Single();
            var modelState=store.LoadCharacter(model.AccountId,model.Id,resources.Templates[model.Job],resources.Archive).State;
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
            db.Open();
            using var assign=db.CreateCommand();
            assign.CommandText="INSERT INTO charac_tower_despair_apc(charac_no) VALUES(0),(0),($id)";
            assign.Parameters.AddWithValue("$id",model.Id); assign.ExecuteNonQuery();
            await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await ToGate(client);
            await client.Send(16,selectFloor);
            if (!(await client.ReadUntil(1,16)).Body.AsSpan().StartsWith(new byte[]{0,19}) ||
                store.ReadTowerApc(resources.Tower,20,clock.Now.ToUnixTimeSeconds())?.Name.SequenceEqual(model.Name)!=true)
                throw new InvalidDataException("名单空位导致后续动态楼层错配。");
            assign.CommandText="UPDATE charac_tower_despair_apc SET charac_no=$id WHERE rowid=2";
            assign.ExecuteNonQuery();
            await client.Send(16,selectFloor);
            var zero=new PacketReader((await client.ReadUntil(0,346)).Body);
            if(zero.Byte()!=0 || zero.Dstr(30).Length!=0) throw new InvalidDataException("第零层清除记录错误。");
            var apc=new PacketReader((await client.ReadUntil(0,346)).Body);
            if (apc.Byte()!=10 || !apc.Dstr(30).SequenceEqual(model.Name) || apc.Byte()!=model.Level ||
                apc.Byte()!=model.Job || apc.Byte()!=model.GrowType || !apc.Dstr(30).SequenceEqual(modelState.GuildName) || apc.I32()!=0)
                throw new InvalidDataException("动态层资料不是配置位置上的角色。");
            for (int slot=0;slot<23;slot++)
            {
                int item=apc.I32();
                if (slot==11 && item!=modelState.Items.Single(i=>i.Location=="equipment" && i.Slot==11).ItemId)
                    throw new InvalidDataException("动态 APC 武器错位。");
            }
            var desc=(await client.ReadUntil(0,28)).Body;
            if (BinaryPrimitives.ReadUInt16LittleEndian(desc.AsSpan(10))!=10) throw new InvalidDataException("动态层号错误。");
            var room=(await client.ReadUntil(0,29)).Body;
            assign.CommandText="UPDATE charac_tower_despair_apc SET charac_no=0 WHERE rowid=2";
            assign.ExecuteNonQuery();
            await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
            ushort boss=BinaryPrimitives.ReadUInt16LittleEndian(room.AsSpan(23));
            await client.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(boss,suppressDrops:true)); await client.ReadUntil(0,38);
            clock.Now=clock.Now.AddSeconds(3);
            await client.Send(439,[]);
            var receipt=new PacketReader((await client.ReadUntil(0,347)).Body);
            receipt.I32();
            if(receipt.U16()!=10 || receipt.Byte()!=10) throw new InvalidDataException("动态层结算头错误。");
            for(int i=0;i<9;i++)
                if(receipt.I32()!=rewardId || receipt.I32()!=1) throw new InvalidDataException("动态层九次奖励错误。");
            var cleared=Reload();
            if(receipt.I32()!=1252 || receipt.I32()!=1 || Owned(cleared)!=before+9 || cleared.Despair.LastFloor!=10 ||
                cleared.Items.Where(i=>i.ItemId==1252).Sum(i=>i.Count)!=state.Items.Where(i=>i.ItemId==1252).Sum(i=>i.Count)+1)
                throw new InvalidDataException("动态层阶段奖励未到账。");
            Console.WriteLine("PASS dynamic tower roster hole, selected profile packet, pinned admission, nine drops and period reward");
            return;
        }
        await using(var first=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await ToGate(first);await first.Send(16,selectFloor);
            var desc=(await first.ReadUntil(0,28)).Body;
            if (BinaryPrimitives.ReadUInt16LittleEndian(desc.AsSpan(10))!=1 || Reload().Despair.Entries!=0)
                throw new InvalidDataException("选层或入场计次时机有误。");
            var room=(await first.ReadUntil(0,29)).Body;
            await first.Send(37,new byte[8]);await first.ReadUntil(0,30);
            if (Reload().Despair.Entries!=1) throw new InvalidDataException("首次免费进塔未计次。");
            ushort boss=BinaryPrimitives.ReadUInt16LittleEndian(room.AsSpan(23));
            await first.Send(39,NativeNetworkGlobalTutorialSelfTest.DieMonster(boss,suppressDrops:true));
            await first.ReadUntil(0,38);
            // Disconnect as soon as the client can observe the death, without waiting for the result screen.
        }
        await using var again=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await ToGate(again);
        var saved=Reload();
        if(saved.Despair.LastFloor!=1 || saved.Despair.LastClearRun==Guid.Empty ||
            saved.Despair.LastClearRun!=saved.Despair.LastEntryRun || Owned(saved)!=before+5)
            throw new InvalidDataException("结算前断线丢失楼层或奖励。");
        await again.Send(16,selectFloor);
        if(!(await again.ReadUntil(1,16)).Body.AsSpan().StartsWith(new byte[]{0,245}) || Owned(Reload())!=before+5)
            throw new InvalidDataException("重登后重复奖励或同日重入。");
        await again.DisposeAsync();
        clock.Now=clock.Now.AddDays(1);
        await using var tomorrow=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await ToGate(tomorrow);
        var rollover=Reload().Despair;
        if (rollover.Entries!=0 || rollover.LastFloor!=1 || rollover.WeeklyEntries!=saved.Despair.WeeklyEntries ||
            rollover.LastClearRun!=saved.Despair.LastClearRun || rollover.LastClear!=saved.Despair.LastClear)
            throw new InvalidDataException("跨日后未独立重置每日进塔次数。");
        await tomorrow.Send(16,selectFloor);
        var nextFloor=(await tomorrow.ReadUntil(0,28)).Body;
        if (BinaryPrimitives.ReadUInt16LittleEndian(nextFloor)!=resources.Tower.Dungeon(2) ||
            BinaryPrimitives.ReadUInt16LittleEndian(nextFloor.AsSpan(10))!=2)
            throw new InvalidDataException("次日选图未从同一入口进入 PVF 第二层。");
        await tomorrow.ReadUntil(0,29);
        await tomorrow.Send(37,new byte[8]); await tomorrow.ReadUntil(0,30);
        var entered=Reload().Despair;
        if (entered.Entries!=1 || entered.WeeklyEntries!=rollover.WeeklyEntries+1 || entered.LastFloor!=1 ||
            Owned(Reload())!=before+5)
            throw new InvalidDataException("第二层首次加载计次或已有奖励异常。");
        Console.WriteLine("PASS next-day reset, retained clear progress and free admission to configured second floor");
        Console.WriteLine("PASS tower selector, free entry, load accounting, boss death, disconnect before result, relog and five rewards once");
    }
}
