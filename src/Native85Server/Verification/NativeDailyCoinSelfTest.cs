using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDailyCoinSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string machine="etc/pcroom.vm";
        var tokens=source.Tokens(machine);int start=NativePvfSections.FindUnique(tokens,machine,"[output]")+1;
        var data=source.Read(machine);
        int prize=Enumerable.Range(0,(tokens.Count-start)/4).Select(i=>start+4*i)
            .First(i=>tokens[i].Integer==1 && tokens[i+1].Integer>0);
        for(int i=start;i<tokens.Count && tokens[i].Type!=5;i+=4)
            NativePvfFixture.ChangeToken(source,machine,tokens[i+1],i==prize ? 1u : 0u,data);
        string live=Path.Combine(directory,"coins.pvf");
        NativePvfFixture.Write(source,live,new Dictionary<string,byte[]>{[machine]=data});
        using var archive=new NativePvfArchive(live);
        var day=new DateTimeOffset(2026,12,5,8,0,0,TimeSpan.FromHours(8));
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(day.ToUnixTimeMilliseconds());
        string database=Path.Combine(directory,"native85.db");var store=new LocalStore(database,clock);
        var account=store.Login("daily-coin",20,1);var template=CharacterTemplates.Load(archive)[0];
        Check(store.Create(account,"DailyCoin"u8.ToArray(),template)==0,"create");
        var role=store.Characters(account.Id).Single();store.SetTutorialFlag(account.Id,role.Id,31);
        var old=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var town=NativeTownCatalog.For(archive).Towns[1];var flags=old.ClearedQuests.ToArray();
        foreach(int q in (town.JobPermissions.GetValueOrDefault(0)??town.Permission).CompletedQuests) flags[q]=1;
        var stock=LocalStore.InsertNativeItems(old,[(tokens[NativePvfSections.FindUnique(tokens,machine,"[material]")+1].Integer,1)],NativeItemCatalog.For(archive));
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open();using var cmd=db.CreateCommand();cmd.Parameters.AddWithValue("$id",role.Id);
        cmd.CommandText="UPDATE character_world_state SET document=$s WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$s",System.Text.Json.JsonSerializer.Serialize(stock.State with {Village=1,Area=town.GateArea,ClearedQuests=flags,Coins=1,PaidCoins=1}));
        Check(cmd.ExecuteNonQuery()==1,"seed");
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,source).State;
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var host=new ServerHost(archive,directory,TextWriter.Null,clock);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        archive.Dispose();
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await client.Login(account.Login);await client.Select();
        async Task Barrier(){await client.Send(439,[]);await client.ReadUntil(1,439);}
        await Barrier();
        using var w=new PacketWriter();w.U32(1);w.U32(1);w.U16((ushort)stock.Changed.Single().Slot);
        await client.Send(215,w.ToArray());Check((await client.ReadUntil(1,215)).Body[0]==1 && Load().Coins==2,"vending coin credit");
        int mark=client.Seen.Count;
        var claim=client.Encode(207,[]);await client.Write(claim);await Barrier();
        var ack=client.Seen.Skip(mark).SingleOrDefault(p=>p.Class==1 && p.Id==207);
        Check(ack!=null && ack.Body.AsSpan().StartsWith(new byte[]{1,1}) && Load().Coins==3,
            $"daily ordinary coin after a vending event coin and a paid coin, reply {Convert.ToHexString(ack?.Body??[])}, total {Load().Coins}");
        Check(Load() is {OrdinaryCoins:1,EventCoins:1,PaidCoins:1},"distinct ordinary/event/paid subtotals");
        Check(client.Seen.Any(p=>p.Class==0 && p.Id==177 && p.Body.AsSpan().StartsWith(new byte[]{0,0,0,0,0})),"normal selection notice");
        Check(client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==14 && BitConverter.ToUInt16(p.Body,3)==1 && BitConverter.ToInt32(p.Body,9)==3),"slot 1 balance");
        await client.Write(claim);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,0}),"replayed claim");
        await client.Send(36,NativeTownDirectionWireSelfTest.Area(2,5));await Barrier();
        await client.Send(15,[]);await client.ReadUntil(0,27);await client.Send(16,[1,0,0,0,0]);await client.ReadUntil(0,29);
        await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
        ushort uid=BitConverter.ToUInt16(client.Seen.Last(p=>p.Class==0 && p.Id==2 && p.Body[0]==0).Body,3);
        for(int left=2;left>=0;left--)
        {
            await client.Send(40,[1,0,2,0]);await client.ReadUntil(0,32);await client.Send(41,BitConverter.GetBytes(uid));await Barrier();
            var saved=Load();Check(saved.Coins==left && saved.OrdinaryCoins==0 && saved.EventCoins==(left==2 ? 1 : 0) &&
                saved.PaidCoins==Math.Min(1,left),"revival coin source priority");
        }
        await client.Send(42,[]);await client.ReadUntil(0,24);
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select();await Barrier();
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,0}) && Load().Coins==0,"same-day login");
        cmd.CommandText="INSERT INTO dnf_event_log VALUES(1,4,0,1,0,1283,7),(2,13,0,1,0,12,18)";
        cmd.ExecuteNonQuery();
        cmd.CommandText="UPDATE characters SET level=28 WHERE id=$id; UPDATE character_world_state SET document=json_set(document,'$.Coins',4) WHERE character_id=$id";
        cmd.ExecuteNonQuery();
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select();await Barrier();
        clock.Advance(4*3600000L);await Barrier();
        var noon=Load();
        Check(!noon.DailyCoinClosed && noon.OrdinaryCoins==4,"level 28 recovery uses the high byte tier of seven");
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,0}) && Load().DailyCoinClosed,
            "claim always uses the first tier of three");
        cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Coins',0) WHERE character_id=$id";
        cmd.ExecuteNonQuery();
        cmd.CommandText="INSERT INTO native_account_contracts VALUES($account,0,9,$start,$end,0)";
        cmd.Parameters.AddWithValue("$account",account.Id);cmd.Parameters.AddWithValue("$start",day.ToUnixTimeSeconds());
        cmd.Parameters.AddWithValue("$end",day.AddDays(1).ToUnixTimeSeconds());cmd.ExecuteNonQuery();
        mark=client.Seen.Count;clock.Advance(6*3600000L);await Barrier();
        Check(client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==177 && p.Body.AsSpan().StartsWith(new byte[]{0,5,0,0,0})),"evening premium+event notice");
        const string premium="etc/premiumlist_new.etc";
        var rows=source.Tokens(premium);
        int row=Enumerable.Range(0,rows.Count-1).Single(i=>rows[i].Text=="[type]" && rows[i+1].Integer==9);
        int coin=Enumerable.Range(row,rows.Count-row).First(i=>rows[i].Text=="[coin]");
        string next=Path.Combine(directory,"premium-coins.pvf");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[machine]=data,
            [premium]=NativePvfFixture.ChangeToken(source,premium,rows[coin+1],4)});
        File.Move(next,live,true);
        await client.Write(claim);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,0}) && !Load().DailyCoinClosed,
            "an earlier window's consumed claim cannot take this grant");
        var retry=client.Encode(207,[]);
        cmd.CommandText="CREATE TRIGGER reject_coins BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'daily coins fixture'); END";
        cmd.ExecuteNonQuery();
        try
        {
            await client.Write(retry);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{0,1}) &&
                Load() is {Coins:0,DailyCoinClosed:false},"failed claim rolls back flag and balance");
        }
        finally {cmd.CommandText="DROP TRIGGER reject_coins";cmd.ExecuteNonQuery();}
        await client.Write(retry);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,7}) &&
            Load() is {OrdinaryCoins:7,DailyCoinClosed:true},"same-frame retry uses current PVF benefit");
        await client.Write(retry);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,0}) && Load().Coins==7,"single credit");
        cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Coins',0) WHERE character_id=$id";
        cmd.ExecuteNonQuery();
        clock.Advance(18*3600000L);await Barrier();
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,3}) && Load().Coins==3,
            "premium expiry leaves only event entitlement");
        using var published=new NativePvfArchive(live);
        Check(store.Create(account,"CoinSibling"u8.ToArray(),template)==0,"create sibling");
        var sibling=store.Characters(account.Id).Single(c=>c.Id!=role.Id);
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select((byte)sibling.Slot);await Barrier();
        await client.Write(retry);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,0}),"previous role claim");
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,3}) &&
            store.LoadCharacter(account.Id,sibling.Id,template,published).State is {OrdinaryCoins:3,DailyCoinClosed:true} &&
            Load() is {OrdinaryCoins:3,DailyCoinClosed:true},"independent sibling allowance");
        Console.WriteLine($"PASS event 4 tiers, event 13 hours, live type-9 coin bonus, expiry, cross-window replay and transaction retry; PVF {published.ContentHash}");
        published.Dispose();
        var revisions=new Dictionary<string,byte[]>{[machine]=data};
        var weekly=NativePvfFixture.ChangeToken(source,premium,rows[coin+1],4);
        weekly=NativePvfFixture.AppendIntegerSection(weekly,NativePvfFixture.StringIndex(source,"[type]"),9);
        revisions[premium]=NativePvfFixture.AppendIntegerSection(weekly,NativePvfFixture.EnsureString(source,revisions,"[apply date]"),1);
        NativePvfFixture.Write(source,next,revisions);
        File.Move(next,live,true);
        cmd.CommandText="UPDATE native_account_contracts SET end_utc=$extended WHERE account_id=$account AND realm=0 AND type=9";
        cmd.Parameters.AddWithValue("$extended",day.AddDays(4).ToUnixTimeSeconds());
        Check(cmd.ExecuteNonQuery()==1,"extend isolated contract for weekday check");
        clock.Advance(6*3600000L);await Barrier(); // Sunday 18:00, then offline until Monday noon.
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,0}),"Sunday excludes Monday's four bonus coins");
        await client.Send(7,[]);await client.ReadUntil(1,7);
        clock.Advance(18*3600000L);await client.Select((byte)sibling.Slot);await Barrier();
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,4}),"Monday noon selection enables four bonus coins");
        using var monday=new NativePvfArchive(live);
        Check(store.LoadCharacter(account.Id,sibling.Id,template,monday).State is {OrdinaryCoins:7,DailyCoinClosed:true} &&
            Load().OrdinaryCoins==3,"Monday bonus persisted only on the selected character");
        Console.WriteLine($"PASS weekday-limited premium: Sunday +0, Monday noon reselect +4, saved 7; PVF {monday.ContentHash}");
        clock.Advance(11*3600000L+60000L);await Barrier(); // Monday 23:01, after the evening refresh.
        var evening=store.LoadCharacter(account.Id,sibling.Id,template,monday).State;
        Check(evening.DailyCoinResetUtc==day.AddDays(2).AddHours(10).ToUnixTimeSeconds(),"Monday evening reset");
        cmd.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Coins',0) WHERE character_id=$sibling";
        cmd.Parameters.AddWithValue("$sibling",sibling.Id);Check(cmd.ExecuteNonQuery()==1,"seed spent balance after evening reset");
        await client.Send(7,[]);await client.ReadUntil(1,7);
        clock.Advance(3600000L);await client.Select((byte)sibling.Slot);await Barrier();
        var overnight=store.LoadCharacter(account.Id,sibling.Id,template,monday).State;
        Check(overnight.DailyCoinResetUtc==evening.DailyCoinResetUtc && overnight.DailyCoinClosed,
            $"00:01 selection after 23:01 logout should preserve evening reset {evening.DailyCoinResetUtc}, got {overnight.DailyCoinResetUtc}");
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,0}) &&
            store.LoadCharacter(account.Id,sibling.Id,template,monday).State.OrdinaryCoins==0,"no extra overnight grant");
        clock.Advance((23*60-1)*60000L);await Barrier(); // Tuesday 23:00 exactly.
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,3}),"regular Tuesday allowance");
        Check(cmd.ExecuteNonQuery()==1,"seed spent balance before boundary logout");
        await client.Send(7,[]);await client.ReadUntil(1,7);
        clock.Advance(3600000L);await client.Select((byte)sibling.Slot);await Barrier();
        await client.Send(207,[]);Check((await client.ReadUntil(1,207)).Body.AsSpan().StartsWith(new byte[]{1,3}) &&
            store.LoadCharacter(account.Id,sibling.Id,template,monday).State is {OrdinaryCoins:3,DailyCoinClosed:true},
            "previous logout at exactly 23:00 qualifies on midnight selection");
        Console.WriteLine("PASS event 13 offline selection: previous exit at 23:01 preserves closed claim, exactly 23:00 qualifies");
        Console.WriteLine("PASS daily ordinary coin, vending event coin, paid coin, three revivals and durable claim flag");
    }
    private static void Check(bool ok,string why){if(!ok)throw new InvalidDataException("Daily coin: "+why);}
}
