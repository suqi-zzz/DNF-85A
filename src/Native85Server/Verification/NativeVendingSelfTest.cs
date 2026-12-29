using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeVendingSelfTest
{
    internal static void EffectBonuses(NativePvfArchive source,string directory)
    {
        using var settings=new NativePvfResources(source.Path,1);
        var archive=settings.Archive;
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var buyer=store.Login("black-diamond",20,1);
        var starter=settings.Templates[0];
        Check(store.Create(buyer,"DiamondVip"u8.ToArray(),starter)==0);
        var vip=store.Characters(buyer.Id).Single();
        var offer=NativeCeraCatalog.For(archive).Goods[10207];
        Check(offer.Gold==1 && offer.Cera==0);
        var funded=store.PickupMonsterGold(buyer.Id,vip.Id,starter,archive,offer.Gold);
        NativeCeraBuyRequest order=new(0,0,[],[new(0,0,10207,[],[])]);
        var purchase=store.BuyCeraItems(buyer.Id,vip.Id,starter,archive,order,"diamond");
        if(purchase.Lines.Single().Error!=0) throw new InvalidDataException($"10207 checkout error {purchase.Lines.Single().Error}");
        Check(store.BuyCeraItems(buyer.Id,vip.Id,starter,archive,order,"diamond").Replayed);
        Check(purchase.ActivatedContracts.SingleOrDefault() is {Type:12,Seconds:2592000} &&
            purchase.Loaded.State.Items.All(i=>i.ItemId!=690017004) && purchase.Wallet.Cera==0 &&
            purchase.Loaded.State.Money==funded.Loaded.State.Money-offer.Gold);
        var vipState=store.LoadCharacter(buyer.Id,vip.Id,starter,archive);
        Check(vipState.Character.PcRoomUntil==purchase.Loaded.Character.PcRoomUntil && vipState.State.Items.All(i=>i.ItemId!=690017004) &&
            vipState.State.MaximumFatigue==188 && vipState.Character.InventoryPercent==20);
        var gift=store.PickupMonsterStackable(buyer.Id,vip.Id,starter,archive,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(archive).Get(690017004),1,0));
        var used=store.OpenBooster(vip,settings,(ushort)gift.DestinationSlot,true,new Dictionary<int,long>(),BitConverter.GetBytes(gift.DestinationSlot));
        Check(used.Error==0 && used.Owner!.Character.PcRoomUntil==vipState.Character.PcRoomUntil+2592000);
        Console.WriteLine("PASS 10207 direct 30-day activation, replay, reload and legacy box renewal");
        foreach(var (reward,days) in new[]{(3017951,1),(690017004,30)})
        {
            var prior=store.LoadCharacter(buyer.Id,vip.Id,starter,archive).Character.PcRoomUntil;
            Check(store.GmMailItem(vip,settings,reward));
            long epoch=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var mail=store.MailPage(buyer.Id,vip.Id,epoch,new(),false).Rows.Single(m=>m.Item?.ItemId==reward);
            var claim=store.ClaimMail(buyer.Id,vip.Id,starter,archive,(uint)mail.Id,epoch);
            Check(claim.Error==0 && claim.Loaded.Character.PcRoomUntil==prior+days*86400 &&
                claim.Loaded.State.Items.All(i=>i.ItemId!=reward) && store.ClaimMail(buyer.Id,vip.Id,starter,archive,(uint)mail.Id,epoch).Error!=0);
            Check(store.LoadCharacter(buyer.Id,vip.Id,starter,archive).Character.PcRoomUntil==prior+days*86400);
        }
        Console.WriteLine("PASS contract mail direct and boxed, repeated claim and reload");
        var recipient=store.Login("gift-terms",20,1);
        Check(store.Create(recipient,"GiftTerms"u8.ToArray(),starter)==0);
        var other=store.Characters(recipient.Id).Single();
        store.LoadCharacter(recipient.Id,other.Id,starter,archive);
        var offers=NativeCeraCatalog.For(archive);
        var term=offers.Goods.Values.First(g=>g.Group==9 && !g.GiftDisallowed && g.Sticker!=99 &&
            g.Cera==0 && g.Mileage==0 && g.WinPoint==0 && g.Gold>0 && offers.Contracts.GetValueOrDefault(g.ItemId)?.Type==92);
        var credit=store.PickupMonsterGold(buyer.Id,vip.Id,starter,archive,term.Gold);
        var giftRequest=new NativeCeraBuyRequest(0,1,other.Name,[new(0,0,term.GoodsNo,[],[])]);
        var sent=store.BuyCeraItems(buyer.Id,vip.Id,starter,archive,giftRequest,"gift-terms");
        if(sent.GiftDelivery?.Character.Id!=other.Id)
            throw new InvalidDataException($"contract gift {term.GoodsNo} rejected recipient={sent.RecipientError} error={sent.Lines.FirstOrDefault()?.Error}");
        Check(sent.Loaded.State.Money==credit.Loaded.State.Money-term.Gold && sent.ActivatedContracts.Count==0 &&
            store.BuyCeraItems(buyer.Id,vip.Id,starter,archive,giftRequest,"gift-terms").Replayed);
        long sentAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        Check(store.ActiveContracts(recipient.Id,sentAt).Count==0);
        var parcel=store.MailPage(recipient.Id,other.Id,sentAt,new(),false).Rows.Single(m=>m.Item?.ItemId==term.ItemId);
        var received=store.ClaimMail(recipient.Id,other.Id,starter,archive,(uint)parcel.Id,sentAt);
        Check(received.Error==0 && received.ActivatedContracts.Single().Type==92 &&
            store.ActiveContracts(recipient.Id,sentAt).Single().Seconds==offers.Contracts[term.ItemId].Days*term.Count*86400 &&
            store.ClaimMail(recipient.Id,other.Id,starter,archive,(uint)parcel.Id,sentAt).Error!=0);
        Console.WriteLine("PASS contract gift: debit once, recipient-only activation on claim, no duplicate mail or term");
        var account=store.Login("aura-bonus",20,1);
        var template=settings.Templates[0];
        Check(store.Create(account,"AuraBonus"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        var owner=store.LoadCharacter(account.Id,role.Id,template,archive);
        var channel=settings.Channels.First(c=>c.ChannelId==11);
        var run=NativeNetworkRecoverySelfTest.CompletedLorien(archive);
        var report=new PlayResultReport(0,0,[(0,0,95)],95,1,0,new int[5],0);
        var result=NativeDungeonResult.FromCompletedRun(run,settings.Ranks,report);
        using var effects=new NativeChannelEffects(TimeProvider.System,_=>{});
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var effectItem=NativeItemCatalog.For(archive).Get(7451);
        var experience=NativeGlobalEffectRule.Read(archive,effectItem).Single();
        effects.Reserve([experience,new(1,1.5f,60),new(4,2f,60),new(3,1.0625f,60)],role.Name,now-6);
        var plan=new NativeSoloClearPlan(report,0);
        var currentPc=store.GmPcRoomDay(role,settings);
        uint Weight(LoadedCharacter player,NativePvfResources rules,bool revised=false)=>
            BitConverter.ToUInt32(WorldPackets.Detail(player,1,display:new(false,revised ? 1 : null),archive:rules.Archive),13+58);
        uint basis=BitConverter.ToUInt32(owner.State.Stats,58);
        Check(basis>0 && Weight(currentPc,settings)==basis+basis*20/100 && Weight(currentPc,settings,true)==basis);
        Check(BitConverter.ToUInt32(currentPc.State.Stats,58)==basis);
        var currentReward=plan.GenerateMember(run,result,currentPc,channel,settings,store.MonsterRewards,store.ClearRewardEvents,
            store.CharacterManage(account.Id,settings.CharacterManage),1,pcRoom:currentPc.Character.PcRoomUntil>now);
        Check(currentReward.Special is {Gold:0});
        NativeClearExperienceResult Award(float rate) => plan.GenerateMember(run,result,owner,channel,settings,
            store.MonsterRewards,store.ClearRewardEvents,store.CharacterManage(account.Id,settings.CharacterManage),1,
            globalExperience:rate).Experience;
        var ordinary=Award(0);
        Check(currentPc.State.MaximumFatigue==188 && currentPc.Character.AdvantageExperience==5 &&
            currentReward.Experience.Components[6]==ordinary.BaseAfterDeathPenalty/20 &&
            currentReward.Experience.Total==ordinary.Total+ordinary.BaseAfterDeathPenalty/20);
        const string premium="etc/premiumlist_new.etc";
        var entries=archive.Tokens(premium);
        int lastType=Enumerable.Range(0,entries.Count-1).Last(i=>entries[i].Text=="[type]" && entries[i+1].Integer==12);
        var revised=archive.Read(premium);
        foreach(var (tag,rate) in new[]{("[fatigue]",50u),("[exp]",10u),("[inventory limit]",35u)})
        {
            int field=Enumerable.Range(lastType,entries.Count-lastType).First(i=>entries[i].Text==tag);
            NativePvfFixture.ChangeToken(archive,premium,entries[field+1],rate,revised);
        }
        string updatedPath=Path.Combine(directory,"pc-benefits.pvf");
        NativePvfFixture.Write(archive,updatedPath,new Dictionary<string,byte[]>{[premium]=revised});
        using(var updated=new NativePvfResources(updatedPath,2))
        {
            var gmPc=store.RefreshContractSkills(role,updated);
            Check(Weight(gmPc,updated)==basis+basis*35/100);
            var updatedRun=NativeNetworkRecoverySelfTest.CompletedLorien(updated.Archive);
            var pcReward=plan.GenerateMember(updatedRun,NativeDungeonResult.FromCompletedRun(updatedRun,updated.Ranks,report),
                gmPc,channel,updated,store.MonsterRewards,store.ClearRewardEvents,
                store.CharacterManage(account.Id,updated.CharacterManage),1,pcRoom:gmPc.Character.PcRoomUntil>now);
            Check(gmPc.State.MaximumFatigue==234 && store.LoadCharacter(account.Id,role.Id,template,updated.Archive).State.MaximumFatigue==234);
            Check(pcReward.Experience.Components[6]==ordinary.BaseAfterDeathPenalty/10 &&
                pcReward.Experience.Total==ordinary.Total+ordinary.BaseAfterDeathPenalty/10);
            Console.WriteLine($"PASS PC room fatigue 188/234 and clear EXP 5/10, PVF {updated.Archive.ContentHash}");
        }
        Check(store.RefreshContractSkills(role,settings).State.MaximumFatigue==188);
        var afterExpiry=new LocalStore(Path.Combine(directory,"native85.db"),
            new NativeNetworkRecoverySelfTest.ManualTime(currentPc.Character.PcRoomUntil*1000));
        var expired=afterExpiry.RefreshContractSkills(role,settings);
        Check(Weight(expired,settings)==basis);
        Check(expired.Character.PcRoomUntil==0 && expired.Character.AdvantageExperience==0 &&
            expired.State.MaximumFatigue==owner.State.MaximumFatigue && expired.State.Fatigue==owner.State.Fatigue);
        Console.WriteLine("PASS PC room expiration restores base fatigue and removes EXP bonus");
        NativeClearExperienceResult EventAward(LoadedCharacter character)=>plan.GenerateMember(
            run,result,character,channel,settings,store.MonsterRewards,store.ClearRewardEvents,
            store.CharacterManage(account.Id,settings.CharacterManage),1,pcRoom:character.Character.PcRoomUntil>now).Experience;
        Check(EventAward(currentPc).Total==currentReward.Experience.Total && EventAward(owner).Total==ordinary.Total);
        int TowerExp(int id)=>DeathTowerReward.GeneratePrizes(settings,currentPc,settings.Dungeons.Get(id),
            0,0,0,0,1000,1000000,store.ClearRewardEvents,channel,store.CharacterManage(account.Id,settings.CharacterManage),now).Experience;
        int towerBase=TowerExp(11000),altarBase=TowerExp(11006);
        Check(store.GmSetEvent(8,true,150,0));
        var pcBonus=EventAward(currentPc);
        Check(pcBonus.EventType==2 && pcBonus.Components[4]==pcBonus.BaseAfterDeathPenalty*3/2 &&
            pcBonus.Total==currentReward.Experience.Total+pcBonus.Components[4]);
        Check(EventAward(owner).Total==ordinary.Total && EventAward(expired).EventType==0);
        Check(TowerExp(11000)==towerBase+1000 && TowerExp(11006)==altarBase+1000);
        Check(store.GmSetEvent(3,true,50,0));
        Check(EventAward(owner).EventType==1 && EventAward(currentPc).Total==pcBonus.Total);
        Check(store.GmSetEvent(8,false,0,0) && EventAward(currentPc).EventType==1);
        Check(store.GmSetEvent(3,false,0,0) && EventAward(currentPc).Total==currentReward.Experience.Total);
        Check(settings.GameMasterCommands.TryParse("startevent 8",out var op,out int ev,out int pcRate,out _) &&
            op==NativeGmOperation.StartEvent && ev==8 && pcRate==100);
        Check(settings.GameMasterCommands.TryParse("startevent 8 0 0",out _,out _,out int zero,out _) && zero==0);
        Console.WriteLine("PASS event 8: PC only, normal 150%, tower/altar whole multiplier, precedence, expiry and stop");
        var enhanced=Award(effects.Value(2));
        Check(enhanced.BaseAfterDeathPenalty>0 && enhanced.EventType==4 &&
            enhanced.Total==ordinary.Total+(uint)(enhanced.BaseAfterDeathPenalty*experience.Value));
        Check(effects.MonsterDropRate(1)==300 && effects.MonsterDropRate(2)==100);
        var catalog=NativeItemCatalog.For(archive);
        var sword=catalog.Get(101000042);
        var upgrade=NativeEquipmentUpgradeRules.For(archive);
        var step=upgrade.Steps.Select((s,lv)=>(s,lv)).First(pair=>pair.lv<10 && pair.s.FailureProbability>6250 &&
            pair.s.MaterialCount>0);
        var material=catalog.Get(step.s.MaterialItemId);
        var target=NativeItemFactory.Standalone.CreateDefault(sword,1,9) with {Attributes=(byte)step.lv};
        int materialSlot=material.StorageSlots(owner.State.InventoryCapacity).First(n=>!owner.State.Items.Any(i=>i.Location=="main" && i.Slot==n));
        var stack=NativeItemFactory.Standalone.CreateDefault(material,step.s.MaterialCount,materialSlot);
        var state=owner.State with {Money=2000000,Items=[..owner.State.Items,target,stack]};
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=Path.Combine(directory,"native85.db")}.ToString());
        db.Open(); using var setup=db.CreateCommand();
        setup.CommandText="UPDATE character_world_state SET document=$s WHERE character_id=$id";
        setup.Parameters.AddWithValue("$s",System.Text.Json.JsonSerializer.Serialize(state)); setup.Parameters.AddWithValue("$id",role.Id);
        setup.ExecuteNonQuery();
        var request=new NativeUpgradeRequest(0,9,(uint)sword.Id,(short)materialSlot,ushort.MaxValue,[]);
        uint draw=(uint)(step.s.FailureProbability-6250);
        var changed=store.UpgradeEquipment(account.Id,role.Id,template,archive,request,_=>draw,effects.Value(3));
        Check(changed.Error==0 && (changed.Loaded.State.Items.Single(i=>i.Location=="main" && i.Slot==9).Attributes & 31)==step.lv+1);
        Console.WriteLine($"PASS channel effect business: Lorien clear EXP {ordinary.Total}->{enhanced.Total}, drop rate 100->300 and PVF upgrade failure threshold {step.s.FailureProbability}->{draw}");
        var mob=run.Scene.Monsters.Values.SelectMany(m=>m).First(m=>m.Team==100 && m.Kind==0);
        var seats=new[]{(account.Id,role.Id,role.Job),(buyer.Id,vip.Id,vip.Job)};
        NativeHuntingExperience Hunt()=>store.AwardMonsterKill(seats,settings,run.Scene,mob,false)[0].Award;
        NativeClearExperienceResult Party()=>NativeSoloClearPlan.ClearExperience(run,currentPc,channel,settings,
            store.MonsterRewards,store.ClearRewardEvents,store.CharacterManage(account.Id,settings.CharacterManage),2,0,0,true);
        var baseHunt=Hunt();
        var baseParty=Party();
        Check(settings.GameMasterCommands.TryParse("startevent 24 50",out _,out var eventId,out var points,out _) &&
            eventId==24 && points==50 && store.GmSetEvent(eventId,true,points,0));
        var bonusHunt=Hunt();
        var bonusParty=Party();
        var expContext=run.Kills.ExperienceContext(run.Scene.BasisLevel,currentPc.Character.Level,2,run.Scene.Difficulty,0.5f,false);
        uint expected=settings.Economy.BaseClearExperience(settings.Dungeons.Get(run.Scene.DungeonId),store.MonsterRewards,expContext);
        if(bonusParty.BaseAfterDeathPenalty!=expected || bonusHunt.Total<=baseHunt.Total)
            throw new InvalidDataException($"活动 24 双人基础通关应为 {expected}，实际 {bonusParty.BaseAfterDeathPenalty}，击杀 {baseHunt.Total}→{bonusHunt.Total}");
        Check(bonusParty.Components[2]==expected-(uint)(expected/(settings.Economy.PartyWeight(2)+0.5)) &&
            EventAward(currentPc).Total==currentReward.Experience.Total);
        Check(store.GmSetEvent(24,false,0,0) && Hunt()==baseHunt && Party().Total==baseParty.Total);
        Check(!settings.GameMasterCommands.TryParse("startevent 24 65536",out _,out _,out _,out _));
        Console.WriteLine($"PASS event 24: hunt {baseHunt.Total}->{bonusHunt.Total}, clear {baseParty.BaseAfterDeathPenalty}->{expected}, solo unchanged and stop");
    }

    internal static async Task GlobalEffects(NativePvfArchive source,string directory)
    {
        const int aura=7451;
        const string table="etc/pcroom.vm";
        string effect=NativeItemCatalog.For(source).Get(aura).Resource;
        var tokens=source.Tokens(table);
        int first=NativePvfSections.FindUnique(tokens,table,"[output]")+1;
        int material=tokens[NativePvfSections.FindUnique(tokens,table,"[material]")+1].ScanInt(table);
        var pool=NativePvfFixture.ChangeToken(source,table,tokens[first],aura);
        for(int at=first;at<tokens.Count && tokens[at].Type!=5;at+=4)
            NativePvfFixture.ChangeToken(source,table,tokens[at+1],at==first ? 1u : 0u,pool);
        var config=NativePvfFixture.ChangeAfter(source,effect,"[int data]",2,12500);
        NativePvfFixture.ChangeAfter(source,effect,"[int data]",3,3,config);
        string path=Path.Combine(directory,"channel-effects.pvf");
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [table]=pool,[effect]=config });
        using var archive=new NativePvfArchive(path);
        var template=CharacterTemplates.Load(archive)[0];
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        using var log=new StringWriter(); await using var host=new ServerHost(archive,directory,log);
        using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(50));
        var channels=ChannelCatalog.Enabled(archive);
        var channel=channels.Single(c=>c.ChannelId==11);
        async Task<(NativeNetworkRecoverySelfTest.Client Client,LocalAccount Account)> Connect(string name,ChannelDefinition ch)
        {
            var account=store.Login(name,20,1);
            Check(store.Create(account,System.Text.Encoding.ASCII.GetBytes(name),template)==0);
            var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,ch,deadline.Token);
            await client.Login(account.Login); await client.Select(); return (client,account);
        }
        var buyer=await Connect("AuraBuyer",channel); await using var firstClient=buyer.Client;
        var listener=await Connect("AuraPeer",channel); await using var peer=listener.Client;
        var elsewhere=await Connect("AuraOther",channels.Single(c=>c.ChannelId==12)); await using var other=elsewhere.Client;
        var role=store.Characters(buyer.Account.Id).Single();
        var seed=store.PickupMonsterStackable(buyer.Account.Id,role.Id,template,archive,
            new("ground",0,material,2,0,true,NativeItemCatalog.For(archive).Get(material).StackLimit));
        Check(seed.Error==0);
        using var request=new PacketWriter(); request.U32(1); request.U32(1); request.U16((ushort)seed.DestinationSlot);
        await firstClient.Send(215,request.ToArray());
        var granted=new PacketReader((await firstClient.ReadUntil(1,215)).Body);
        Check(granted.Byte()==1 && granted.U16()==seed.DestinationSlot && granted.I32()==1 && granted.I32()==aura);
        await firstClient.Send(215,request.ToArray());
        Check((await firstClient.ReadUntil(1,215)).Body[1]==1);
        async Task<uint> Notice(bool active)
        {
            var r=new PacketReader((await peer.ReadUntil(0,181)).Body);
            Check(r.Byte()==(active ? 1 : 0) && r.I32()==1 && r.I32()==2 && r.I32()==12500 &&
                r.Dstr(29).SequenceEqual("AuraBuyer"u8));
            return r.U32();
        }
        uint expires=await Notice(true); Check(expires==await Notice(false));
        await other.Send(439,[]); await other.ReadUntil(1,439);
        Check(!other.Seen.Any(p=>p.Class==0 && p.Id==181));
        var saved=store.LoadCharacter(buyer.Account.Id,role.Id,template,archive).State;
        Check(saved.Items.Single(i=>i.ItemId==material).Count==1 && !saved.Items.Any(i=>i.ItemId==aura));
        Console.WriteLine("PASS global effects: vending award, reserved reroll, PVF value/duration, channel-local activation and timeout");
    }

    internal static async Task Crane(NativePvfArchive source,string directory)
    {
        const string script = "etc/craneminigameitem.etc";
        string path = Path.Combine(directory,"crane.pvf");
        var tokens = source.Tokens(script);
        var data = source.Read(script);
        void First(string tag,int offset,uint value)
        {
            int pos = Enumerable.Range(0,tokens.Count).First(i => tokens[i].Text == tag);
            NativePvfFixture.ChangeToken(source,script,tokens[pos+offset],value,data);
        }
        First("[item]",1,3055); First("[cnt]",1,6); First("[pickRatio]",1,100); First("[material]",2,2);
        const int weapon=29154;
        var prizes=Enumerable.Range(0,tokens.Count).Where(i=>tokens[i].Text=="[item]").ToArray();
        short weaponIndex=checked((short)Array.FindIndex(prizes,i=>tokens[i+1].Integer==weapon));
        int ratio=Enumerable.Range(prizes[weaponIndex],prizes[weaponIndex+1]-prizes[weaponIndex]).Single(i=>tokens[i].Text=="[pickRatio]");
        NativePvfFixture.ChangeToken(source,script,tokens[ratio+1],100,data);
        NativePvfFixture.Write(source,path,new Dictionary<string,byte[]> { [script]=data });
        using var archive = new NativePvfArchive(path);
        string database = Path.Combine(directory,"native85.db");
        var store = new LocalStore(database);
        var account = store.Login("crane",20,1);
        var template = CharacterTemplates.Load(archive)[7];
        Check(store.Create(account,"Crane"u8.ToArray(),template)==0);
        var role = store.Characters(account.Id).Single();
        int material = NativeNpcShopCatalog.For(archive).CraneProduct;
        var item = NativeItemCatalog.For(archive).Get(material);
        var supply = store.PickupMonsterStackable(account.Id,role.Id,template,archive,new("ground",0,material,4,0,true,item.StackLimit));
        Check(supply.Error==0);
        int Quantity() => store.LoadCharacter(account.Id,role.Id,template,archive).State.Items.Where(i=>i.ItemId==3055).Sum(i=>i.Count);
        int initial = Quantity();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host = new ServerHost(archive,directory,TextWriter.Null);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,ChannelCatalog.Enabled(archive).First(c=>c.ChannelId==11),limit.Token);
        await client.Login(account.Login); await client.Select();
        async Task<PacketReader> Pick(int id,short index=0)
        {
            using var w = new PacketWriter(); w.U16((ushort)index); w.I32(id);
            await client.Send(484,w.ToArray());
            return new((await client.ReadUntil(1,484)).Body);
        }
        async Task Start(int remaining)
        {
            using var w = new PacketWriter(); w.U16((ushort)supply.DestinationSlot);
            await client.Send(483,w.ToArray());
            var r = new PacketReader((await client.ReadUntil(1,483)).Body);
            Check(r.Byte()==1 && r.U16()==supply.DestinationSlot && r.I32()==remaining);
        }
        var denied = await Pick(3055); Check(denied.Byte()==0 && denied.Byte()==17);
        await Start(2);
        var miss = await Pick(3); Check(miss.Byte()==0 && miss.Byte()==190);
        await Start(0);
        var won = await Pick(3055); Check(won.Byte()==1 && won.I32()==3055 && won.U16()==6);
        var duplicate = await Pick(3055); Check(duplicate.Byte()==0 && duplicate.Byte()==17 && Quantity()==initial+6);
        Console.WriteLine("PASS crane: paid attempts, configured cost and prize, mismatch, direct inventory and duplicate pickup");

        supply=store.PickupMonsterStackable(account.Id,role.Id,template,archive,new("ground",0,material,3,0,true,item.StackLimit));
        Check(supply.Error==0);
        await Start(1);
        const int nextWeapon=29746;
        First("[material]",2,1);
        NativePvfFixture.ChangeToken(source,script,tokens[prizes[weaponIndex]+1],nextWeapon,data);
        string next=Path.Combine(directory,"crane-mail.pvf");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[script]=data});
        string paidHash=archive.ContentHash;
        archive.Dispose();
        File.Move(next,path,true);
        using var published=new NativePvfArchive(path);
        async Task WinWeapon(int id)
        {
            var result=await Pick(id,weaponIndex);
            Check(result.Byte()==1 && result.I32()==id && result.U16()==1);
        }
        WorldState Load()=>store.LoadCharacter(account.Id,role.Id,template,published).State;
        WorldItem[] Weapons()=>Load().Items.Where(i=>i.ItemId is weapon or nextWeapon).ToArray();
        await WinWeapon(weapon);
        var direct=Weapons().Single();
        await Start(0);
        var bag=Load();
        var filler=NativeItemCatalog.For(published).Get(31149);
        var free=filler.StorageSlots(bag.InventoryCapacity).Concat(Enumerable.Range(3,6))
            .Except(bag.Items.Where(i=>i.Location=="main").Select(i=>i.Slot)).ToArray();
        foreach(int slot in free)
        {
            var drop=NativeItemFactory.Standalone.CreateDefault(filler,1,0);
            var pickup=store.PickupMonsterEquipment(account.Id,role.Id,template,published,drop);
            Check(pickup.Error==0 && pickup.DestinationSlot==slot);
        }
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var fault=db.CreateCommand();
            fault.CommandText="CREATE TRIGGER crane_mail_fault BEFORE INSERT ON native_mail BEGIN SELECT RAISE(ABORT,'crane mail fixture'); END";
            fault.ExecuteNonQuery();
            try
            {
                var rejected=await Pick(nextWeapon,weaponIndex);
                Check(rejected.Byte()==0 && rejected.Byte()==17 && Weapons().Length==1 &&
                    !store.MailPage(account.Id,role.Id,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),new(),false).Rows.Any(r=>r.Item?.ItemId==nextWeapon));
            }
            finally {fault.CommandText="DROP TRIGGER crane_mail_fault";fault.ExecuteNonQuery();}
        }
        await WinWeapon(nextWeapon);
        Check(Weapons().Length==1);
        var letter=store.MailPage(account.Id,role.Id,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),new(),false).Rows.Single(r=>r.Item?.ItemId==nextWeapon);
        var mailed=letter.Item!;
        using var claim=new PacketWriter();claim.U32((uint)letter.Id);
        const ushort extract=(ushort)CommandType.ENUM_CMDPACKET_MAILBOX_EXTRACT_ITEM;
        await client.Send(extract,claim.ToArray());Check((await client.ReadUntil(1,extract)).Body.AsSpan().StartsWith(new byte[]{0,4}));
        using var sell=new PacketWriter();sell.Byte(0);sell.U16((ushort)free[0]);sell.U16(1);sell.U32((uint)(free[0]+1));
        await client.Send(22,sell.ToArray());Check((await client.ReadUntil(1,22)).Body[0]==1);
        await client.Send(extract,claim.ToArray());Check((await client.ReadUntil(1,extract)).Body[0]==1);
        await client.Send(extract,claim.ToArray());Check((await client.ReadUntil(1,extract)).Body.AsSpan().StartsWith(new byte[]{0,21}));
        var saved=Weapons();
        Check(saved.Length==2 && direct.Identity!=null && mailed.Identity!=null && direct.Identity!=mailed.Identity &&
            saved.Single(i=>i.Identity==mailed.Identity).AdditionalInfo==mailed.AdditionalInfo);
        if(saved.All(i=>i.AdditionalInfo==1)) throw new InvalidDataException("Crane equipment kept the prize count as both prototype seeds");
        Console.WriteLine($"PASS paid crane generation, direct {weapon} and full-bag mail {nextWeapon}, claim after sale: {direct.AdditionalInfo}/{mailed.AdditionalInfo}, PVFs {paidHash}/{published.ContentHash}");
    }

    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string path="etc/pcroom.vm";
        var tokens=source.Tokens(path);
        int at=NativePvfSections.FindUnique(tokens,path,"[output]")+1;
        var raw=source.Read(path);
        int material=tokens[NativePvfSections.FindUnique(tokens,path,"[material]")+1].ScanInt(path);
        for(int i=at;i<tokens.Count && tokens[i].Type!=5;i+=4)
            NativePvfFixture.ChangeToken(source,path,tokens[i+1],i==at ? 1u : 0u,raw);
        NativePvfFixture.ChangeToken(source,path,tokens[at],3055,raw);
        NativePvfFixture.ChangeToken(source,path,tokens[at+2],7,raw);
        string pvf=Path.Combine(directory,"vending.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> { [path]=raw });
        using var archive=new NativePvfArchive(pvf);
        string database=Path.Combine(directory,"native85.db");
        var store=new LocalStore(database);
        var account=store.Login("vending",20,1);
        var template=CharacterTemplates.Load(archive)[8];
        Check(store.Create(account,"Vending"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        var item=NativeItemCatalog.For(archive).Get(material);
        var purchased=store.PickupMonsterStackable(account.Id,role.Id,template,archive,new("ground",0,material,2,0,true,item.StackLimit));
        Check(purchased.Error==0);
        int before=purchased.Loaded.State.Items.Where(i=>i.ItemId==3055).Sum(i=>i.Count);
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
        db.Open(); using var cmd=db.CreateCommand();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var noticeClock=new NativeNetworkRecoverySelfTest.ManualTime(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        using var log=new StringWriter(); await using var host=new ServerHost(archive,directory,log,noticeClock);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        byte[] Request(ushort slot,uint machine=1)
        {
            using var w=new PacketWriter(); w.U32(machine); w.U32(1); w.U16(slot); return w.ToArray();
        }
        await client.Send(215,Request(0)); Check((await client.ReadUntil(1,215)).Body[1]==17);
        var frame=client.Encode(215,Request((ushort)purchased.DestinationSlot));
        cmd.CommandText="CREATE TRIGGER stop_vend BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'fixture'); END";
        cmd.ExecuteNonQuery(); await client.Write(frame);
        Check((await client.ReadUntil(1,215)).Body[0]==0);
        cmd.CommandText="DROP TRIGGER stop_vend"; cmd.ExecuteNonQuery();
        await client.Write(frame);
        var r=new PacketReader((await client.ReadUntil(1,215)).Body);
        Check(r.Byte()==1 && r.U16()==purchased.DestinationSlot && r.I32()==1 && r.I32()==3055 && r.I32()==7 &&
            r.I32()==-1 && r.I32()==0 && r.U16()==1 && r.Byte()==0);
        int slot=r.U16();
        Check(r.I32()==3055 && r.I32()==before+7);
        await client.Write(frame); await client.Send(13,[]); await client.ReadUntil(1,13);
        var state=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        Check(state.Items.Single(i=>i.ItemId==material).Count==1 && state.Items.Single(i=>i.Location=="main" && i.Slot==slot).Count==before+7);
        int prior=client.Seen.Count;
        noticeClock.Advance(5100);
        for(int i=0;i<2;i++){ await client.Send(439,[]);await client.ReadUntil(1,439); }
        Check(!client.Seen.Skip(prior).Any(p=>p.Class==0 && p.Id==86 && p.Body[0]==3));
        Check(client.Seen.Skip(prior).Count(p=>p.Class==0 && p.Id==12 &&
            p.Body.AsSpan().IndexOf("Vending"u8)>=0 && p.Body.AsSpan().IndexOf("7"u8)>=0)==1);
        Console.WriteLine("PASS vending: machine and group from PVF, altered prize, wrong material, rollback, same-frame retry, packed item and replay");
        using(var rules=new NativePvfResources(pvf,1))
        {
            var prize=NativeItemCatalog.For(archive).Get(3055);
            Check(store.GmTopUpMaterial(role,rules,prize,prize.StackLimit).Slot==slot);
            var overflow=client.Encode(215,Request((ushort)purchased.DestinationSlot));
            await client.Write(overflow);
            var delivered=new PacketReader((await client.ReadUntil(1,215)).Body);
            if(delivered.Byte()!=1 || delivered.U16()!=purchased.DestinationSlot || delivered.I32()!=0 ||
                delivered.I32()!=3055 || delivered.I32()!=7 || delivered.I32()!=-1 || delivered.I32()!=0 || delivered.U16()!=0)
                throw new InvalidDataException("vending prize changed or rejected on stack overflow");
            await client.Write(overflow); await client.Send(13,[]);await client.ReadUntil(1,13);
            var paid=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            Check(paid.Items.Single(i=>i.ItemId==3055).Count==prize.StackLimit && !paid.Items.Any(i=>i.ItemId==material));
            Check(store.MailPage(account.Id,role.Id,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),new(),false)
                .Rows.Count(m=>m.Item is {ItemId:3055,Count:7})==1);
            Check(client.Seen.Count(p=>p.Class==0 && p.Id==12 &&
                p.Body.AsSpan().IndexOf("×7，已通过邮件发放"u8)>=0)==1);
            Console.WriteLine("PASS vending overflow: original prize mailed once, full stack retained");
        }
        const string titleMachine="etc/pcroom4.vm";
        const int title=26526;
        var titleTokens=source.Tokens(titleMachine);
        int row=NativePvfSections.FindUnique(titleTokens,titleMachine,"[output]")+1;
        byte[] titleTable=source.Read(titleMachine);
        for(;row<titleTokens.Count && titleTokens[row].Type!=5;row+=4)
            NativePvfFixture.ChangeToken(source,titleMachine,titleTokens[row+1],titleTokens[row].Integer==title ? 1u : 0u,titleTable);
        int tokenId=titleTokens[NativePvfSections.FindUnique(titleTokens,titleMachine,"[material]")+1].ScanInt(titleMachine);
        var tokenDef=NativeItemCatalog.For(archive).Get(tokenId);
        var tickets=store.PickupMonsterStackable(account.Id,role.Id,template,archive,new("ground",0,tokenId,2,0,true,tokenDef.StackLimit));
        Check(tickets.Error==0);
        string next=Path.Combine(directory,"vending-title.pvf");
        NativePvfFixture.Write(source,next,new Dictionary<string,byte[]>{[path]=raw,[titleMachine]=titleTable});
        archive.Dispose();
        File.Move(next,pvf,true);
        using var published=new NativePvfArchive(pvf);
        var definition=NativeItemCatalog.For(published).Get(title);
        int ticketsBefore=tickets.Loaded.State.Items.Single(i=>i.Location=="main" && i.Slot==tickets.DestinationSlot).Count;
        var awards=new List<WorldItem>();
        for(int i=1;i<=2;i++)
        {
            await client.Send(215,Request((ushort)tickets.DestinationSlot,3));
            var reply=new PacketReader((await client.ReadUntil(1,215)).Body);
            Check(reply.Byte()==1 && reply.U16()==tickets.DestinationSlot && reply.I32()==ticketsBefore-i &&
                reply.I32()==title && reply.I32()==1 && reply.I32()==-1 && reply.I32()==0 && reply.U16()==1 && reply.Byte()==0);
            int position=reply.U16();
            var restored=store.LoadCharacter(account.Id,role.Id,template,published).State;
            var award=restored.Items.Single(item=>item.Location=="main" && item.Slot==position);
            Check(award.ItemId==title && award.Count==1 && award.Identity!=null && reply.I32()==title && reply.I32()==award.AdditionalInfo &&
                award.Durability==NativeItemFactory.EncodeExpiration(award.Identity.CreatedUtc+definition.PeriodDays*86400));
            awards.Add(award);
        }
        Check(awards[0].Identity!=awards[1].Identity);
        if(awards.All(a=>a.AdditionalInfo==1)) throw new InvalidDataException("Vending titles kept prize count as both prototype seeds");
        Console.WriteLine($"PASS vending machine 3: two {title} titles, packed and persisted seeds {awards[0].AdditionalInfo}/{awards[1].AdditionalInfo}, period {definition.PeriodDays} days; PVF {published.ContentHash}");
    }

    private static void Check(bool value,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression=null)
    { if(!value) throw new InvalidDataException("Vending: "+expression); }
}
