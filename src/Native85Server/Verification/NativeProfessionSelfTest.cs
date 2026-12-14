using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeProfessionSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string profession = "character/expertjob/alchemist.exj";
        const ushort quest = 2708;
        string path = Path.Combine(directory,"profession.pvf");
        byte[] rules = NativePvfFixture.ChangeAfter(source,profession,"[giveup cost]",1,33);
        rules = NativePvfFixture.ChangeAfter(source,profession,"[compound rate]",10,101,rules);
        var professionTokens=source.Tokens(profession);
        int rateStart=NativePvfSections.FindUnique(professionTokens,profession,"[compound rate]")+1;
        for(int i=rateStart;i<professionTokens.Count && professionTokens[i].Type!=5;i+=4)
        {
            NativePvfFixture.ChangeToken(source,profession,professionTokens[i+1],101,rules);
            NativePvfFixture.ChangeToken(source,profession,professionTokens[i+2],10,rules);
            NativePvfFixture.ChangeToken(source,profession,professionTokens[i+3],10,rules);
        }
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [profession] = rules });
        using var resources = new NativePvfResources(path,1);
        var archive = resources.Archive;
        var template = resources.Templates[11];
        string dbPath = Path.Combine(directory,"native85.db");
        var store = new LocalStore(dbPath); var account = store.Login("profession",20,1);
        if (store.Create(account,"Alchemist"u8.ToArray(),template)!=0) throw new InvalidDataException("fixture");
        var role=store.Characters(account.Id).Single();
        store.LoadCharacter(account.Id,role.Id,template,archive);
        store.SetTutorialFlag(account.Id,role.Id,31);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=dbPath}.ToString()))
        {
            db.Open(); using var cmd=db.CreateCommand(); cmd.CommandText="UPDATE characters SET level=20 WHERE id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id); cmd.ExecuteNonQuery();
        }
        var def = resources.Quests.Find(quest)!;
        for (int i=0;i<def.Conditions.Length;i+=2)
        {
            int item=def.Conditions[i]; var itemDef=NativeItemCatalog.For(archive).Get(item);
            if (store.PickupMonsterStackable(account.Id,role.Id,template,archive,
                new WorldItem("ground",0,item,def.Conditions[i+1],0,true,itemDef.StackLimit)).Error!=0) throw new InvalidDataException("材料夹具");
        }
        using var log=new StringWriter(); using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        string live=Path.Combine(directory,"live.pvf");File.Copy(path,live);
        using var startup=new NativePvfArchive(live);
        await using var host=new ServerHost(startup,directory,log);
        startup.Dispose();
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.First(c=>c.ChannelId==11),timeout.Token);
        await client.Login(account.Login); await client.Select();
        await client.Send(31,[31,0,unchecked((byte)quest),(byte)(quest>>8)]);
        if ((await client.ReadUntil(1,31)).Body[0]!=1) throw new InvalidDataException("无法接取副职业任务。"+log);
        await client.Send(33,[33,0,unchecked((byte)quest),(byte)(quest>>8),0]);
        if ((await client.ReadUntil(1,33)).Body[0]!=1) throw new InvalidDataException("副职业任务触发失败。");
        await client.Send(34,[34,0,unchecked((byte)quest),(byte)(quest>>8),255,255,1,0]);
        var reply=(await client.ReadUntil(1,34)).Body;
        if (reply[0]!=1) throw new InvalidDataException("就职失败。"+Convert.ToHexString(reply)+log);
        var active=store.LoadCharacter(account.Id,role.Id,template,archive);
        if (active.State.ExpertJobType!=2 || active.State.ClearedQuests[quest]!=1 ||
            !active.State.Skills.Any(s=>s.Id==193)) throw new InvalidDataException("副职业状态不一致。");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=dbPath }.ToString()))
        {
            db.Open(); using var grant=db.CreateCommand();
            grant.CommandText="INSERT INTO gm_manifest(m_id,level) VALUES($gm,1)";
            grant.Parameters.AddWithValue("$gm",account.Id); grant.ExecuteNonQuery();
        }
        using var startMode=new PacketWriter(); startMode.Ascii("//"+resources.GameMasterCommands.StartMode);
        await client.Send(176,startMode.ToArray()); await client.Send(439,[]); await client.ReadUntil(1,439);
        int beforeExpert=client.Seen.Count;
        using var grantExp=new PacketWriter(); grantExp.Ascii("//expert exp 5");
        await client.Send(176,grantExp.ToArray()); await client.Send(439,[]); await client.ReadUntil(1,439);
        var updated=store.LoadCharacter(account.Id,role.Id,template,archive);
        if(updated.State.ExpertJobExperience!=active.State.ExpertJobExperience+5 ||
            !client.Seen.Skip(beforeExpert).Any(p=>p.Class==0 && p.Id==2 && p.Body[0]==0))
            throw new InvalidDataException("GM expert exp must publish updated basic profession information immediately");
        int Give(int item,int quantity) => store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            new WorldItem("ground",0,item,quantity,0,true,NativeItemCatalog.For(archive).Get(item).StackLimit)).DestinationSlot;
        const int bookId=2600149;
        int bookSlot=Give(bookId,1);
        Give(2610001,4); Give(2610002,4);
        using var order=new PacketWriter(); order.I32(bookId); order.U16(2);
        await client.Send(238,order.ToArray());
        if ((await client.ReadUntil(1,238)).Body[1]!=22) throw new InvalidDataException("未学配方未拒绝。");
        using var learn=new PacketWriter(); learn.U16((ushort)bookSlot); learn.Byte(0); learn.I32(0); learn.I32(0); learn.I32(0);
        const ushort useItem = (ushort)CommandType.ENUM_CMDPACKET_USE_STACKABLE;
        await client.Send(useItem,learn.ToArray());
        if ((await client.ReadUntil(1,useItem)).Body[0]!=1) throw new InvalidDataException("学习图纸失败。"+log);
        byte[] batch=client.Encode(238,order.ToArray()); await client.Write(batch);
        var made=new PacketReader((await client.ReadUntil(1,238)).Body);
        if (made.Byte()!=1 || made.Byte()!=1 || made.I32()!=1110 || made.I32()!=1 || made.I32()!=2 || made.I32()!=0)
            throw new InvalidDataException("炼金批量制作失败。"+log);
        await client.Write(batch); await client.Send(439,[]); await client.ReadUntil(1,439);
        var crafted=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if (crafted.Items.Single(i=>i.ItemId==1110).Count!=2 || crafted.ExpertJobExperience<=0 ||
            crafted.Items.Any(i=>i.ItemId is 2610001 or 2610002 or bookId)) throw new InvalidDataException("制作归属或经验错误。");
        using var one=new PacketWriter();one.I32(bookId);one.U16(1);
        void StageExperience(int roleLevel,int starting,int? characterExperience=null)
        {
            var loaded=store.LoadCharacter(account.Id,role.Id,template,archive);
            var character=loaded.Character with {Level=(byte)roleLevel};
            int previous=resources.ExpertJobs.Level(roleLevel,2,starting);
            var grants=NativeCharacterSkillGrants.For(archive);
            var state=loaded.State with {ExpertJobExperience=starting,Experience=characterExperience ?? loaded.State.Experience,
                Skills=grants.ApplyGrants(character,loaded.State.Skills,[(193,previous)]),
                InactiveSkillTree=loaded.State.InactiveSkillTree! with {
                    Skills=grants.ApplyGrants(character,loaded.State.GetSkillTree(1).Skills,[(193,previous)])}};
            using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath}.ToString()))
            {
                db.Open();using var tx=db.BeginTransaction();using var cmd=db.CreateCommand();cmd.Transaction=tx;
                cmd.CommandText="UPDATE characters SET level=$level WHERE id=$id; UPDATE character_world_state SET document=$doc WHERE character_id=$id";
                cmd.Parameters.AddWithValue("$id",role.Id);cmd.Parameters.AddWithValue("$level",roleLevel);
                cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(state));
                if(cmd.ExecuteNonQuery()!=2) throw new InvalidDataException("stage profession boundary");tx.Commit();
            }
        }
        async Task VerifyExperience(int roleLevel,int starting,int expected,int skillLevel,params ushort[] notices)
        {
            StageExperience(roleLevel,starting);
            Give(2610001,2);Give(2610002,2);
            int start=client.Seen.Count;
            await client.Send(238,one.ToArray());
            if((await client.ReadUntil(1,238)).Body[0]!=1) throw new InvalidDataException("boundary craft failed");
            var saved=store.LoadCharacter(account.Id,role.Id,template,archive);
            var sent=client.Seen.Skip(start).Where(p=>p.Class==0 && p.Id is 2 or 19 or 21).ToArray();
            if(saved.State.ExpertJobExperience!=expected || !sent.Select(p=>p.Id).SequenceEqual(notices) ||
                Enumerable.Range(0,2).Any(t=>saved.State.GetSkillTree(t).Skills.Single(s=>s.Id==193).Level!=skillLevel))
                throw new InvalidDataException($"副职业经验 {starting}，角色 {roleLevel} 级，应保存 {expected}，实际 {saved.State.ExpertJobExperience}，通知 {string.Join(',',sent.Select(p=>p.Id))}");
            if(notices.Contains((ushort)19) && (!sent.Single(p=>p.Id==19).Body.AsSpan().StartsWith(WorldPackets.Skills(saved,resources.Skills)) ||
                !sent.Single(p=>p.Id==21).Body.AsSpan().StartsWith(QuestPackets.AcceptableList(saved,resources.Quests))))
                throw new InvalidDataException("职业升级的技能和任务通知与存档不符");
        }
        await VerifyExperience(20,448,449,2,2);
        await VerifyExperience(20,449,449,2);
        await VerifyExperience(20,439,449,2,2,19,21);
        await VerifyExperience(30,448,458,3,2,19,21);
        await VerifyExperience(85,2563,2564,11,2);
        await VerifyExperience(85,2564,2564,11);
        const string gates="character/expertjob.etc";
        var levels=source.Tokens(gates);
        int gate=NativePvfSections.FindUnique(levels,gates,"[expertjob level limit]")+1;
        while (levels[gate].Type!=5 && levels[gate].Integer!=3) gate+=2;
        if(levels[gate].Type==5) throw new InvalidDataException("missing level-three PVF gate");
        string next=Path.Combine(directory,"earlier.pvf");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[profession]=rules,
            [gates]=NativePvfFixture.ChangeToken(source,gates,levels[gate+1],20)});
        File.Move(next,live,true);
        await client.Send(439,[]);await client.ReadUntil(1,439);
        await VerifyExperience(20,448,458,3,2,19,21);
        await client.DisposeAsync();
        await using var relog=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.Single(c=>c.ChannelId==11),timeout.Token);
        await relog.Login(account.Login);await relog.Select();
        using var published=new NativePvfArchive(live);
        var reselected=store.LoadCharacter(account.Id,role.Id,template,published);
        if(reselected.State.ExpertJobExperience!=458 || !relog.Seen.Last(p=>p.Class==0 && p.Id==19).Body.AsSpan()
            .StartsWith(WorldPackets.Skills(reselected,NativeSkillCatalog.For(published)))) throw new InvalidDataException("reselected profession skills");
        Console.WriteLine($"PASS revised PVF moves the level-three gate to character level 20, both trees persist; PVF {published.ContentHash}");
        Console.WriteLine("PASS profession craft: character-level gate, dual-tree promotion, maximum proficiency and native notification order");
        await relog.DisposeAsync();
        StageExperience(39,899,NativeCharacterInitialData.LevelExperience(published,40)-1);
        int bookSlotForLevel=Give(10000616,1);
        await using var levelClient=await NativeNetworkRecoverySelfTest.Client.Connect(host,resources.Channels.Single(c=>c.ChannelId==11),timeout.Token);
        await levelClient.Login(account.Login);await levelClient.Select();
        int startLevel=levelClient.Seen.Count;
        await levelClient.Send(30,BitConverter.GetBytes((ushort)bookSlotForLevel));
        if((await levelClient.ReadUntil(1,30)).Body[0]!=1) throw new InvalidDataException("use level-gate EXP book");
        var advanced=store.LoadCharacter(account.Id,role.Id,template,published);
        if(advanced.Character.Level!=40 || advanced.State.ExpertJobExperience!=899 ||
            Enumerable.Range(0,2).Any(i=>advanced.State.GetSkillTree(i).Skills.Single(s=>s.Id==193).Level!=5) ||
            !levelClient.Seen.Skip(startLevel).Any(p=>p.Class==0 && p.Id==19 && p.Body.AsSpan().StartsWith(WorldPackets.Skills(advanced,resources.Skills))))
            throw new InvalidDataException("角色升至 40 级时，已卡在 899 熟练度的炼金师未获得两树 5 级技能与通知。");
        int money=store.PickupMonsterGold(account.Id,role.Id,template,archive,50).Loaded.State.Money;
        await levelClient.Send(239,[]); var giveup=new PacketReader((await levelClient.ReadUntil(1,239)).Body);
        if (giveup.Byte()!=1 || giveup.I32()!=money-33 || giveup.Byte()!=1) throw new InvalidDataException("放弃副职业费用不符。");
        var after=store.LoadCharacter(account.Id,role.Id,template,archive);
        if (after.State.ExpertJobType!=0 || after.State.ClearedQuests[quest]!=0 ||
            after.State.Skills.Any(s=>s.Id==193)) throw new InvalidDataException("放弃后的技能或任务未恢复。");
        Console.WriteLine("PASS profession quest, materials, skill grants, PVF giveup cost, restored completion and skill removal");
    }
}
