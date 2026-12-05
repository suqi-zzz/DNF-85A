using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeUnsealScrollSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        const string prices="etc/randomoption/randomizedoptionoverall2.etc";
        string limits="character/"+NativeCharacterInitialData.Index(source,"character/expertjob.lst")[2];
        string pvf=Path.Combine(directory,"scrolls.pvf");
        string next=Path.Combine(directory,"candidate.pvf");
        var tokens=source.Tokens(prices);
        int first=NativePvfSections.FindUnique(tokens,prices,"[break seal cost]")+1;
        int priceRow=Enumerable.Range(first,tokens.Count-first).TakeWhile(i=>tokens[i].Type!=5)
            .Single(i=>(i-first)%4==0 && tokens[i].Integer==2 && tokens[i+1].Integer==80 && tokens[i+2].Integer==1);
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]>{
            [prices]=NativePvfFixture.ChangeToken(source,prices,tokens[priceRow+2],999)
        });
        using var startup=new NativePvfArchive(pvf);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("unseal-scrolls",20,1);
        var template=CharacterTemplates.Load(source)[2];
        Check(store.Create(account,"ScrollUser"u8.ToArray(),template)==0,"创建隔离角色");
        var role=store.Characters(account.Id).Single();
        var items=NativeItemCatalog.For(source);
        var pairs=new[]{(2200106,2600460),(2200110,2600461),(2200114,2600462),(104000034,2600546)};
        var slots=new List<(ushort Weapon,ushort Scroll)>();
        foreach(var (weapon,scroll) in pairs)
        {
            var gear=store.PickupMonsterEquipment(account.Id,role.Id,template,source,
                NativeItemFactory.Standalone.CreateRandomOptionEquipment(items.Get(weapon),0,null));
            var supply=store.PickupMonsterStackable(account.Id,role.Id,template,source,
                NativeItemFactory.Standalone.CreateDefault(items.Get(scroll),scroll==2600460 ? 2 : 1,0));
            Check(gear.Error==0 && supply.Error==0,$"发放 {weapon}/{scroll}");
            slots.Add(((ushort)gear.DestinationSlot,(ushort)supply.DestinationSlot));
        }
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,source).State;
        var initial=Load();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log=new StringWriter();
        await using var host=new ServerHost(startup,directory,log);
        startup.Dispose();
        var channel=ChannelCatalog.Enabled(source).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        byte[] Request(ushort weapon,ushort scroll)
        {
            using var body=new PacketWriter();body.U16(weapon);body.U16(scroll);return body.ToArray();
        }
        async Task Denied(ushort weapon,ushort scroll,int error)
        {
            var before=Load();
            await client.Send(398,Request(weapon,scroll));
            var reply=(await client.ReadUntil(1,398)).Body;
            Check(reply[0]==0 && reply[1]==error,$"装备格 {weapon}、卷轴格 {scroll} 预期 {error}，实际 {Convert.ToHexString(reply)}");
            var after=Load();
            Check(after.Money==before.Money && after.Items.SequenceEqual(before.Items),"拒绝保留金钱与所有背包记录");
        }
        await Denied(slots[3].Weapon,120,21);
        await Denied(slots[3].Weapon,slots[0].Weapon,17);
        await Denied(slots[3].Weapon,slots[3].Scroll,17);
        const string capTag="[unseal scroll level limit info]";
        var lowerCap=source.Read(limits);
        for(int i=0;i<pairs.Length;i++)
            NativePvfFixture.ChangeAfter(source,limits,capTag,2+2*i,(uint)(items.Get(pairs[i].Item1).MinimumLevel-1),lowerCap);
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[limits]=lowerCap});File.Move(next,pvf,true);
        foreach(var pair in slots) await Denied(pair.Weapon,pair.Scroll,17);
        using(var limited=new NativePvfArchive(pvf)) Console.WriteLine($"PASS four scrolls rejected one level above caps; PVF {limited.ContentHash}");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>());File.Move(next,pvf,true);
        for(int i=0;i<slots.Count;i++)
        {
            var (weapon,scroll)=slots[i];
            if(i>0) await Denied(weapon,slots[0].Scroll,17);
            var frame=client.Encode(398,Request(weapon,scroll));
            if(i==0)
            {
                using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
                db.Open();using var cmd=db.CreateCommand();
                cmd.CommandText="CREATE TRIGGER stop_scroll BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'scroll fixture'); END";
                cmd.ExecuteNonQuery();
                try
                {
                    await client.Write(frame);var reply=(await client.ReadUntil(1,398)).Body;
                    Check(reply[0]==0 && reply[1]==19 && Load().Items.SequenceEqual(initial.Items),"写库失败撤销词条与卷轴扣量");
                }
                finally { cmd.CommandText="DROP TRIGGER stop_scroll";cmd.ExecuteNonQuery(); }
            }
            int begin=client.Seen.Count;
            await client.Write(frame);
            Check((await client.ReadUntil(1,398)).Body[0]==1,$"上限装备 {pairs[i].Item1} 解封");
            var after=Load();
            var targetUpdate=(await client.ReadUntil(0,14)).Body;
            var notices=client.Seen.Skip(begin).Where(p=>p.Class==0 && p.Id==14).ToArray();
            Check(notices.Length==3 && notices[0].Body.AsSpan().StartsWith(InventoryPackets.UpdatedSlot(after,new(0,scroll,0))) &&
                notices[1].Body.AsSpan().StartsWith(InventoryPackets.UpdatedSlot(after,new(0,0,0))) &&
                targetUpdate.AsSpan().StartsWith(InventoryPackets.UpdatedSlot(after,new(0,weapon,0))),"卷轴、余额及目标更新");
            var opened=after.Items.Single(w=>w.Location=="main" && w.Slot==weapon);
            var original=initial.Items.Single(w=>w.Identity==opened.Identity);
            Check(opened.RandomOptions is {First.Index:>0} && opened==original with {RandomOptions=opened.RandomOptions} &&
                after.Money==initial.Money && after.Items.Where(w=>w.ItemId==pairs[i].Item2).Sum(w=>w.Count)==(i==0 ? 1 : 0),
                $"解封卷轴 {pairs[i].Item2} 精确扣一张");
            await Denied(weapon,scroll,19);
        }
        var finished=Load();await client.DisposeAsync();
        await using var relog=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await relog.Login(account.Login);await relog.Select();
        Check(relog.Seen.Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==0).Body.AsSpan().StartsWith(WorldPackets.Inventory(finished)),
            "选角同步已提交的四件装备与卷轴余量");
        await relog.DisposeAsync();
        using var runtime=new NativePvfRuntime(pvf);
        using var bound=runtime.Acquire();
        var duplicate=NativePvfFixture.ChangeAfter(source,limits,capTag,3,0);
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[limits]=duplicate});File.Move(next,pvf,true);
        bool rejected=false;
        try { using var candidate=runtime.Acquire(); }
        catch(InvalidDataException e) when(e.Message.Contains(limits,StringComparison.Ordinal) && e.Message.Contains("重复",StringComparison.Ordinal))
        { rejected=true; }
        Check(rejected && bound.Resources.ExpertJobs.UnsealLevel(0)==30 && bound.Resources.ExpertJobs.UnsealLevel(1)==50,
            "重复卷轴索引的候选 PVF 必须被拒，原快照仍可读取");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[limits]=lowerCap});File.Move(next,pvf,true);
        using var recovered=runtime.Acquire();
        Check(recovered.Resources.Generation>bound.Resources.Generation && recovered.Resources.ExpertJobs.UnsealLevel(0)==29
            && bound.Resources.ExpertJobs.UnsealLevel(0)==30,"重复索引修正后发布新快照，旧上限保持有效");
        Console.WriteLine("PASS CMD398 four native scroll limits, PVF reload and duplicate rejection, error order, rollback and retry, inventory notices and reselection");
    }

    private static void Check(bool ok,string message)
    {
        if(!ok) throw new InvalidDataException($"解封卷轴：{message}");
    }
}
