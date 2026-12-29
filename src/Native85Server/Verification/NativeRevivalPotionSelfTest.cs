using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Client=Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

namespace Native85Server.Verification;

internal static class NativeRevivalPotionSelfTest
{
    internal static async Task GrantAndUse(Client client,LocalStore store,LocalCharacter role,CharacterTemplate template,
        NativePvfArchive archive,int item,byte error)
    {
        var stock=store.PickupMonsterStackable(role.AccountId,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(item),1,0));
        if(stock.Error!=0) throw new InvalidDataException($"发放 {item} 失败 {stock.Error}");
        ushort slot=(ushort)stock.DestinationSlot;
        using var use=new PacketWriter();use.U16(slot);use.Byte(0);use.I32(1);use.I32(item);use.I32(0);
        await client.Send(44,use.ToArray());
        var answer=(await client.ReadUntil(1,44)).Body;
        if(!answer.AsSpan().StartsWith(StackableUsePackets.Result(new(slot,0,1,item,0),error)) ||
            store.LoadCharacter(role.AccountId,role.Id,template,archive).State.Items.Any(i=>i.ItemId==item)!=(error!=0))
            throw new InvalidDataException($"使用 {item} 应为 {error}，实际 {Convert.ToHexString(answer)}");
    }

    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const int potion=2600020;
        Directory.CreateDirectory(directory);
        string path=Path.Combine(directory,"blessing.pvf");
        string resource=NativeStackableUseCatalog.For(source).Get(potion).Resource;
        const int firstDoll=2600029,secondDoll=2600030;
        string dollResource=NativeStackableUseCatalog.For(source).Get(firstDoll).Resource;
        var replacements=new Dictionary<string,byte[]>{
            [resource]=NativePvfFixture.ChangeAfter(source,resource,"[cool time]",1,1000),
            [dollResource]=NativePvfFixture.ChangeAfter(source,dollResource,"[cool time]",1,7500)
        };
        NativePvfFixture.Write(source,path,replacements);
        using var archive=new NativePvfArchive(path);
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeSeconds()*1000);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database,clock);
        var account=store.Login("revival-potion",20,1);
        var template=CharacterTemplates.Load(archive)[0];
        Check(store.Create(account,"Blessing"u8.ToArray(),template)==0,"create owner");
        var role=store.Characters(account.Id).Single();
        Check(store.Create(account,"BlessSibling"u8.ToArray(),template)==0,"create sibling for selection");
        store.SetTutorialFlag(account.Id,role.Id,31);
        var leveling=store.TutorialLevelUp(account.Id,role.Id,template,archive,NativeTutorial.LevelUpMapIdFor(0));
        var town=NativeTownCatalog.For(archive).Towns[1];
        var cleared=leveling.State.ClearedQuests.ToArray();
        foreach(int quest in (town.JobPermissions.GetValueOrDefault(0) ?? town.Permission).CompletedQuests) cleared[quest]=1;
        cleared[101]=1;
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open();using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$id",role.Id);cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(
            leveling.State with {Village=1,Area=town.GateArea,Coins=2,PaidCoins=1,ClearedQuests=cleared}));
        Check(cmd.ExecuteNonQuery()==1,"stage Lorien gate");
        var stock=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
                NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(potion),6,0));
        Check(stock.Error==0,"give potion");
        var dolls=new Dictionary<int,ushort>();
        foreach (int id in new[]{firstDoll,secondDoll})
        {
            var given=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
                NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(id),4,0));
            Check(given.Error==0,"give APC doll");dolls.Add(id,checked((ushort)given.DestinationSlot));
        }
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log=new StringWriter();
        string live=Path.Combine(directory,"live.pvf");File.Copy(path,live);
        using var startup=new NativePvfArchive(live);
        await using var host=new ServerHost(startup,directory,log,clock);
        startup.Dispose();
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        await using var client=await Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login);await client.Select();
        ushort uid=BitConverter.ToUInt16(client.Seen.Last(p=>p.Class==0 && p.Id==2 && p.Body[0]==0).Body,3);
        async Task Barrier(){await client.Send(439,[]);await client.ReadUntil(1,439);}
        async Task Enter()
        {
            await client.Send(36,NativeTownDirectionWireSelfTest.Area(2,5));await Barrier();
            await client.Send(15,[]);await client.ReadUntil(0,27);
            await client.Send(16,[1,0,0,0,0]);await client.ReadUntil(0,29);
            await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
        }
        using var use=new PacketWriter();use.U16((ushort)stock.DestinationSlot);use.Byte(0);
        use.I32(1);use.I32(potion);use.I32(0);
        async Task Drink(int remaining)
        {
            var frame=client.Encode(44,use.ToArray());
            await client.Write(frame);
            Check((await client.ReadUntil(1,44)).Body[0]==1 && Load().Items.Single(i=>i.ItemId==potion).Count==remaining,
                "consume one potion");
            await client.Write(frame);
            Check((await client.ReadUntil(1,44)).Body.AsSpan().StartsWith(new byte[]{0,19}) &&
                Load().Items.Single(i=>i.ItemId==potion).Count==remaining,"replayed use cannot consume or renew");
        }
        async Task Die(params byte[] expected)
        {
            int start=client.Seen.Count;
            var deathFrame=client.Encode(40,[1,0,2,0]);
            await client.Write(deathFrame);await Barrier();
            var states=client.Seen.Skip(start).Where(p=>p.Class==0 && p.Id==32 && BitConverter.ToUInt16(p.Body)==uid)
                .Select(p=>p.Body[2]).ToArray();
            Check(states.SequenceEqual(expected),$"death states expected {string.Join(',',expected)}, got {string.Join(',',states)}");
            await client.Write(deathFrame);
            Check((await client.ReadUntil(1,40)).Body.AsSpan().StartsWith(new byte[]{0,18}),"replayed death is rejected");
        }
        async Task<byte[]> UseDoll(int id,byte error)
        {
            int Count()=>Load().Items.Where(i=>i.ItemId==id).Sum(i=>i.Count);
            int before=Count();using var body=new PacketWriter();
            body.U16(dolls[id]);body.Byte(0);body.I32(1);body.I32(id);body.I32(0);
            var frame=client.Encode(44,body.ToArray());await client.Write(frame);
            var reply=(await client.ReadUntil(1,44)).Body;
            var request=new NativeStackableUseRequest(dolls[id],0,1,id,0);
            Check(reply.AsSpan().StartsWith(StackableUsePackets.Result(request,error)) && Count()==before-(error==0 ? 1 : 0),
                $"doll {id}, expected error {error}, got {Convert.ToHexString(reply)}");
            return frame;
        }
        await Enter();
        cmd.CommandText="CREATE TRIGGER reject_doll BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'APC fixture'); END";
        cmd.ExecuteNonQuery();
        try {await UseDoll(firstDoll,1);}
        finally {cmd.CommandText="DROP TRIGGER reject_doll";cmd.ExecuteNonQuery();}
        var committed=await UseDoll(firstDoll,0);
        replacements[dollResource]=NativePvfFixture.ChangeAfter(source,dollResource,"[sub type]",1,0,replacements[dollResource]);
        string next=Path.Combine(directory,"no-subtype.pvf");
        NativePvfFixture.Write(source,next,replacements);File.Move(next,live,true);
        await UseDoll(firstDoll,7);await UseDoll(secondDoll,7);
        clock.Advance(6999);await UseDoll(secondDoll,7);
        clock.Advance(1);
        await client.Write(committed);
        Check((await client.ReadUntil(1,44)).Body.AsSpan().StartsWith(new byte[]{0,19}) &&
            Load().Items.Single(i=>i.ItemId==firstDoll).Count==3,"expired doll use cannot be replayed");
        await UseDoll(secondDoll,0);
        await Drink(5);
        clock.Advance(1199000);await UseDoll(secondDoll,0);await Die(0,2);
        await UseDoll(firstDoll,0);
        int consumed=client.Seen.Count;clock.Advance(11000);await Barrier();
        Check(Load().Coins==2 && Load().PaidCoins==1 && !client.Seen.Skip(consumed).Any(p=>p.Class==0 && p.Id is 24 or 228),
            "automatic revival spends no coin and cancels timeout and defeat");
        await Die(0);
        await client.Send(41,BitConverter.GetBytes(uid));
        Check((await client.ReadUntil(1,41)).Body[0]==1 && Load().Coins==1 && Load().PaidCoins==1,"later death uses regular coin");
        await Drink(4);
        clock.Advance(1199000);int renewed=client.Seen.Count;
        await Drink(3);clock.Advance(1000);await Barrier();
        Check(!client.Seen.Skip(renewed).Any(p=>p.Class==0 && p.Id==228),"old timer cannot end a newer blessing");
        clock.Advance(1199000);await client.ReadUntil(0,228);
        Check(client.Seen.Skip(renewed).Count(p=>p.Class==0 && p.Id==228)==1,"one expiration notice");
        await Die(0);await client.Send(41,BitConverter.GetBytes(uid));
        Check((await client.ReadUntil(1,41)).Body[0]==1 && Load().Coins==0,"at expiry ordinary death and payment");
        await Drink(2);await UseDoll(secondDoll,0);await client.Send(42,[]);await client.ReadUntil(0,24);await Barrier();
        await Enter();await UseDoll(secondDoll,0);await UseDoll(firstDoll,0);await Die(0);
        await client.Send(42,[]);await client.ReadUntil(0,24);await Barrier();
        await Enter();
        cmd.CommandText="CREATE TRIGGER reject_blessing BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'potion fixture'); END";
        cmd.ExecuteNonQuery();
        try
        {
            await client.Send(44,use.ToArray());Check((await client.ReadUntil(1,44)).Body[0]==0,"failed consumption rejected");
        }
        finally {cmd.CommandText="DROP TRIGGER reject_blessing";cmd.ExecuteNonQuery();}
        Check(Load().Items.Single(i=>i.ItemId==potion).Count==2,"failed save retains potion");
        await Die(0);
        await client.Send(42,[]);await client.ReadUntil(0,24);await Barrier();
        await Enter();await Drink(1);
        await client.Send(7,[]);Check((await client.ReadUntil(1,7)).Body[0]==1,"return to selection");
        await client.Select(1);int switched=client.Seen.Count;
        clock.Advance(1200000);await Barrier();
        Check(!client.Seen.Skip(switched).Any(p=>p.Class==0 && p.Id==228),"new character did not inherit the former timer");
        Console.WriteLine($"PASS revival potion 2600020: Lorien use, 0/2, paid fallback, replay, timer replacement, timeout, exit, rollback and character switch; PVF {archive.ContentHash}");
        using var published=new NativePvfArchive(live);
        Console.WriteLine($"PASS APC dolls: committed use, rollback, exact 7-second boundary, death/town release, pinned and refreshed subtype; PVF {published.ContentHash}");
    }
    private static void Check(bool ok,string detail)
    {
        if(!ok) throw new InvalidDataException("Revival potion: "+detail);
    }
}
