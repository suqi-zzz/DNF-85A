using Microsoft.Data.Sqlite;
using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeAvatarSelfTest
{
    private static void CloneAppearance(LocalStore store, NativePvfArchive archive, string database, CharacterTemplate template)
    {
        const int original=601550000, clone=42601;
        var account=store.Login("avatar-clone",20,1);
        if(store.Create(account,"CloneHat"u8.ToArray(),template)!=0) throw new InvalidDataException("clone fixture");
        var role=store.Characters(account.Id).Single();
        LoadedCharacter Reload()=>store.LoadCharacter(account.Id,role.Id,template,archive);
        var state=Reload().State;
        var hat=new WorldItem("equipment",0,original,1,0) { AdditionalInfo=501,Avatar=new(0,new byte[30],0,false) };
        var clear=hat with { Location="avatar", ItemId=clone, AdditionalInfo=502 };
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(state with {Items=[..state.Items,hat,clear]}));
        cmd.Parameters.AddWithValue("$id",role.Id); cmd.ExecuteNonQuery();
        void Move(InventoryMoveRequest request)
        {
            var result=store.MoveInventory(account.Id,role.Id,template,archive,request);
            if(result.Error!=0) throw new InvalidDataException($"clone move {result.Error}");
        }
        Move(new(1,0,clone,1,3,0,original,501,0,0));
        var loaded=Reload();
        var detail=WorldPackets.Detail(loaded,1,archive:archive);
        int start=16+loaded.State.Stats.Length;
        if(detail[start]!=0 || BitConverter.ToInt32(detail,start+1)!=clone || BitConverter.ToInt32(detail,start+12)!=original)
            throw new InvalidDataException("reloaded equipped clone lost source appearance");
        using var roster=new PacketWriter();
        InventoryPackets.CompactEquipment(roster,store.Characters(account.Id).Single().EquipmentView,false,false);
        if(BitConverter.ToInt32(roster.ToArray(),2)!=original) throw new InvalidDataException("clone selection appearance");
        Move(new(3,0,clone,1,1,1,0,0,0,0));
        Move(new(3,0,0,0,1,1,clone,502,0,0));
        if(BitConverter.ToInt32(WorldPackets.Detail(Reload(),1,archive:archive),start+12)!=0)
            throw new InvalidDataException("clone retained projection after unequip");
        Console.WriteLine("PASS clone avatar equip, persisted detail, roster and unequip");
    }
    internal static async Task Compound(NativePvfArchive source,string directory)
    {
        const int recipe=21, first=601550000, second=601550001, target=601550095;
        string script = NativeItemCatalog.For(source).Get(target).Resource;
        var raw = NativePvfFixture.ChangeAfter(source,script,"[avatar select ability]",1,197);
        string pvf = Path.Combine(directory,"compound.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> { [script]=raw });
        using var archive = new NativePvfArchive(pvf);
        var tables = new NativeAvatarCompoundCatalog(archive);
        for (int job=0; job<NativeJobIds.Count; job++)
            if (tables.For(job,0,recipe) == null) throw new InvalidDataException($"Missing compound recipe for job {job}");
        var template = CharacterTemplates.Load(archive)[0];
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        CloneAppearance(store,archive,database,template);
        var account = store.Login("avatar-compound",20,1);
        if(store.Create(account,"Compound"u8.ToArray(),template)!=0) throw new InvalidDataException("avatar fixture");
        var role = store.Characters(account.Id).Single();
        var catalyst = NativeItemCatalog.For(archive).Get(recipe);
        var picked = store.PickupMonsterStackable(account.Id,role.Id,template,archive,
            new WorldItem("ground",0,recipe,1,0,true,catalyst.StackLimit));
        if (picked.Error != 0) throw new InvalidDataException("missing catalyst");
        WorldState Reload() => store.LoadCharacter(account.Id,role.Id,template,archive).State;
        var state = Reload();
        var left = new WorldItem("avatar",0,first,1,0) { AdditionalInfo=400,
            Avatar=new(0,new byte[30],0,false) };
        var right = left with { Slot=1, ItemId=second, AdditionalInfo=401 };
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
        cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(state with { Items=[..state.Items,left,right] }));
        cmd.Parameters.AddWithValue("$id",role.Id); cmd.ExecuteNonQuery();
        var channel = ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        using var log = new StringWriter(); await using var host = new ServerHost(archive,directory,log);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await client.Login(account.Login); await client.Select();
        byte[] Request(ushort ability)
        {
            using var w = new PacketWriter(); w.U16((ushort)state.Items.Single(i=>i.ItemId==recipe).Slot);
            w.U16(0); w.I32(first); w.U16(1); w.I32(second); w.I32(target); w.U16(ability); w.Byte(0); w.Byte(0);
            return w.ToArray();
        }
        await client.Send(99,Request(0));
        if (!(await client.ReadUntil(1,99)).Body.AsSpan().StartsWith(new byte[]{0,17})) throw new InvalidDataException("sparse key");
        cmd.CommandText="CREATE TRIGGER compound_abort BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'fixture'); END";
        cmd.ExecuteNonQuery();
        var frame=client.Encode(99,Request(197)); await client.Write(frame);
        if ((await client.ReadUntil(1,99)).Body[0]!=0 || Reload().Items.Count(i=>i.Avatar!=null)!=2)
            throw new InvalidDataException("compound rollback");
        cmd.CommandText="DROP TRIGGER compound_abort"; cmd.ExecuteNonQuery();
        await client.Write(frame);
        var reply = new PacketReader((await client.ReadUntil(1,99)).Body);
        if (reply.Byte()!=1 || reply.Byte()!=3) throw new InvalidDataException("compound response "+log);
        for(int i=0;i<3;i++){ _=reply.Byte(); _=reply.U16(); _=reply.I32(); }
        if(reply.U16()!=0 || reply.I32()!=target || reply.I32()!=0 || reply.U16()!=197 || reply.I32()!=30)
            throw new InvalidDataException("created avatar fields");
        var saved=Reload().Items.Single(i=>i.Avatar!=null);
        if(saved.ItemId!=target || saved.Durability!=197 || saved.Avatar!.Sockets[0]!=1 || Reload().Items.Any(i=>i.ItemId==recipe))
            throw new InvalidDataException("compound inventory");
        Console.WriteLine("PASS avatar compound: twelve profession tables, sparse PVF result key 197, rollback/retry, two sources and catalyst exchanged for socketed result");
    }

    internal static async Task Run(NativePvfArchive source,string directory, bool mailTest = false)
    {
        if(!mailTest) await TaiwanCompound(source,Path.Combine(directory,"tw-compound"));
        const int id=604580010;
        var definition=NativeItemCatalog.For(source).Get(id);
        string script=definition.Resource;
        // Third selectable period in the 85A skin record. Change its price and period in an isolated copy.
        var bytes=NativePvfFixture.ChangeAfter(source,script,"[avatar type select]",11,mailTest ? 0u : 2u);
        NativePvfFixture.ChangeAfter(source,script,"[avatar type select]",14,34,bytes);
        if (mailTest) NativePvfFixture.ChangeStringAfter(source, script, "[attach type]", 1, "[free]", bytes);
        string path=Path.Combine(directory,"avatar.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [script]=bytes });
        using var archive=new NativePvfArchive(path);
        var template=CharacterTemplates.Load(archive)[2];
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("avatar",20,1);
        if(store.Create(account,"Outfitter"u8.ToArray(),template)!=0) throw new InvalidDataException("时装夹具建角失败。");
        var role=store.Characters(account.Id).Single();
        store.CreditCeraWallet(account.Id,new(100,0,0),"avatar-fixture","isolated avatar purchase");
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        using var deadline=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        if (mailTest)
        {
            var recipient = store.Login("avatar-recipient",20,0);
            if (store.Create(recipient,"Recipient"u8.ToArray(),template) != 0) throw new InvalidDataException("Avatar recipient");
            var receiver = store.Characters(recipient.Id).Single();
            store.LoadCharacter(recipient.Id,receiver.Id,template,archive);
            store.PickupMonsterGold(account.Id,role.Id,template,archive,5000);
            await using var sender = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await sender.Login(account.Login); await sender.Select();
            using var order = new PacketWriter();
            order.U16(0); order.Byte(0); order.Byte(1); order.Byte(0); order.Byte(3); order.U32(4800010); order.Byte(0); order.Byte(0);
            await sender.Send(64,order.ToArray());
            if ((await sender.ReadUntil(1,64)).Body[0] != 1) throw new InvalidDataException("Avatar order");
            var before = store.LoadCharacter(account.Id,role.Id,template,archive).State;
            var outfit = before.Items.Single(i => i.Location == "avatar");
            using var send = new PacketWriter();
            send.Dstr(receiver.Name); send.U32(0); send.Byte(1); send.U16((ushort)outfit.Slot); send.U32(id);
            send.I32(1); send.Dstr("Outfit"u8.ToArray()); send.U32(0);
            byte[] frame = sender.Encode(94, send.ToArray());
            foreach (int attempt in new[] {1,2})
            {
                await sender.Write(frame);
                byte[] reply = (await sender.ReadUntil(1,94)).Body;
                if (reply[0] != 1) throw new InvalidDataException($"Avatar send {attempt}: {Convert.ToHexString(reply)}");
            }
            var after = store.LoadCharacter(account.Id,role.Id,template,archive).State;
            if (after.Items.Any(i => i.Location == "avatar") || before.Money - after.Money != 1000)
                throw new InvalidDataException("Avatar sender inventory or postage");
            await using var recipientClient = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await recipientClient.Login(recipient.Login); await recipientClient.Select();
            await recipientClient.Send(96, []); await recipientClient.ReadUntil(1,96);
            var list = new PacketReader(recipientClient.Seen.Last(p => p.Class == 0 && p.Id == 97).Body);
            if (list.Byte() != 1) throw new InvalidDataException("Mail package count");
            list.Byte(); int postal = list.I32(); list.Dstr(29);
            if (list.I32() != 0 || list.I32() != id || list.Byte() != 0 || list.I32() != 0)
                throw new InvalidDataException("Avatar package header");
            list.U16(); list.Byte(); list.I32(); list.Byte(); list.U16();
            list.I32(); list.Byte(); list.Byte(); list.Byte(); list.U16(); list.Byte();
            if (list.I32() != 30 || !list.Bytes(30).SequenceEqual(outfit.Avatar!.Sockets) ||
                list.I32() != 4 || list.U32() != outfit.Avatar.Expansion || list.I32() <= 0 || list.I32() != postal)
                throw new InvalidDataException("Avatar package socket and expansion");
            await recipientClient.Send(95,BitConverter.GetBytes(postal));
            if ((await recipientClient.ReadUntil(1,95)).Body[0] != 1) throw new InvalidDataException("Avatar claim");
            await recipientClient.Send(95,BitConverter.GetBytes(postal));
            if ((await recipientClient.ReadUntil(1,95)).Body[0] != 0) throw new InvalidDataException("Avatar duplicate claim");
            var received = store.LoadCharacter(recipient.Id,receiver.Id,template,archive).State.Items.Single(i => i.Location == "avatar");
            if (received.AdditionalInfo != outfit.AdditionalInfo || !received.Avatar!.Sockets.SequenceEqual(outfit.Avatar.Sockets) ||
                received.Durability != outfit.Durability || received.Avatar.ExpiresUtc != 0)
                throw new InvalidDataException("Stored avatar identity");
            Console.WriteLine("PASS cross-account permanent avatar purchase, postal transfer, socket preview, fee, replay, claim and durable identity");
            return;
        }
        async Task Move(NativeNetworkRecoverySelfTest.Client client,byte from,int a,byte to,int b)
        {
            using var w=new PacketWriter();w.Byte(from);w.U16((ushort)a);w.I32(id);w.I32(1);w.Byte(to);w.U16((ushort)b);
            w.I32(0);w.I32(0);w.Byte(0);w.Byte(0);
            await client.Send(19,w.ToArray());
            var result=await client.ReadUntil(1,19);
            if(result.Body[0]!=1)throw new InvalidDataException($"时装换位失败 {Convert.ToHexString(result.Body)}。{log}");
        }
        WorldState Reload()=>store.LoadCharacter(account.Id,role.Id,template,archive).State;
        using var rewardResources = new NativePvfResources(path,1);
        var clearRun = NativeNetworkRecoverySelfTest.CompletedLorien(rewardResources.Archive);
        NativeClearExperienceResult ClearReward()
        {
            var character = store.LoadCharacter(account.Id,role.Id,template,rewardResources.Archive);
            return NativeSoloClearPlan.ClearExperience(clearRun,character,channel,rewardResources,store.MonsterRewards,
                store.ClearRewardEvents,store.CharacterManage(account.Id,rewardResources.CharacterManage),1,0,0);
        }
        var ordinaryReward = ClearReward();
        int key;
        await using(var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
        {
            await client.Login(account.Login);await client.Select();
            using var w=new PacketWriter();w.U16(0);w.Byte(0);w.Byte(1);w.Byte(0);w.Byte(3);w.U32(4800010);w.Byte(0);w.Byte(0);
            var frame=client.Encode(64,w.ToArray());await client.Write(frame);
            var receipt=await client.ReadUntil(1,64);
            if(receipt.Body[0]!=1) throw new InvalidDataException($"时装购物被拒 {Convert.ToHexString(receipt.Body)}。{log}");
            var change=client.Seen.LastOrDefault(p=>p.Class==0 && p.Id==14 && p.Body[0]==1);
            if(change==null)throw new InvalidDataException("购买后没有独立时装栏更新。");
            var r=new PacketReader(change.Body);r.Byte();
            if(r.U16()!=1 || r.U16()!=0 || r.I32()!=id || r.I32() is <172700 or >172800)
                throw new InvalidDataException("差量的时装期限或槽位错误。");
            await client.Write(frame);await client.ReadUntil(1,64);
            var owned=Reload().Items.Single(i=>i.Location=="avatar"); key=owned.AdditionalInfo;
            if(key<=0 || owned.Avatar?.Sockets.Length!=30 || store.GetCeraWallet(account.Id).Cera!=66)
                throw new InvalidDataException("时装实例或计价错误。");
            await Move(client,1,0,3,8);
            var wornReward = ClearReward();
            uint expected = Math.Max(1u,(uint)(ordinaryReward.BaseAfterDeathPenalty * (double)0.02f));
            if (ordinaryReward.Components[3] != 0 || wornReward.Components[3] != expected || wornReward.Total != ordinaryReward.Total + expected)
                throw new InvalidDataException("单人通关时装经验与原生结算明细不一致。");
            if(Reload().Items.Single(i=>i.Location=="equipment" && i.Slot==8).AdditionalInfo!=key)
                throw new InvalidDataException("穿戴后时装实例变化。");
        }
        await using var again=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await again.Login(account.Login);await again.Select();
        await Move(again,3,8,1,4);await Move(again,1,4,1,7);
        if (ClearReward().Total != ordinaryReward.Total) throw new InvalidDataException("卸下时装后通关经验未恢复。");
        Console.WriteLine("PASS solo Lorien clear EXP: original avatar slot equipped and unequipped through CMD19, total and avatar component matched");
        if(Reload().Items.Single(i=>i.Location=="avatar") is not { Slot:7 } final || final.AdditionalInfo!=key ||
            store.Characters(account.Id)[0].EquipmentView.Any(e=>e.Slot==8))
            throw new InvalidDataException("卸下或重登后的时装与角色外观不一致。");
        Console.WriteLine("PASS native avatar price and duration, cash checkout replay, avatar slot, equip, reconnect, unequip and move");
        async Task<byte[]> Draw(byte[] frame)
        {
            int mark=again.Seen.Count;
            await again.Write(frame);await again.Send(439,[]);await again.ReadUntil(1,439);
            return again.Seen.Skip(mark).SingleOrDefault(p=>p.Class==1 && p.Id==657)?.Body
                ?? throw new InvalidDataException("时装轮盘 CMD657 没有答复");
        }
        if(!(await Draw(again.Encode(657,[11,0]))).AsSpan().StartsWith(new byte[]{0,22}))
            throw new InvalidDataException("时装轮盘无币未拒绝");
        using var dbRoll=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
        dbRoll.Open();
        void Execute(string sql)
        {
            using var cmd=dbRoll.CreateCommand();cmd.CommandText=sql;
            cmd.Parameters.AddWithValue("$id",account.Id);cmd.ExecuteNonQuery();
        }
        Execute("INSERT INTO member_avatar_coin VALUES($id,2)");
        Execute("CREATE TRIGGER fail_roll BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'roll fault'); END");
        var drawFrame=again.Encode(657,[11,0]);
        if(!(await Draw(drawFrame)).AsSpan().StartsWith(new byte[]{0,1}) ||
            store.AvatarCoins(account.Id)!=2 || Reload().Items.Count(i=>i.Location=="avatar")!=1)
            throw new InvalidDataException("轮盘写库失败没有同时回滚时装和币");
        Execute("DROP TRIGGER fail_roll");
        int start=again.Seen.Count;
        var ack=await Draw(drawFrame);
        var state=Reload();
        var prize=state.Items.Single(i=>i.Location=="avatar" && i.Slot==0);
        var messages=again.Seen.Skip(start).Where(p=>p.Class==0 && p.Id==14 && p.Body[0]==1 || p.Class==1 && p.Id is 658 or 657).ToArray();
        var hat=NativeItemCatalog.For(archive).Get(prize.ItemId);
        if(messages.Length!=3 || messages[0].Id!=14 || messages[1].Id!=658 || messages[2].Id!=657 ||
            !messages[0].Body.AsSpan().StartsWith(WorldPackets.AvatarList(state,0)) ||
            !messages[1].Body.AsSpan().StartsWith(LobbyPackets.AvatarCoinResult(1)) ||
            !ack.AsSpan().StartsWith(new byte[]{1,0,0,(byte)prize.Durability,0,0}) || prize.Avatar?.ExpiresUtc!=0 ||
            hat.EquipmentSlot!=0 || !hat.UsableJobs.Contains(11) || !hat.Avatar!.AbilityKeys.Contains((byte)prize.Durability))
            throw new InvalidDataException("轮盘时装、属性、顺序或余额错误");
        await again.Write(drawFrame);await again.Send(439,[]);await again.ReadUntil(1,439);
        if(store.AvatarCoins(account.Id)!=1 || Reload().Items.Count(i=>i.Location=="avatar")!=2)
            throw new InvalidDataException("轮盘重放重复扣费");
        const string wheel=NativeCeraCatalog.AvatarRoulettePath;
        var rules=NativePvfFixture.ChangeAfter(source,wheel,"[normal avatar rate]",1,0);
        string update=Path.Combine(directory,"wheel-update.pvf");
        NativePvfFixture.Write(source,update,new Dictionary<string,byte[]> { [script]=bytes,[wheel]=rules });
        for(byte job=0;job<NativeJobIds.Count;job++)
            for(byte part=0;part<9;part++)
            {
                var sampled=rewardResources.AvatarRoulette.Pick(new(job,part));
                if(sampled.Item.EquipmentSlot!=part || !sampled.Item.Avatar!.AbilityKeys.Contains(sampled.Ability))
                    throw new InvalidDataException($"轮盘职业 {job} 部位 {part} 的时装或属性错误");
            }
        rewardResources.Dispose();archive.Dispose();File.Move(update,path,true);
        var coatAck=await Draw(again.Encode(657,[9,3]));
        var updated=store.LoadCharacter(account.Id,role.Id,template,source).State;
        var coat=updated.Items.Single(i=>i.Location=="avatar" && i.Slot==1);
        var coatDef=NativeItemCatalog.For(source).Get(coat.ItemId).Avatar!;
        if(coatAck[0]!=1 || coat.ItemId is not (601500100 or 601500101) || store.AvatarCoins(account.Id)!=0 ||
            coatDef.SkillJobs[coatAck[3]]!="[demonic swordman]" || coat.Avatar!.Sockets[0]!=4 || coat.Avatar.Sockets[6]!=4)
            throw new InvalidDataException("轮盘热更新后上级上衣的职业或徽章孔错误");
        var occupied=updated.Items.Where(i=>i.Location=="avatar").Select(i=>i.Slot).ToHashSet();
        var rest=Enumerable.Range(0,105).Where(slot=>!occupied.Contains(slot)).Select(slot=>prize with {Slot=slot,AdditionalInfo=1000+slot});
        using(var fill=dbRoll.CreateCommand())
        {
            fill.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$role";
            fill.Parameters.AddWithValue("$role",role.Id);
            fill.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(updated with {Items=[..updated.Items,..rest]}));
            if(fill.ExecuteNonQuery()!=1) throw new InvalidDataException("轮盘满包夹具写入失败");
        }
        Execute("UPDATE member_avatar_coin SET avatar_coin=1 WHERE m_id=$id");
        if(!(await Draw(again.Encode(657,[0,0]))).AsSpan().StartsWith(new byte[]{0,4}) || store.AvatarCoins(account.Id)!=1)
            throw new InvalidDataException("轮盘满包未拒绝或错误扣币");
        Console.WriteLine("PASS avatar roulette: coin refusal, atomic rollback, 12 jobs x 9 parts, packet order, replay, hot upper pool, job 9 coat, sockets and capacity");
        var wrongJob=NativePvfFixture.ChangeAfter(source,wheel,"[swordman]",1,612550038);
        NativePvfFixture.Write(source,update,new Dictionary<string,byte[]> { [wheel]=wrongJob });
        using var invalid=new NativePvfArchive(update);
        bool refused=false;
        try { _=new NativeAvatarRoulette(invalid); }
        catch(InvalidDataException e) when(e.Message.Contains("612550038")) { refused=true; }
        if(!refused) throw new InvalidDataException("轮盘错误职业的时装未在候选快照解析期拒绝");
        Console.WriteLine("PASS avatar roulette: incompatible award rejected before publication");
    }

    private static async Task TaiwanCompound(NativePvfArchive source,string directory)
    {
        Directory.CreateDirectory(directory);
        const string job="etc/tw_compoundavatar_swordman.etc";
        string live=Path.Combine(directory,"compound.pvf"),dbPath=Path.Combine(directory,"native85.db");
        var raw=NativePvfFixture.ChangeAfter(source,job,"[rare rate]",2,0);
        NativePvfFixture.ChangeAfter(source,job,"[upper rare rate]",2,0,raw);
        const string parameters="etc/serverparameter.etc";
        var modifiers=NativePvfFixture.ChangeAfter(source,parameters,"[upper bind cube rate bonus]",1,0);
        NativePvfFixture.ChangeAfter(source,parameters,"[master bind cube rate bonus]",1,0,modifiers);
        string selectedHat=NativeItemCatalog.For(source).Get(601550023).Resource;
        var changes=new Dictionary<string,byte[]>{[job]=raw,[parameters]=modifiers,
            [selectedHat]=NativePvfFixture.ChangeAfter(source,selectedHat,"[avatar select ability]",1,97)};
        NativePvfFixture.Write(source,live,changes);
        using var archive=new NativePvfArchive(live);
        var catalog=NativeItemCatalog.For(source);
        var template=CharacterTemplates.Load(source)[0];
        var store=new LocalStore(dbPath);var account=store.Login("merge",20,1);
        if(store.Create(account,"Merge"u8.ToArray(),template)!=0) throw new InvalidDataException("合成建角失败");
        var role=store.Characters(account.Id).Single();
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,source).State;
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=dbPath}.ToString());db.Open();
        using var trace=new StringWriter();using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await using var host=new ServerHost(archive,directory,trace,compoundSeedForTest:5489);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,ChannelCatalog.Enabled(source).Single(c=>c.ChannelId==11),timeout.Token);
        await client.Login(account.Login);await client.Select();
        async Task Merge(int cube,byte kind,int input,int target,int expected,bool bonus=false)
        {
            var before=Load();
            var left=new WorldItem("avatar",0,input,1,0){AdditionalInfo=401,Avatar=new(0,new byte[30],0,false)};
            var right=left with {Slot=1,ItemId=input+1,AdditionalInfo=402};
            var token=NativeItemFactory.Standalone.CreateDefault(catalog.Get(cube),1,3) with {Location="main",Slot=3};
            using var cmd=db.CreateCommand();
            cmd.CommandText="UPDATE character_world_state SET document=$doc WHERE character_id=$id";
            var staged=before with {Items=[..before.Items.Where(i=>i.Location!="avatar" && !(i.Location=="main" && i.Slot==3)),left,right,token]};
            cmd.Parameters.AddWithValue("$doc",JsonSerializer.Serialize(staged));cmd.Parameters.AddWithValue("$id",role.Id);
            if(cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("合成夹具写入失败");
            using var w=new PacketWriter();w.U16(3);w.U16(0);w.I32(input);w.U16(1);w.I32(input+1);
            w.I32(target);w.U16(target==601550023 ? (ushort)97 : (ushort)0);w.Byte(target==1 ? (byte)1 : (byte)0);w.Byte(kind);
            if(target==601550023 && !bonus)
            {
                async Task Refused(byte[] request,byte error)
                {
                    await client.Send(99,request);
                    var refused=(await client.ReadUntil(1,99)).Body;
                    var remaining=Load();
                    if(!refused.AsSpan().StartsWith(new byte[]{0,error}) ||
                        !remaining.Items.Any(i=>i.ItemId==cube) || remaining.Items.Count(i=>i.Location=="avatar")!=2 ||
                        !remaining.Items.Any(i=>i.AdditionalInfo==401) || !remaining.Items.Any(i=>i.AdditionalInfo==402))
                        throw new InvalidDataException($"时装合成拒绝或回滚失败，期望 {error} 实际 {Convert.ToHexString(refused)}");
                }
                byte[] invalid=w.ToArray();invalid[18]=0;
                await Refused(invalid,17);
                BitConverter.GetBytes(601550095).CopyTo(invalid,14);
                await Refused(invalid,1);
                cmd.CommandText="CREATE TRIGGER merge_fault BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'merge'); END";
                cmd.ExecuteNonQuery();
                await Refused(w.ToArray(),17);
                cmd.CommandText="DROP TRIGGER merge_fault";cmd.ExecuteNonQuery();
            }
            var frame=client.Encode(99,w.ToArray());
            int mark=client.Seen.Count;
            await client.Write(frame);
            var reply=new PacketReader((await client.ReadUntil(1,99)).Body);
            if(reply.Byte()!=1) throw new InvalidDataException($"合成器 {cube}/{kind} 拒绝合法合成 {reply.Byte()}");
            if(reply.Byte()!=3) throw new InvalidDataException("合成扣料条数");
            for(int n=0;n<3;n++){_=reply.Byte();_=reply.U16();_=reply.I32();}
            int slot=reply.U16(),shown=reply.I32();
            await client.Write(frame);await client.Send(439,[]);await client.ReadUntil(1,439);
            var final=Load();var outfits=final.Items.Where(i=>i.Location=="avatar").OrderBy(i=>i.Slot).ToArray();
            if(outfits.Length!=(bonus ? 2 : 1) || catalog.Get(outfits[0].ItemId).Grade!=expected ||
                target!=1 && outfits[0].ItemId!=target || target==601550023 && outfits[0].Durability!=97 || final.Items.Any(i=>i.ItemId==cube) ||
                outfits[^1].Slot!=slot || outfits[^1].ItemId!=shown || bonus && shown is not (601550095 or 601550078) ||
                client.Seen.Skip(mark).Count(p=>p.Class==1 && p.Id==99)!=1 ||
                !client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==13 && p.Body.AsSpan().StartsWith(WorldPackets.AvatarList(final))))
                throw new InvalidDataException($"合成器 {cube}/{kind} 主结果应为品级 {expected}，额外稀有={bonus}，实际 {string.Join(',',outfits.Select(i=>i.ItemId))}");
        }
        await Merge(21,0,601550000,1,1);
        await Merge(21,0,601550009,601550023,2);
        await Merge(899,1,601550009,1,2);
        await Merge(690001103,1,601550009,1,2);
        await Merge(10000863,5,601550000,1,1);
        await Merge(2660418,3,601550000,1,1);
        await Merge(2660548,4,601550000,1,3);
        Console.WriteLine("PASS TW compound: six catalysts, no rare at zero, exact selection, ancient rare and replay");
        NativePvfFixture.ChangeAfter(source,job,"[upper rare rate]",2,10000,raw);
        string update=Path.Combine(directory,"bonus.pvf");
        NativePvfFixture.Write(source,update,changes);archive.Dispose();File.Move(update,live,true);
        await Merge(21,0,601550009,601550023,2,true);
        Console.WriteLine("PASS TW compound: hot bonus rate, main outfit plus rare/clone, displayed slot and inventory refresh");
    }
}
