using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeGrowthContractSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        string pvf=Path.Combine(directory,"growth.pvf");
        var replacements=new Dictionary<string,byte[]>();
        var quest=NativeQuestCatalog.Load(source).Find(201)!;
        replacements[quest.Resource]=NativePvfFixture.AppendIntegerSection(source.Read(quest.Resource),
            NativePvfFixture.StringIndex(source,"[enemy reward item]"),1,1,1,0,3080,1,25,-1);
        const string independent="etc/independent_drop.etc";
        var entries=NativePvfFixture.AppendIntegerSection(source.Read(independent),NativePvfFixture.StringIndex(source,"[independent drop]"),
            0,1,0,500001,500001,500001,500001,500001,1,1,1,1,1,0,0,0,1);
        entries=NativePvfFixture.AppendIntegerSection(entries,NativePvfFixture.StringIndex(source,"[list]"),3313,100);
        entries=NativePvfFixture.AppendIntegerSection(entries,NativePvfFixture.StringIndex(source,"[/list]"));
        replacements[independent]=NativePvfFixture.AppendIntegerSection(entries,NativePvfFixture.StringIndex(source,"[/independent drop]"));
        NativePvfFixture.Write(source,pvf,replacements);
        using var runtime=new NativePvfRuntime(pvf);
        using var original=runtime.Acquire();
        var resources=original.Resources;
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        var store=new LocalStore(Path.Combine(directory,"native85.db"),clock);
        var account=store.Login("growth-contract",20,1);
        var template=resources.Templates[0];
        Check(store.Create(account,"GrowthBuyer"u8.ToArray(),template)==0 &&
            store.Create(account,"GrowthHunter"u8.ToArray(),template)==0,"create two characters");
        var roles=store.Characters(account.Id).OrderBy(c=>c.Slot).ToArray();
        var channel=ChannelCatalog.Enabled(source).Single(c=>c.ChannelId==11);
        var run=NativeNetworkRecoverySelfTest.CompletedLorien(source,clock);
        LoadedCharacter Load(NativePvfResources r)=>store.LoadCharacter(account.Id,roles[1].Id,template,r.Archive);
        NativeClearExperienceResult Clear(NativePvfResources r)=>NativeSoloClearPlan.ClearExperience(run,Load(r),channel,r,
            store.MonsterRewards,store.ClearRewardEvents,store.CharacterManage(account.Id,r.CharacterManage),1,0,0);
        var baseline=Clear(resources);
        var box=store.PickupMonsterStackable(account.Id,roles[0].Id,template,source,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(source).Get(690001347),1,0));
        Check(box.Error==0,"grant original three-day box");
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log=new StringWriter();using var startup=new NativePvfArchive(pvf);
        await using var host=new ServerHost(startup,directory,log,clock);
        startup.Dispose();
        await using(var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await client.Login(account.Login);await client.Select();
            byte[] request=BitConverter.GetBytes(checked((ushort)box.DestinationSlot));
            byte[] frame=client.Encode(160,request);
            using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString()))
            {
                db.Open();using var cmd=db.CreateCommand();
                cmd.CommandText="CREATE TRIGGER stop_growth BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'growth fixture'); END";
                cmd.ExecuteNonQuery();
                try
                {
                    await client.Write(frame);
                    Check((await client.ReadUntil(1,160)).Body[0]==0 &&
                        store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Count==0 &&
                        store.LoadCharacter(account.Id,roles[0].Id,template,source).State.Items.Single(i=>i.ItemId==690001347).Count==1,
                        "failed world save rolls back package and entitlement");
                }
                finally { cmd.CommandText="DROP TRIGGER stop_growth";cmd.ExecuteNonQuery(); }
            }
            await client.Write(frame);
            var reply=(await client.ReadUntil(1,160)).Body;
            Check(reply[0]==1,$"CMD160 box 690001347: {Convert.ToHexString(reply)}");
            Check(store.LoadCharacter(account.Id,roles[0].Id,template,source).State.Items.All(i=>i.ItemId!=690001347),
                "committed package consumption");
            var notice=new PacketReader(client.Seen.Last(p=>p.Class==0 && p.Id==66).Body);
            Check(notice.U16()==2 && notice.Byte()==79 && notice.I32()==3*86400,"three-day account benefit notice");
            await client.Send(160,request);
            Check((await client.ReadUntil(1,160)).Body[0]==0 && store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds())
                .Single(c=>c.Type==79).Seconds==3*86400,"spent box cannot renew the term");
        }
        await using var sibling=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await sibling.Login(account.Login);await sibling.Select(1);
        var selected=new PacketReader(sibling.Seen.Single(p=>p.Class==1 && p.Id==4).Body[17..]);
        Check(selected.Byte()==1 && selected.Byte()==79 && selected.I32()==3*86400,"sibling selection reads the account term");
        void VerifyClear(NativePvfResources r,int percent)
        {
            var result=Clear(r);
            uint bonus=baseline.BaseAfterDeathPenalty*(uint)percent/100;
            Check(bonus>0 && result.Components[15]==bonus && result.Total==baseline.Total+bonus,$"clear EXP at {percent}%");
        }
        VerifyClear(resources,20);
        const string path="etc/premiumlist_new.etc";
        var tokens=source.Tokens(path);
        int section=Enumerable.Range(0,tokens.Count-1).Single(i=>tokens[i].Text=="[type]" && tokens[i+1].Integer==79);
        int ValueAt(string tag)=>Enumerable.Range(section+2,tokens.Count-section-2).TakeWhile(i=>tokens[i].Text!="[type]").Single(i=>tokens[i].Text==tag)+1;
        var config=NativePvfFixture.ChangeToken(source,path,tokens[ValueAt("[bonus exp]")],40);
        NativePvfFixture.ChangeToken(source,path,tokens[ValueAt("[quest item drop rate]")],300,config);
        NativePvfFixture.ChangeToken(source,path,tokens[ValueAt("[independent drop rate]")],100,config);
        replacements[path]=config;
        string next=Path.Combine(directory,"revised.pvf");
        NativePvfFixture.Write(source,next,replacements);
        File.Move(next,pvf,true);
        using var changed=runtime.Acquire();
        VerifyClear(changed.Resources,40);VerifyClear(resources,20);
        var mob=new TutorialMonster(1,1,0,100,0,0,0);
        int QuestDrop(NativePvfResources r)
        {
            var owner=Load(r);
            owner=owner with {State=owner.State with {ActiveQuests=[new(0,201,1)]}};
            return NativeQuestMonsterRewards.Apply(owner,r,run.Scene,mob,new NativeItemFactory(17,2),clock.GetUtcNow().ToUnixTimeSeconds()).Updates.Count;
        }
        Check(QuestDrop(resources)==0 && QuestDrop(changed.Resources)==1,"quest materials: original 20/100 truncates, revised 300/100 applies");
        bool IndependentDrop(int seed,byte kind,int members)
        {
            var generator=NativeTutorialMonsterDropGenerator.CreateForTest(changed.Resources.Archive,1,new NativeItemFactory(17,(uint)seed));
            return generator.Generate(run.Scene,run.Current.MapId,mob with {Kind=kind},0,growthMembers:members).Any(i=>i.ItemId==3313);
        }
        Check(Enumerable.Range(1,16).Any(seed=>!IndependentDrop(seed,3,0) && IndependentDrop(seed,3,1)),
            "weighted independent boss drop uses the single-beneficiary PVF rate");
        Check(Enumerable.Range(1,8).All(seed=>IndependentDrop(seed,0,0)==IndependentDrop(seed,0,1)),
            "ordinary monsters retain the same independent roll");
        await sibling.DisposeAsync();
        var preHunt=Load(changed.Resources);
        var basic=changed.Resources.Economy.SoloMonsterExperience(changed.Resources.Dungeons.Get(1),run.Scene.Difficulty,mob,
            preHunt.Character.Level,store.MonsterRewards,store.WeekendFatigueEvent);
        int huntBonus=(basic.Total-basic.WeekendBonus)*40/100;
        var hunt=store.AwardSoloMonsterKill(account.Id,roles[1].Id,changed.Resources,run.Scene,mob,false);
        Check(huntBonus>0 && hunt.Award.Total==basic.Total+huntBonus && hunt.Award.PremiumBonus==huntBonus
            && Load(changed.Resources).State.Experience==hunt.Owner.State.Experience,"hunting premium credited");
        Check(System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(WorldPackets.Experience(hunt.Owner,hunt.Award).AsSpan(37))==huntBonus,
            "NOTI37 hunting bonus field");
        await VerifyQuestCompletion();
        await using var renewal=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await renewal.Login(account.Login);await renewal.Select(1);
        int days=3;
        foreach(var (id,extraDays) in new[]{(690001348,7),(690001349,15)})
        {
            var granted=store.PickupMonsterStackable(account.Id,roles[1].Id,template,source,
                NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(source).Get(id),1,0));
            Check(granted.Error==0,$"grant renewal box {id}");
            int before=renewal.Seen.Count;
            await renewal.Send(160,BitConverter.GetBytes(checked((ushort)granted.DestinationSlot)));
            Check((await renewal.ReadUntil(1,160)).Body[0]==1,$"open {extraDays}-day renewal");
            days+=extraDays;
            var term=new PacketReader(renewal.Seen.Skip(before).Single(p=>p.Class==0 && p.Id==66).Body);
            Check(term.U16()==2 && term.Byte()==79 && term.I32()==days*86400,"renewed notice reports total term");
        }
        clock.Advance(days*86400*1000L-1000);
        Check(Clear(changed.Resources).Components[15]>0 && store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Single().Seconds==1,
            "last second of renewed coverage");
        clock.Advance(1000);
        var ended=new PacketReader((await renewal.ReadUntil(0,66)).Body);
        Check(ended.U16()==2 && ended.Byte()==79 && ended.I32()==0 && Clear(changed.Resources).Components[15]==0 &&
            QuestDrop(changed.Resources)==0 && store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Count==0,
            "expiry restores ordinary experience");
        Console.WriteLine($"PASS growth contract: 3/7/15-day boxes, {days}-day account renewal, replay, sibling, quest/hunt/clear EXP, gated drops and expiry; PVF {changed.Resources.Archive.ContentHash}");

        async Task VerifyQuestCompletion()
        {
            var buyer=store.LoadCharacter(account.Id,roles[0].Id,template,source);
            var leveled=NativeExperience.Add(buyer,NativeCharacterInitialData.LevelExperience(source,14)-buyer.State.Experience,template,source);
            using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString()))
            {
                db.Open();using var tx=db.BeginTransaction();using var cmd=db.CreateCommand();cmd.Transaction=tx;
                cmd.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$document WHERE character_id=$id";
                cmd.Parameters.AddWithValue("$id",buyer.Character.Id);cmd.Parameters.AddWithValue("$level",leveled.Character.Level);
                cmd.Parameters.AddWithValue("$document",System.Text.Json.JsonSerializer.Serialize(leveled.State));
                Check(cmd.ExecuteNonQuery()==2,"prepare quest-level character");tx.Commit();
            }
            await using var connection=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
            await connection.Login(account.Login);await connection.Select();
            await connection.Send(31,[31,0,201,0]);Check((await connection.ReadUntil(1,31)).Body[0]==1,"accept quest 201");
            await connection.Send(33,[33,0,201,0]);await connection.ReadUntil(1,33);
            int ordinary=changed.Resources.QuestRewards.Calculate(quest,leveled.Character.Level).Experience;
            int extra=ordinary*40/100;
            int beforeFinish=connection.Seen.Count;
            await connection.Send(34,[34,0,201,0,255,255,1,0]);
            var receipt=new PacketReader((await connection.ReadUntil(1,34)).Body);
            Check(receipt.Byte()==1 && receipt.U16()==201,"turn in quest 201");
            _=receipt.Byte();
            Check(receipt.I32()==ordinary+extra,"quest receipt contains bonus-inclusive EXP");
            var noti=connection.Seen.Skip(beforeFinish).Single(p=>p.Class==0 && p.Id==37);
            var saved=store.LoadCharacter(account.Id,buyer.Character.Id,template,changed.Resources.Archive);
            Check(extra>0 && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(noti.Body.AsSpan(37))==extra
                && saved.State.Experience==leveled.State.Experience+ordinary+extra && saved.State.ClearedQuests[201]==1,
                "quest premium in saved EXP and NOTI37");
        }
    }

    private static void Check(bool condition,string context)
    {
        if (!condition) throw new InvalidDataException($"Growth contract: {context}");
    }
}
