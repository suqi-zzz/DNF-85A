using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Microsoft.Data.Sqlite;

namespace Native85Server.Verification;

internal static class NativeBoosterSelfTest
{
    internal static async Task Run(NativePvfArchive original, string directory)
    {
        const int box = 1260;
        string path = Path.Combine(directory, "booster.pvf");
        NativePvfFixture.Write(original,path,new Dictionary<string,byte[]>());
        var catalog = NativeItemCatalog.For(original);
        var definition = catalog.Get(box);
        var template = CharacterTemplates.Load(original)[11];
        var store = new LocalStore(Path.Combine(directory,"native85.db"));
        var account = store.Login("booster",20,0);
        if (store.Create(account,"BoxOwner"u8.ToArray(),template) != 0) throw new InvalidDataException("Booster owner");
        var role = store.Characters(account.Id).Single();
        var added = store.PickupMonsterStackable(account.Id, role.Id, template, original,
            new WorldItem("ground",0,box,3,0,true,definition.StackLimit));
        if (added.Error != 0) throw new InvalidDataException("Booster fixture");
        int starting = added.Loaded.State.Items.Where(i => i.ItemId == 3313).Sum(i => i.Count);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        using var fixture = new NativePvfArchive(path);
        await using var host = new ServerHost(fixture, directory, log);
        fixture.Dispose();
        var channel = ChannelCatalog.Enabled(original).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        var petBox=catalog.Get(2660836);
        var issued=store.PickupMonsterStackable(account.Id,role.Id,template,original,
            NativeItemFactory.Standalone.CreateDefault(petBox,1,0));
        Check(issued.Error==0,"random pet box inserted");
        var petFrame=client.Encode(160,BitConverter.GetBytes(issued.DestinationSlot));
        await client.Write(petFrame);
        var eggReply=new PacketReader((await client.ReadUntil(1,160)).Body);
        Check(eggReply.Byte()==1 && eggReply.U16()==issued.DestinationSlot && eggReply.I32()==0 && eggReply.U16()==1,
            "pet box opens with empty pet slots");
        int eggItem=eggReply.I32();
        await client.Write(petFrame); await client.Send(439,[]); await client.ReadUntil(1,439);
        var afterEgg=store.LoadCharacter(account.Id,role.Id,template,original).State;
        Check(afterEgg.Items.Single(i=>i.Location=="creature") is {Creature.Egg:true,AdditionalInfo:>0} egg &&
            egg.ItemId==eggItem && !afterEgg.Items.Any(i=>i.ItemId==petBox.Id) &&
            client.Seen.Any(p=>p.Class==0 && p.Id==14 && p.Body[0]==7 && BitConverter.ToInt32(p.Body,5)==eggItem),
            "pet egg persists once with its creature ID and inventory delta");
        Console.WriteLine("PASS creature booster 2660836 persists a single egg with the correct slot update");
        await VerifyLetheBox(original,directory);
        var dolls = new List<int>();
        foreach (int quest in new[]{8317,8318})
        {
            var reward = NativeQuestCatalog.Load(original).Find(quest)!.RewardItems
                .Select(r => catalog.Get(r.ItemId)).Single(i => i.StackableType=="[booster]");
            byte low = (byte)quest, high = (byte)(quest >> 8);
            await client.Send(31,[31,0,low,high]);
            if ((await client.ReadUntil(1,31)).Body[0]!=1) throw new InvalidDataException("活动任务未接取。");
            await client.Send(33,[33,0,low,high,0]);
            if ((await client.ReadUntil(1,33)).Body[0]!=1) throw new InvalidDataException("活动任务对话未完成。");
            await client.Send(34,[34,0,low,high,255,255,1,0]);
            if ((await client.ReadUntil(1,34)).Body[0]!=1) throw new InvalidDataException("活动任务未发奖。");
            int slot = store.LoadCharacter(account.Id,role.Id,template,original).State.Items
                .Single(i=>i.Location=="main" && i.ItemId==reward.Id).Slot;
            var bag = NativeBooster.Read(original,reward);
            await client.Send(160,BitConverter.GetBytes(checked((ushort)slot)));
            var answer=(await client.ReadUntil(1,160)).Body;
            var read=new PacketReader(answer);
            if(read.Byte()!=1) throw new InvalidDataException($"任务 {quest} 礼包 {reward.Id} 被拒 {Convert.ToHexString(answer)} {log}");
            if(read.U16()!=slot || read.I32()!=0 || read.U16()!=1)
                throw new InvalidDataException("活动礼包回执的格号、剩余数或奖励数不符。");
            int doll=read.I32(), count=read.I32();
            dolls.Add(doll);
            var saved=store.LoadCharacter(account.Id,role.Id,template,original).State;
            if(!bag.Pools.SelectMany(p=>p.Rewards).Any(r=>r.Item.ItemId==doll && r.Item.Count==count) ||
                saved.Items.Any(i=>i.ItemId==reward.Id) || saved.Items.Where(i=>i.ItemId==doll).Sum(i=>i.Count) != count)
                throw new InvalidDataException("活动礼包未按 PVF 奖池入账。");
            Console.WriteLine($"PASS quest {quest} box {reward.Id} consumed, reward {doll} x{count} persisted");
        }
        async Task Open(int remaining, int reward)
        {
            var frame = client.Encode(160, BitConverter.GetBytes(added.DestinationSlot));
            await client.Write(frame);
            var r = new PacketReader((await client.ReadUntil(1,160)).Body);
            if (r.Byte() != 1 || r.U16() != added.DestinationSlot || r.I32() != remaining || r.U16() != 1 ||
                r.I32() != 3313 || r.I32() != reward) throw new InvalidDataException("Booster reward receipt " + log);
            await client.Write(frame);
            await client.Send(13, []); await client.ReadUntil(1,13);
        }
        await Open(2,5);
        string replacement = Path.Combine(directory,"next.pvf");
        var bytes = NativePvfFixture.ChangeAfter(original,definition.Resource,"[etc]",4,7);
        NativePvfFixture.Write(original,replacement,new Dictionary<string,byte[]> { [definition.Resource] = bytes });
        File.Move(replacement,path,true);
        await Open(1,7);
        var state = store.LoadCharacter(account.Id,role.Id,template,original).State;
        if (state.Items.Single(i => i.ItemId == box).Count != 1 || state.Items.Where(i => i.ItemId == 3313).Sum(i => i.Count) != starting + 12)
            throw new InvalidDataException("Booster ownership after replay");
        Console.WriteLine("PASS ordinary booster, field order, PVF replacement, source decrement, reward ownership and replay");
        await client.Send(15,[]); await client.ReadUntil(0,27);
        using (var selectDungeon = new PacketWriter())
        {
            selectDungeon.U16(checked((ushort)NativeTutorial.DungeonIdFor(role.Job)));
            selectDungeon.Byte(0); selectDungeon.Byte(0); selectDungeon.Byte(0);
            await client.Send(16, selectDungeon.ToArray());
        }
        await client.ReadUntil(0,29);
        await client.Send(37,new byte[8]); await client.ReadUntil(0,30);
        foreach (int dollId in dolls)
        {
            var doll = state.Items.Single(i => i.ItemId==dollId && i.Location=="main");
            using var use = new PacketWriter();
            use.U16((ushort)doll.Slot); use.Byte(0); use.I32(1); use.I32(dollId); use.I32(0);
            long start=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            await client.Send(44,use.ToArray());
            var ack = new PacketReader((await client.ReadUntil(1,44)).Body);
            if (ack.Byte()!=1 || ack.U16()!=doll.Slot || ack.Byte()!=0 || ack.I32()!=1 || ack.I32()!=dollId)
                throw new InvalidDataException("召唤人偶使用回执字段不符。");
            state=store.LoadCharacter(account.Id,role.Id,template,original).State;
            long duration=NativeStackableUseCatalog.For(original).Get(dollId).CoolTimeMilliseconds/1000;
            long expires=state.CoolTimeItems.Single(c=>c.ItemId==dollId).ExpireUtcSecond;
            if (state.Items.Any(i=>i.ItemId==dollId) || expires<start+duration || expires>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+duration)
                throw new InvalidDataException("召唤人偶扣量或冷却时间有误。");
            Console.WriteLine($"PASS solo dungeon item {dollId}: CMD44 reply, inventory consumption and {duration}s cooldown saved");
        }
        await VerifyContractBoosters(original, host, store, channel, directory, timeout.Token);
        await VerifyEquipmentSets(original, host, store, channel, directory, timeout.Token);
    }

    private static async Task VerifyLetheBox(NativePvfArchive archive,string directory)
    {
        const int box=10086522;
        string root=Path.Combine(directory,"lethe");
        Directory.CreateDirectory(root);
        string pvf=Path.Combine(root,"lethe.pvf");
        var baseCera=NativeCeraCatalog.For(archive);
        var confirmOffer=baseCera.Goods.Values.First(g=>g.Group==2 && g.Sticker!=99 && g.Featured==0
            && !g.GiftOnly && !baseCera.BuyLimits.ContainsKey(g.GoodsNo));
        var sourceTokens=archive.Tokens(confirmOffer.Source);
        int itemToken=Enumerable.Range(0,sourceTokens.Count-1).Single(i=>sourceTokens[i].Type==2
            && sourceTokens[i].Integer==(int)confirmOffer.GoodsNo && sourceTokens[i+1].Type==2
            && sourceTokens[i+1].Integer==confirmOffer.ItemId)+1;
        var replacements=new Dictionary<string,byte[]> {
            [confirmOffer.Source]=NativePvfFixture.ChangeToken(archive,confirmOffer.Source,sourceTokens[itemToken],195)
        };
        NativePvfFixture.Write(archive,pvf,replacements);
        using var workingArchive=new NativePvfArchive(pvf);
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        string database=Path.Combine(root,"native85.db");
        var template=CharacterTemplates.Load(workingArchive)[11];
        var store=new LocalStore(database,clock);
        var account=store.Login("lethe-box",20,1);
        Check(store.Create(account,"LetheUser"u8.ToArray(),template)==0,"遗忘礼包建角");
        var role=store.Characters(account.Id).Single();
        var started=store.LoadCharacter(account.Id,role.Id,template,workingArchive);
        var skillCatalog=NativeSkillCatalog.For(workingArchive);
        var first=NativeCharacterSkillGrants.For(workingArchive).InitialDungeonTree(
            started with {Character=started.Character with {Level=55}},template);
        var second=first;
        byte skillId=19;
        var firstSkills=first.Skills.Where(s=>s.Id!=skillId).Append(new WorldSkill(199,skillId,1)).OrderBy(s=>s.Slot).ToArray();
        var secondSkills=second.Skills.Where(s=>s.Id!=skillId).Append(new WorldSkill(199,skillId,1)).OrderBy(s=>s.Slot).ToArray();
        var initialState=started.State with
        {
            Skills=firstSkills,Sp=first.Sp,Sfp=first.Sfp,SkillTreeIndex=0,
            InactiveSkillTree=new(secondSkills,second.Sp,second.Sfp)
        };
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var tx=db.BeginTransaction();using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="UPDATE characters SET level=55,grow_type=19 WHERE id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);cmd.ExecuteNonQuery();
            cmd.Parameters.Clear();cmd.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);cmd.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(initialState));
            Check(cmd.ExecuteNonQuery()==1,"保存遗忘技能夹具");tx.Commit();
        }
        var definition=NativeItemCatalog.For(archive).Get(box);
        var stock=store.PickupMonsterStackable(account.Id,role.Id,template,workingArchive,
            NativeItemFactory.Standalone.CreateDefault(definition,1,0));
        Check(stock.Error==0,"发放遗忘礼包");
        using var log=new StringWriter();
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var host=new ServerHost(workingArchive,root,log,clock);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,
            ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11),deadline.Token);
        await client.Login(account.Login);await client.Select();
        var baseline=store.LoadCharacter(account.Id,role.Id,template,workingArchive).State;
        int begin=client.Seen.Count;
        await client.Send(160,BitConverter.GetBytes(checked((ushort)stock.DestinationSlot)));
        var letheReply=(await client.ReadUntil(1,160)).Body;
        var reply=new PacketReader(letheReply);
        Check(reply.Byte()==1 && reply.U16()==stock.DestinationSlot,"开遗忘礼包");
        Check(reply.I32()==0,"遗忘礼包来源数量");
        int outputs=reply.U16();var rewards=new Dictionary<int,int>();
        for(int i=0;i<outputs;i++) { int id=reply.I32(); int count=reply.I32(); rewards[id]=count; }
        Check(rewards.GetValueOrDefault(917)==1,$"礼包内遗忘契约：{Convert.ToHexString(letheReply)}; outputs={outputs}; {string.Join(',',rewards.Select(kv=>$"{kv.Key}x{kv.Value}"))}; pools={NativeBooster.Read(archive,definition).Pools.Count}");
        var active=store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds());
        Check(active.Any(c=>c.Type==33),"期限权益入账");
        var original=store.LoadCharacter(account.Id,role.Id,template,workingArchive).State;
        Check(original.OneDayLetheState==1 && original.OneDayLetheSecondState==1
            && original.OneDayLetheBackup?.Skills.SequenceEqual(baseline.Skills)==true
            && original.OneDayLetheSecondBackup?.Skills.SequenceEqual(baseline.InactiveSkillTree!.Skills)==true,
            $"两棵技能树原始备份及遗忘状态持久化 flags={original.OneDayLetheState}/{original.OneDayLetheSecondState} " +
            $"backup0={original.OneDayLetheBackup?.Skills.Length}:{original.OneDayLetheBackup?.Skills.FirstOrDefault(s=>s.Id==19)} " +
            $"expected={baseline.Skills.Length}:{baseline.Skills.FirstOrDefault(s=>s.Id==19)} " +
            $"backup1={original.OneDayLetheSecondBackup?.Skills.Length}:{original.OneDayLetheSecondBackup?.Skills.FirstOrDefault(s=>s.Id==19)} " +
            $"expected1={baseline.InactiveSkillTree?.Skills.Length}:{baseline.InactiveSkillTree?.Skills.FirstOrDefault(s=>s.Id==19)}");
        var advance=NativeExperience.Add(store.LoadCharacter(account.Id,role.Id,template,workingArchive),
            NativeCharacterInitialData.LevelExperience(workingArchive,56),template,workingArchive);
        int earnedSp=NativeCharacterInitialData.SpAtLevelUp(workingArchive,56);
        Check(advance.Character.Level==56 && advance.State.OneDayLetheBackup?.Sp==original.OneDayLetheBackup!.Sp+earnedSp
            && advance.State.OneDayLetheSecondBackup?.Sp==original.OneDayLetheSecondBackup!.Sp+earnedSp
            && advance.State.OneDayLetheBackup.Sfp==original.OneDayLetheBackup.Sfp+1
            && advance.State.OneDayLetheSecondBackup.Sfp==original.OneDayLetheSecondBackup.Sfp+1,
            "遗忘期间升级点数同步增加到两棵备份树");
        Check(client.Seen.Skip(begin).Count(p=>p.Class==0 && p.Id==180)==2,"两棵技能树重置入口通知");
        var expires=active.Single(c=>c.Type==33).Seconds;
        int resetStart=client.Seen.Count;
        await client.Send(210,[1]);
        var resetSkillInfo=await client.ReadUntil(0,19);
        Check((await client.ReadUntil(1,210)).Body[0]==1,"CMD210重置确认");
        var reset=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var expected=NativeCharacterSkillGrants.For(workingArchive).InitialDungeonTree(
            store.LoadCharacter(account.Id,role.Id,template,workingArchive),template);
        Check(reset.Skills.SequenceEqual(expected.Skills) && reset.Sp==expected.Sp && reset.OneDayLetheBackup?.Skills.SequenceEqual(baseline.Skills)==true
            && resetSkillInfo.Body.AsSpan().StartsWith(WorldPackets.Skills(store.LoadCharacter(account.Id,role.Id,template,workingArchive),skillCatalog)),
            "CMD210按本职业PVF技能树重置，保留两树原始备份");
        await client.Send(260,[0]);
        Check((await client.ReadUntil(1,260)).Body.AsSpan(0,2).SequenceEqual(new byte[]{1,1}),"切换至第二技能树");
        await client.Send(210,[1]);
        var secondResetSkills=await client.ReadUntil(0,19);
        Check((await client.ReadUntil(1,210)).Body[0]==1
            && store.LoadCharacter(account.Id,role.Id,template,archive).State.SkillTreeIndex==1
            && secondResetSkills.Body.AsSpan().StartsWith(WorldPackets.Skills(store.LoadCharacter(account.Id,role.Id,template,workingArchive),skillCatalog)),
            "CMD210可独立重置第二技能树");
        clock.Advance(expires*1000L);
        await client.Send(439,[]);
        await client.ReadUntil(1,439);
        var expiredOwner=store.LoadCharacter(account.Id,role.Id,template,workingArchive);
        var restored=expiredOwner.State;
        var granted=NativeCharacterSkillGrants.For(workingArchive).InitialDungeonTree(expiredOwner,template);
        bool RestoredSkills(int tree) // BackToPre keeps the seeded slots (including 199) and adds the missing skills for grow_type=19.
        {
            var originalSlots=baseline.GetSkillTree(tree).Skills;
            var actual=restored.GetSkillTree(tree).Skills;
            var given=granted.Skills.Where(g=>!originalSlots.Any(s=>s.Id==g.Id)).ToDictionary(s=>s.Id,s=>s.Level);
            var added=actual.Where(s=>given.ContainsKey(s.Id)).ToArray();
            return actual.Where(s=>!given.ContainsKey(s.Id)).SequenceEqual(originalSlots)
                && added.Length==given.Count && added.Select(s=>s.Id).Distinct().Count()==given.Count
                && added.All(s=>s.Level==given[s.Id]);
        }
        Check(restored.SkillTreeIndex==1 && RestoredSkills(1) && restored.Sp==baseline.GetSkillTree(1).Sp && restored.Sfp==baseline.GetSkillTree(1).Sfp
            && restored.InactiveSkillTree!=null && RestoredSkills(0)
            && restored.InactiveSkillTree.Sp==baseline.GetSkillTree(0).Sp
            && restored.InactiveSkillTree.Sfp==baseline.GetSkillTree(0).Sfp
            && restored.OneDayLetheBackup==null && restored.OneDayLetheSecondBackup==null
            && restored.OneDayLetheState==byte.MaxValue && restored.OneDayLetheSecondState==byte.MaxValue,
            "到期按两树备份恢复并清除Lethe状态");
        Check(!store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Any(c=>c.Type==33),
            "遗忘契约到期停止生效");
        await VerifyLetheConfirmation(store,Path.Combine(root,"native85.db"),host,workingArchive,template,confirmOffer,clock,log,deadline.Token);
        workingArchive.Dispose();
        await VerifyLetheRepricing(store,database,host,archive,pvf,replacements,template,clock,deadline.Token);
        Console.WriteLine($"PASS PVF Lethe package {box}: type33 duration={expires}s, both-tree backups, CMD210 reset, expiry restoration and confirm-ticket flow");
    }

    private static async Task VerifyLetheConfirmation(LocalStore store,string database,ServerHost host,NativePvfArchive archive,
        CharacterTemplate template,NativeCeraGoods offer,NativeNetworkRecoverySelfTest.ManualTime clock,StringWriter log,
        CancellationToken token)
    {
        var account=store.Login("lethe-confirm-ticket",20,1);
        Check(store.Create(account,"LetheConfirm"u8.ToArray(),template)==0,"确认券建角");
        var role=store.Characters(account.Id).Single();
        store.CreditCeraWallet(account.Id,new(Math.Max(offer.Cera,1)),"lethe-ticket-fund","isolated confirm-ticket test");
        var initial=store.LoadCharacter(account.Id,role.Id,template,archive);
        var main=NativeCharacterSkillGrants.For(archive).InitialDungeonTree(initial,template);
        var pending=initial.State with
        {
            Skills=main.Skills,Sp=main.Sp,Money=offer.Gold,SkillTreeIndex=0,InactiveSkillTree=main
        };
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var command=db.CreateCommand();
            command.CommandText="UPDATE character_world_state SET document=$document WHERE character_id=$id";
            command.Parameters.AddWithValue("$document",System.Text.Json.JsonSerializer.Serialize(pending));
            command.Parameters.AddWithValue("$id",role.Id);Check(command.ExecuteNonQuery()==1,"保存确认券技能夹具");
        }
        var grant=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(10086522),1,0));
        Check(grant.Error==0,"确认券账号发放遗忘礼包");
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,
            ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11),token);
        await client.Login(account.Login);await client.Select();
        await client.Send(160,BitConverter.GetBytes(checked((ushort)grant.DestinationSlot)));
        var booster=new PacketReader((await client.ReadUntil(1,160)).Body);
        Check(booster.Byte()==1,"确认券账号开遗忘礼包");
        var grantState=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(grantState.OneDayLetheState==1 && store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Any(c=>c.Type==33),
            "确认券测试契约生效");
        using var cart=new PacketWriter();
        cart.U16(0);cart.Byte(0);cart.Byte(1);cart.Byte(0);cart.Byte(0);
        cart.U32(offer.GoodsNo);cart.Byte(0);cart.Byte(0);
        int beforeConfirm=client.Seen.Count;
        await client.Send(64,cart.ToArray());
        var confirmReply=(await client.ReadUntil(1,64)).Body;
        Check(confirmReply[0]==1,$"按当前PVF上架条目购买技能确认券 reply={Convert.ToHexString(confirmReply)} log={log}");
        var confirmed=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(!store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Any(c=>c.Type==33)
            && confirmed.OneDayLetheBackup==null && confirmed.OneDayLetheSecondBackup==null
            && confirmed.OneDayLetheState==byte.MaxValue && confirmed.OneDayLetheSecondState==byte.MaxValue
            && confirmed.InactiveSkillTree?.Skills.SequenceEqual(pending.InactiveSkillTree!.Skills)==true,
            "确认券提交当前树并恢复另一棵未确认的原始树");
        Check(client.Seen.Any(p=>p.Class==0 && p.Id==66 && p.Body.Length>=7 && p.Body[2]==33
            && System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(p.Body.AsSpan(3))==0),
            $"确认券结束契约并按权益去除自动技能等级 contracts={store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Count} " +
            $"flags={confirmed.OneDayLetheState}/{confirmed.OneDayLetheSecondState} backups={confirmed.OneDayLetheBackup!=null}/{confirmed.OneDayLetheSecondBackup!=null} " +
            $"notices={string.Join(';',client.Seen.Where(p=>p.Class==0 && p.Id==66).Select(p=>Convert.ToHexString(p.Body)))}");
        Check(!client.Seen.Skip(beforeConfirm).Any(p=>p.Class==0 && p.Id==180),
            "购买确认券结束遗忘契约后仍收到技能重置入口");
        await client.DisposeAsync();

        Check(store.Create(account,"LetheSingle"u8.ToArray(),template)==0,"创建未开通第二技能树的角色");
        var sibling=store.Characters(account.Id).Single(c=>c.Slot==1);
        var box=store.PickupMonsterStackable(account.Id,sibling.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(10086522),1,0));
        Check(box.Error==0,"向单树角色发放遗忘礼包");
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var single=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await single.Login(account.Login);await single.Select(1);
        int beforeOpen=single.Seen.Count;
        await single.Send(160,BitConverter.GetBytes(checked((ushort)box.DestinationSlot)));
        Check((await single.ReadUntil(1,160)).Body[0]==1,"单树角色开遗忘礼包");
        CheckLetheTrees(single.Seen.Skip(beforeOpen),(2,1));
        int duration=store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Single(c=>c.Type==33).Seconds;
        var renewal=store.PickupMonsterStackable(account.Id,sibling.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(10086522),1,0));
        Check(renewal.Error==0,"向单树角色发放续期礼包");
        int beforeRenew=single.Seen.Count;
        await single.Send(160,BitConverter.GetBytes(checked((ushort)renewal.DestinationSlot)));
        Check((await single.ReadUntil(1,160)).Body[0]==1,"单树角色使用续期礼包");
        CheckLetheTrees(single.Seen.Skip(beforeRenew));
        Check(store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Single(c=>c.Type==33).Seconds==2*duration,
            "续期按礼包配置延长遗忘契约");
        await single.DisposeAsync();

        await using var dual=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await dual.Login(account.Login);await dual.Select();
        CheckLetheTrees(dual.Seen,(2,1),(2,2));
        await dual.DisposeAsync();
        await using var reselect=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await reselect.Login(account.Login);await reselect.Select(1);
        CheckLetheTrees(reselect.Seen);
        await reselect.DisposeAsync();
        int remaining=store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Single(c=>c.Type==33).Seconds;
        clock.Advance(remaining*1000L);
        await using var expired=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await expired.Login(account.Login);await expired.Select(1);
        CheckLetheTrees(expired.Seen,(1,1));
        var restored=store.LoadCharacter(account.Id,sibling.Id,template,archive).State;
        Check(restored.OneDayLetheBackup==null && restored.OneDayLetheState==byte.MaxValue,
            "单树角色离线到期后还原备份");
        await expired.DisposeAsync();
        await using var expiredDual=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await expiredDual.Login(account.Login);await expiredDual.Select();
        CheckLetheTrees(expiredDual.Seen,(1,1),(1,2));
        Console.WriteLine("PASS Lethe tree notices: confirmation, single-tree activation, renewal, character switch, reselect and offline expiry on both characters");
    }

    private static void CheckLetheTrees(IEnumerable<NativePacket> packets,params (byte Kind,byte Tree)[] expected)
    {
        var notices=packets.Where(p=>p.Class==0 && p.Id==180).Select(p=>(p.Body[0],p.Body[1])).ToArray();
        Check(notices.SequenceEqual(expected),
            $"遗忘契约预期通知 {string.Join(',',expected)}，收到 {string.Join(',',notices)}");
    }

    private static async Task VerifyLetheRepricing(LocalStore store,string database,ServerHost host,
        NativePvfArchive archive,string pvf,IReadOnlyDictionary<string,byte[]> baseChanges,CharacterTemplate template,
        NativeNetworkRecoverySelfTest.ManualTime clock,CancellationToken token)
    {
        var account=store.Login("lethe-repricing",20,1);
        Check(store.Create(account,"LethePrices"u8.ToArray(),template)==0,"创建技能费用角色");
        var role=store.Characters(account.Id).Single();
        var leveled=NativeExperience.Add(store.LoadCharacter(account.Id,role.Id,template,archive),
            NativeCharacterInitialData.LevelExperience(archive,55),template,archive);
        var tree=NativeCharacterSkillGrants.For(archive).InitialDungeonTree(leveled,template);
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var tx=db.BeginTransaction();using var cmd=db.CreateCommand();cmd.Transaction=tx;
            cmd.CommandText="UPDATE characters SET level=$level WHERE id=$id";
            cmd.Parameters.AddWithValue("$level",leveled.Character.Level);cmd.Parameters.AddWithValue("$id",role.Id);
            Check(cmd.ExecuteNonQuery()==1,"保存夹具等级");
            cmd.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            var state=leveled.State with {Skills=tree.Skills,Sp=tree.Sp,Sfp=tree.Sfp,SkillTreeIndex=0,InactiveSkillTree=tree};
            cmd.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(state));
            Check(cmd.ExecuteNonQuery()==1,"保存两套初始技能");tx.Commit();
        }
        var grant=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(10086522),1,0));
        Check(grant.Error==0,"发放改价验证礼包");
        var channel=ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await client.Login(account.Login);await client.Select();
        await client.Send(29,[0,2,1,0,9,210,0,1]);
        Check((await client.ReadUntil(1,29)).Body[0]==1,"学习暗黑斩及其强化");
        var paid=store.LoadCharacter(account.Id,role.Id,template,archive).State.ActiveSkillTree();
        await client.Send(160,BitConverter.GetBytes(checked((ushort)grant.DestinationSlot)));
        Check((await client.ReadUntil(1,160)).Body[0]==1,"启用改价验证契约");
        await client.Send(210,[1]);Check((await client.ReadUntil(1,210)).Body[0]==1,"重置试用树");
        await client.DisposeAsync();
        using(var legacy=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            legacy.Open();using var cmd=legacy.CreateCommand();
            cmd.CommandText="""
                UPDATE character_world_state SET document=json_remove(document,'$.OneDayLetheSecondBackup','$.OneDayLetheSecondState')
                WHERE character_id=$id
                """;
            cmd.Parameters.AddWithValue("$id",role.Id);Check(cmd.ExecuteNonQuery()==1,"准备仅留第一棵备份的旧行");
        }
        await using(var legacySelect=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token))
        {
            await legacySelect.Login(account.Login);await legacySelect.Select();
            var refreshed=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            Check(refreshed.OneDayLetheBackup!.Skills.SequenceEqual(paid.Skills) && refreshed.OneDayLetheSecondBackup!.Skills.SequenceEqual(tree.Skills),
                "补旧行第二棵备份覆盖了第一棵试用前技能");
        }

        var skills=NativeSkillCatalog.For(archive);
        var replacements=baseChanges.ToDictionary();
        foreach(var (id,tag,price) in new[]{(1,"[purchase cost]",20u),(210,"[special purchase cost]",3u)})
        {
            string resource=skills.Get(role.Job,(byte)id).Resource;
            var tokens=archive.Tokens(resource);
            int first=NativePvfSections.FindUnique(tokens,resource,tag)+1;
            var bytes=archive.Read(resource);
            for(int i=first;i<tokens.Count && tokens[i].Type!=5;i++)
                NativePvfFixture.ChangeToken(archive,resource,tokens[i],price,bytes);
            replacements.Add(resource,bytes);
        }
        string next=Path.Combine(Path.GetDirectoryName(database)!,"repriced.pvf");
        NativePvfFixture.Write(archive,next,replacements);
        File.Move(next,pvf,true);
        int remaining=store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Single(c=>c.Type==33).Seconds;
        clock.Advance(remaining*1000L);
        using(var fairResources=new NativePvfResources(pvf,1))
        {
            var pending=store.LoadCharacter(account.Id,role.Id,template,fairResources.Archive).State;
            Check(pending.OneDayLetheBackup!=null && pending.OneDayLetheSecondBackup!=null,"普通树在到期选角前持有两份备份");
            using(var session=new NativeFairSkillSession(true){Role=role.Id})
            {
                var view=store.LoadCharacter(account.Id,role.Id,template,fairResources.Archive);
                Check(view.Character.PvpRecord.Grade<=9,"公平频道低段位夹具");
                var entered=store.EnterTownOnSelection(account.Id,role.Id,template,fairResources.Archive,fairResources.Towns,
                    pending.FatigueDayStartUtc!.Value,pending.MaximumFatigue,fairResources.Blacklist,clock.GetUtcNow().ToUnixTimeSeconds(),pvpSkillTree:true);
                Check(entered.State.Skills.SequenceEqual(view.State.Skills) && entered.State.Sp==view.State.Sp &&
                    entered.State.Sfp==view.State.Sfp,"公平选角误用普通遗忘备份覆盖决斗技能或点数");
            }
            var afterFair=store.LoadCharacter(account.Id,role.Id,template,fairResources.Archive).State;
            Check(afterFair.OneDayLetheBackup?.Skills.SequenceEqual(pending.OneDayLetheBackup!.Skills)==true &&
                afterFair.OneDayLetheSecondBackup?.Skills.SequenceEqual(pending.OneDayLetheSecondBackup!.Skills)==true,
                "公平选角消耗了普通树待恢复的遗忘备份");
            var ranked=store.GmSetPvpGrade(role,fairResources,10);
            using(var session=new NativeFairSkillSession(true){Role=role.Id})
            {
                var fair=store.LoadCharacter(account.Id,role.Id,template,fairResources.Archive);
                var rules=NativeFairSkillRules.For(fairResources.Archive);
                var baseTree=rules.Tree(fair,fairResources.Archive,true);
                var free=rules.FreeLevels(ranked.Character) ?? throw new InvalidDataException("缺少公平树赠送技能夹具");
                var paidRanks=paid.Skills.Where(s=>s.Id is 1 or 210).ToArray();
                int FreeCost(byte id,int cost)=>Math.Max(0,paidRanks.Single(s=>s.Id==id).Level-free.GetValueOrDefault(id))*cost;
                var snapshot=FairSkillData.Capture(fair.State,rules.Version) with
                {
                    First=fair.State.GetSkillTree(0) with {Sfp=7},LetheState=1,
                    LetheBackup=new(paidRanks,1,1)
                };
                using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
                {
                    db.Open();using var cmd=db.CreateCommand();
                    cmd.CommandText="INSERT INTO native_fair_pvp_skill(character_id,document) VALUES($id,$doc) ON CONFLICT(character_id) DO UPDATE SET document=excluded.document";
                    cmd.Parameters.AddWithValue("$id",role.Id);cmd.Parameters.AddWithValue("$doc",System.Text.Json.JsonSerializer.Serialize(snapshot));cmd.ExecuteNonQuery();
                }
                var entered=store.EnterTownOnSelection(account.Id,role.Id,template,fairResources.Archive,fairResources.Towns,
                    pending.FatigueDayStartUtc!.Value,pending.MaximumFatigue,fairResources.Blacklist,clock.GetUtcNow().ToUnixTimeSeconds(),pvpSkillTree:true);
                var first=entered.State.GetSkillTree(0);
                Check(first.Sp==Math.Max(0,baseTree.Sp-FreeCost(1,20)) && first.Sfp==Math.Max(0,7-FreeCost(210,3)) &&
                    first.Skills.SequenceEqual(paidRanks) && entered.State.OneDayLetheBackup==null,
                    $"公平树到期改价 SP/SFP 错误：{first.Sp}/{first.Sfp}");
                var reread=store.LoadCharacter(account.Id,role.Id,template,fairResources.Archive).State.GetSkillTree(0);
                Check(reread.Sp==first.Sp && reread.Sfp==first.Sfp && reread.Skills.SequenceEqual(first.Skills),"公平树改价未落库");
                Console.WriteLine($"PASS fair Lethe expiry: grade 10 restored SP/SFP {first.Sp}/{first.Sfp}; ordinary backups survive grade 0 and grade 10 selections");
            }
        }
        await using var reselect=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await reselect.Login(account.Login);await reselect.Select();
        using var updated=new NativePvfArchive(pvf);
        var loaded=store.LoadCharacter(account.Id,role.Id,template,updated);
        var restored=loaded.State;
        Check(restored.Sp==tree.Sp-9*20 && restored.Sfp==tree.Sfp-3 &&
            restored.Skills.SequenceEqual(paid.Skills) && restored.GetSkillTree(1).Sp==tree.Sp &&
            restored.GetSkillTree(1).Sfp==tree.Sfp && restored.GetSkillTree(1).Skills.SequenceEqual(tree.Skills),
            $"遗忘改价应恢复 {tree.Sp-9*20}/{tree.Sfp-3}，实际 {restored.Sp}/{restored.Sfp}，原余额 {paid.Sp}/{paid.Sfp}");
        Check(reselect.Seen.Last(p=>p.Class==0 && p.Id==19).Body.AsSpan().StartsWith(
            WorldPackets.Skills(loaded,NativeSkillCatalog.For(updated))),"改价后选角技能包与持久余额一致");
        Console.WriteLine($"PASS Lethe repricing: {paid.Sp}/{paid.Sfp} -> {restored.Sp}/{restored.Sfp}, untouched tree {tree.Sp}/{tree.Sfp}, PVF {updated.ContentHash}");
        var again=store.PickupMonsterStackable(account.Id,role.Id,template,updated,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(updated).Get(10086522),1,0));
        Check(again.Error==0,"发放在线到期验证礼包");
        await reselect.Send(160,BitConverter.GetBytes(checked((ushort)again.DestinationSlot)));
        Check((await reselect.ReadUntil(1,160)).Body[0]==1,"启用在线到期验证契约");
        updated.Dispose();
        NativePvfFixture.Write(archive,next,baseChanges);
        File.Move(next,pvf,true);
        await reselect.Send(439,[]);await reselect.ReadUntil(1,439);
        int beforeExpiry=reselect.Seen.Count;
        remaining=store.ActiveContracts(account.Id,clock.GetUtcNow().ToUnixTimeSeconds()).Single(c=>c.Type==33).Seconds;
        clock.Advance(remaining*1000L);
        await reselect.Send(439,[]);await reselect.ReadUntil(1,439);
        var online=store.LoadCharacter(account.Id,role.Id,template,archive);
        Check(online.State.Sp==paid.Sp && online.State.Sfp==paid.Sfp && online.State.Skills.SequenceEqual(paid.Skills),
            "在线到期按回切的 PVF 恢复余额并保留相同技能");
        var skillPacket=WorldPackets.Skills(online,skills);
        Check(reselect.Seen.Skip(beforeExpiry).Any(p=>p.Class==0 && p.Id==19 && p.Body.AsSpan().StartsWith(skillPacket)),
            "在线到期只改变余额时缺少匹配的技能通知");
        Console.WriteLine($"PASS online Lethe expiry: skill slots preserved, NOTI19 and SQLite report {online.State.Sp}/{online.State.Sfp}");
        await reselect.DisposeAsync();

        // Legacy saves can retain a slot whose skill ID was removed from the active job index.
        byte missingId=Enumerable.Range(1,255).Select(i=>(byte)i).First(id=>skills.Find(role.Job,id)==null);
        WorldSkill[] legacySlots=[paid.Skills.Single(s=>s.Id==1) with {Slot=0},new(1,missingId,1),
            paid.Skills.Single(s=>s.Id==210) with {Slot=2}];
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            cmd.Parameters.AddWithValue("$id",role.Id);
            cmd.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(online.State with
                {OneDayLetheState=1,OneDayLetheBackup=new(legacySlots,0,0)}));
            Check(cmd.ExecuteNonQuery()==1,"准备旧技能索引备份");
        }
        await using var legacyLogin=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await legacyLogin.Login(account.Login);await legacyLogin.Select();
        var recovered=store.LoadCharacter(account.Id,role.Id,template,archive);
        Check(recovered.State.Sp==paid.Sp && recovered.State.Sfp==tree.Sfp && recovered.State.OneDayLetheBackup==null &&
            legacySlots.All(s=>recovered.State.Skills.Contains(s)),"旧索引恢复应保留技能槽并计入首个缺失项之前的费用");
        Check(legacyLogin.Seen.Last(p=>p.Class==0 && p.Id==19).Body.AsSpan().StartsWith(WorldPackets.Skills(recovered,skills)),
            "旧技能索引角色选角后收到不一致的技能点数或槽位");
        Console.WriteLine($"PASS legacy Lethe missing skill {missingId}: login restores recorded slots and charges only preceding skills");
        await legacyLogin.DisposeAsync();

        var prerequisite=skills.Get(role.Job,1);
        byte wrongSlot=(byte)(6+48*((prerequisite.Group+1)%4));
        var dependent=paid.Skills.Single(s=>s.Id==210);
        var valid=paid.Skills.Single(s=>s.Id==1);
        var misplaced=paid.Skills.Where(s=>s.Id!=1 && s.Slot!=wrongSlot).Append(valid with {Slot=wrongSlot}).ToArray();
        Check(misplaced.Contains(dependent),"错组夹具应保留依赖技能");
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var seed=db.CreateCommand();
            seed.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
            seed.Parameters.AddWithValue("$id",role.Id);
            seed.Parameters.AddWithValue("$state",System.Text.Json.JsonSerializer.Serialize(recovered.State with
                {Skills=misplaced,Sp=paid.Sp,Sfp=paid.Sfp,InactiveSkillTree=paid}));
            Check(seed.ExecuteNonQuery()==1,"设置普通选角错组与另一棵正常技能树");
        }
        await using var repaired=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await repaired.Login(account.Login);await repaired.Select();await repaired.Send(439,[]);await repaired.ReadUntil(1,439);
        var refund=SkillPackets.PointReturn(new(0,[new(210,1,0,1)]));
        Check(repaired.Seen.Count(p=>p.Class==0 && p.Id==122 && p.Body.AsSpan().StartsWith(refund))==1,"普通选角缺少对应技能和点数的退款通知");
        var selected=store.LoadCharacter(account.Id,role.Id,template,archive);
        Check(repaired.Seen.Last(p=>p.Class==0 && p.Id==19).Body.AsSpan().StartsWith(WorldPackets.Skills(selected,skills))
            && selected.State.Sfp==paid.Sfp+1 && selected.State.GetSkillTree(1).Skills.SequenceEqual(paid.Skills),"普通选角退款落库与通知不一致");
        var visible=selected.State.Skills.Single(s=>s.Id==1 && s.Slot!=wrongSlot);
        var buyFrame=repaired.Encode(29,[0,1,1,0,1]);
        await repaired.Write(buyFrame);
        var learned=await repaired.ReadUntil(1,29);
        Check(learned.Body[0]==1,"修复后的基础技能应可直接学习");
        var changed=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(changed.Skills.Contains(visible with {Level=(byte)(visible.Level+1)}) && changed.Skills.Contains(valid with {Slot=wrongSlot}),
            "CMD29 没有作用在选角返回的正常槽位");
        await repaired.Write(buyFrame);await repaired.Send(439,[]);await repaired.ReadUntil(1,439);
        var repeated=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(repeated.Sp==changed.Sp && repeated.Skills.SequenceEqual(changed.Skills),"重复技能购买报文再次扣除 SP 或增加等级");
        await repaired.Send(29,[0,1,1,0,1]);Check((await repaired.ReadUntil(1,29)).Body[0]==1,"新的技能购买序号应当成功");
        await repaired.DisposeAsync();
        await using var nextLogin=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await nextLogin.Login(account.Login);await nextLogin.Select();await nextLogin.Send(439,[]);await nextLogin.ReadUntil(1,439);
        var final=store.LoadCharacter(account.Id,role.Id,template,archive);
        Check(final.State.Skills.Contains(visible with {Level=(byte)(visible.Level+2)}) &&
            final.State.Skills.Contains(valid with {Slot=wrongSlot}) && final.State.Sfp==selected.State.Sfp &&
            !nextLogin.Seen.Any(p=>p.Class==0 && p.Id==122) && nextLogin.Seen.Last(p=>p.Class==0 && p.Id==19).Body.AsSpan().StartsWith(WorldPackets.Skills(final,skills)),
            "按新序号学习后重登应保留等级并且不再退款");
        Console.WriteLine($"PASS encrypted selection and purchase after a misplaced prerequisite: NOTI122 restores 1 SFP, CMD29 changes slot {visible.Slot} and keeps slot {wrongSlot}");
        const int runeId=2660294;
        var runeGrant=store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(runeId),2,0));
        Check(runeGrant.Error==0,"向隔离角色发放两枚技能退款道具");
        using var refundRequest=new PacketWriter();refundRequest.I32(runeId);refundRequest.Byte(0);refundRequest.Byte(1);refundRequest.Byte(1);
        var staleRefund=nextLogin.Encode(424,refundRequest.ToArray());
        await nextLogin.Send(29,[0,1,1,0,1]);Check((await nextLogin.ReadUntil(1,29)).Body[0]==1,"新的技能学习应先提交");
        await nextLogin.Write(staleRefund);
        Check((await nextLogin.ReadUntil(1,424)).Body[0]==0,"较早序号的退款不应撤销后提交的技能学习");
        var oneRefund=nextLogin.Encode(424,refundRequest.ToArray());
        await nextLogin.Write(oneRefund);
        Check((await nextLogin.ReadUntil(1,424)).Body[0]==1,"使用一枚道具退回一阶技能");
        await nextLogin.ReadUntil(0,13);
        await nextLogin.Write(oneRefund);Check((await nextLogin.ReadUntil(1,424)).Body[0]==0,"同一退款报文不能再次消耗道具");
        var afterRune=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(afterRune.Sp==final.State.Sp && afterRune.Skills.SequenceEqual(final.State.Skills) &&
            afterRune.Items.Single(i=>i.ItemId==runeId).Count==1,"重复或乱序请求改变了余额、技能或退款道具数量");
        await nextLogin.Send(424,refundRequest.ToArray());Check((await nextLogin.ReadUntil(1,424)).Body[0]==1,"新请求能消耗最后一枚退款道具");
        await nextLogin.DisposeAsync();
        await using var tokenRelog=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await tokenRelog.Login(account.Login);await tokenRelog.Select();
        var savedRefund=store.LoadCharacter(account.Id,role.Id,template,archive);
        Check(savedRefund.State.Items.All(i=>i.ItemId!=runeId) && savedRefund.State.Sp==changed.Sp &&
            savedRefund.State.Skills.SequenceEqual(changed.Skills) && savedRefund.State.Sfp==changed.Sfp &&
            tokenRelog.Seen.Last(p=>p.Class==0 && p.Id==19).Body.AsSpan().StartsWith(WorldPackets.Skills(savedRefund,skills)),
            "消耗最后一枚道具后重登应保留退款结果");
        Console.WriteLine("PASS encrypted CMD29/CMD424: stale and repeated requests rejected, both distinct refunds and SP persisted on relog");
    }

    private static async Task VerifyContractBoosters(NativePvfArchive archive, ServerHost host, LocalStore store,
        ChannelDefinition channel, string directory, CancellationToken token)
    {
        var template = CharacterTemplates.Load(archive)[11];
        var account = store.Login("reward-contracts",20,1);
        Check(store.Create(account,"PrizeTerms"u8.ToArray(),template)==0,"契约箱建角失败");
        var role = store.Characters(account.Id).Single();
        var catalog = NativeCeraCatalog.For(archive);
        var items = NativeItemCatalog.For(archive);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
        await client.Login(account.Login);
        await client.Select();
        async Task Open(int id, params int[] types)
        {
            var grant = store.PickupMonsterStackable(account.Id,role.Id,template,archive,
                NativeItemFactory.Standalone.CreateDefault(items.Get(id),1,0));
            Check(grant.Error==0,"契约奖品箱夹具失败");
            int start = client.Seen.Count;
            await client.Send(160,BitConverter.GetBytes(grant.DestinationSlot));
            var reply = new PacketReader((await client.ReadUntil(1,160)).Body);
            Check(reply.Byte()==1 && reply.U16()==grant.DestinationSlot && reply.I32()==0,"契约奖品箱开箱失败");
            var rewards = NativeBooster.Read(archive,items.Get(id)).Pools.Select(p=>p.Rewards.Single().Item).ToArray();
            Check(reply.U16()==rewards.Length,"契约奖品箱回执数量错误");
            foreach (var reward in rewards)
                Check(reply.I32()==reward.ItemId && reply.I32()==reward.Count,"契约奖品箱回执内容错误");
            var notices = client.Seen.Skip(start).Where(p=>p.Class==0 && p.Id==66).Select(p=>
            {
                var r = new PacketReader(p.Body);
                Check(r.U16()==2,"契约奖励通知种类错误");
                return (Type:(int)r.Byte(), Seconds:r.I32());
            }).ToArray();
            Check(notices.Select(n=>n.Type).Order().SequenceEqual(types.Order()) && notices.All(n=>n.Seconds>0),
                "契约开箱权益通知不符");
        }
        await Open(760,29,8);
        await Open(762,22,27);
        long asOf = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var first = store.ActiveContracts(account.Id,asOf).ToDictionary(p=>(int)p.Type,p=>p.Seconds);
        Check(first.Count==4 && store.LoadCharacter(account.Id,role.Id,template,archive).State.PaidCoins>=30,
            "契约开箱权益未入账");
        const string script = "etc/premiumlist_new.etc";
        var tokens = archive.Tokens(script);
        int entry = Enumerable.Range(0,tokens.Count-3).Single(i=>tokens[i] is {Type:5,Text:"[item]"}
            && tokens[i+1].ScanInt(script)==33 && tokens[i+2].Text=="[term]");
        string next = Path.Combine(directory,"booster-terms.pvf");
        NativePvfFixture.Write(archive,next,new Dictionary<string,byte[]>
            { [script] = NativePvfFixture.ChangeToken(archive,script,tokens[entry+3],3) });
        File.Move(next,Path.Combine(directory,"booster.pvf"),true);
        await Open(762,22,27);
        var renewed = store.ActiveContracts(account.Id,asOf).ToDictionary(p=>(int)p.Type,p=>p.Seconds);
        Check(renewed[22]==first[22]+3*86400 && renewed[27]==first[27]+catalog.Contracts[45].Days*86400 &&
            renewed[8]==first[8] && renewed[29]==first[29],"替换 PVF 后续期错误");
        Console.WriteLine("PASS booster contracts: auction with permit, paid coins, equipment and skill terms, live PVF renewal on the same connection");
    }

    private static async Task VerifyEquipmentSets(NativePvfArchive archive, ServerHost host, LocalStore store,
        ChannelDefinition channel, string directory, CancellationToken token)
    {
        var items = NativeItemCatalog.For(archive);
        var templates = CharacterTemplates.Load(archive);
        var quests = NativeQuestCatalog.Load(archive);
        for (int tier = 0; tier < 6; tier++)
        {
            int quest = 8310 + tier;
            byte job = (byte)(tier * 2);
            var account = store.Login("asuna-set-" + tier, 20, 1);
            Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes("SetOwner" + (char)('A'+tier)),templates[job]) == 0,
                "建角失败");
            var role = store.Characters(account.Id).Single();
            var box = items.Get(quests.Find(quest)!.RewardItems.Single().ItemId);
            var data = archive.Tokens(box.Resource);
            int category = Enumerable.Range(0,data.Count).First(i => data[i].Text == "[booster select category]");
            byte main = checked((byte)data[category+1].ScanInt(box.Resource));
            byte sub = checked((byte)data[category+2].ScanInt(box.Resource));
            int innerId = data[category+4].ScanInt(box.Resource);
            var inner = items.Get(innerId);
            var issued = store.PickupMonsterStackable(account.Id,role.Id,templates[job],archive,
                NativeItemFactory.Standalone.CreateDefault(box,1,0));
            Check(issued.Error==0,"未得到等级装备箱");
            await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,token);
            await client.Login(account.Login); await client.Select();
            using var select = new PacketWriter();
            select.U16((ushort)issued.DestinationSlot); select.Byte(main); select.Byte(sub); select.I32(innerId); select.Byte(0);
            await client.Send(160,select.ToArray());
            var response = new PacketReader((await client.ReadUntil(1,160)).Body);
            Check(response.Byte()==1 && response.U16()==issued.DestinationSlot && response.I32()==0 &&
                response.U16()==1 && response.I32()==innerId && response.I32()==1,"外箱选择不符");
            WorldState Reload() => store.LoadCharacter(account.Id,role.Id,templates[job],archive).State;
            var innerBox = Reload().Items.Single(i=>i.ItemId==innerId);
            var fillers = new List<WorldItem>();
            void SaveFixture(WorldState next)
            {
                using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    {DataSource=Path.Combine(directory,"native85.db")}.ToString());
                db.Open(); using var cmd=db.CreateCommand();
                cmd.CommandText="UPDATE character_world_state SET document=$state WHERE character_id=$id";
                cmd.Parameters.AddWithValue("$state", System.Text.Json.JsonSerializer.Serialize(next));
                cmd.Parameters.AddWithValue("$id", role.Id);
                Check(cmd.ExecuteNonQuery()==1,"写入隔离容量夹具失败");
            }
            if (tier == 5)
            {
                var current = Reload();
                var worn = current.Items.Single(i=>i.Location=="equipment" && i.Slot==11);
                var filler = items.Get(worn.ItemId);
                foreach (int space in filler.StorageSlots(current.InventoryCapacity).Concat(Enumerable.Range(3,6)))
                    if (!current.Items.Any(i=>i.Location=="main" && i.Slot==space))
                        fillers.Add(NativeItemFactory.Standalone.CreateDefault(filler,1,space));
                SaveFixture(current with {Items=[..current.Items,..fillers]});
            }
            byte[] frame = client.Encode(160,BitConverter.GetBytes((ushort)innerBox.Slot));
            await client.Write(frame);
            var result = new PacketReader((await client.ReadUntil(1,160)).Body);
            Check(result.Byte()==1 && result.U16()==innerBox.Slot && result.I32()==0,"内箱开启失败");
            ushort count = result.U16();
            var pools = NativeBooster.Read(archive,inner).Pools;
            Check(count==pools.Sum(p=>p.Draws),"装备数量与本档奖池不符");
            var saved = Reload();
            if (tier == 5)
            {
                long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var mail=store.MailPage(account.Id,role.Id,now,new NativeMailCursor(),false);
                Check(mail.Rows.Count>0,"满包装备没有寄件");
                var positions=fillers.Select(i=>i.Slot).ToHashSet();
                SaveFixture(saved with {Items=saved.Items.Where(i=>i.Location!="main" || !positions.Contains(i.Slot)).ToArray()});
                foreach (var letter in mail.Rows)
                {
                    var attachment=letter.Item!;
                    var claim=store.ClaimMail(account.Id,role.Id,templates[job],archive,(uint)letter.Id,now);
                    Check(claim.Error==0 && claim.Loaded.State.Items.Any(i=>i.Identity==attachment.Identity &&
                        i.RandomOptions==attachment.RandomOptions && i.AdditionalInfo==attachment.AdditionalInfo),"邮件领取未保留词条装备实例");
                    Check(store.ClaimMail(account.Id,role.Id,templates[job],archive,(uint)letter.Id,now).Error!=0,"重复领取了同一封装备邮件");
                }
                saved=Reload();
                Console.WriteLine($"PASS full equipment bag: claimed {mail.Rows.Count} reward attachments with original identity and options");
            }
            int identified=0;
            for (int n=0;n<count;n++)
            {
                int itemId=result.I32(), addInfo=result.I32();
                Check(pools[n].Rewards.Any(row=>row.Item.ItemId==itemId),"装备不在对应奖池内");
                var gear=saved.Items.Single(i=>i.ItemId==itemId && i.AdditionalInfo==addInfo && i.Location=="main");
                Check(gear.Identity!=null,"回执与持久化装备实例不符");
                if (gear.RandomOptions!=null) identified++;
            }
            Check(identified>0 && !saved.Items.Any(i=>i.ItemId==innerId || i.ItemId==box.Id),"词条或礼盒消耗有误");
            await client.Write(frame);
            await client.Send(439,[]); await client.ReadUntil(1,439);
            Check(Reload().Items.Length==saved.Items.Length,"重放导致重复发放");
            Console.WriteLine($"PASS quest {quest} equipment boxes {box.Id}->{innerId}: {count} saved equipment instances, {identified} with options");
            if (tier == 0)
            {
                var prior = saved.Items.Where(i=>i.Identity!=null && i.RandomOptions!=null).ToDictionary(i=>i.Identity!);
                string next = Path.Combine(directory,"box-options-next.pvf");
                var newRule=NativePvfFixture.ChangeAfter(archive,inner.Resource,"[random option unseal]",1,0);
                NativePvfFixture.Write(archive,next,new Dictionary<string,byte[]> { [inner.Resource]=newRule });
                File.Move(next,Path.Combine(directory,"booster.pvf"),true);
                var extra = store.PickupMonsterStackable(account.Id,role.Id,templates[job],archive,
                    NativeItemFactory.Standalone.CreateDefault(inner,1,0));
                Check(extra.Error==0,"再次发放子礼包失败");
                await client.Send(160,BitConverter.GetBytes(extra.DestinationSlot));
                var updated = new PacketReader((await client.ReadUntil(1,160)).Body);
                Check(updated.Byte()==1 && updated.U16()==extra.DestinationSlot && updated.I32()==0 && updated.U16()==count,
                    "热更新后未正常开包");
                var after=Reload();
                for(int n=0;n<count;n++)
                {
                    int id=updated.I32(), info=updated.I32();
                    Check(after.Items.Any(i=>i.ItemId==id && i.AdditionalInfo==info && i.Identity!=null
                        && !prior.ContainsKey(i.Identity) && i.RandomOptions==null),"热更新后新装备仍自动生成词条");
                }
                Check(prior.All(p=>after.Items.Single(i=>i.Identity==p.Key).RandomOptions==p.Value.RandomOptions),
                    "已领取装备的词条被热更新覆盖");
                Console.WriteLine("PASS same session PVF reload: new box kept options sealed, previously granted gear retained its options");
            }
        }
    }

    private static void Check(bool ok,string message) { if (!ok) throw new InvalidDataException(message); }
}
