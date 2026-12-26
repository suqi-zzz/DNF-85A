using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeLotteryPotSelfTest
{
    internal static async Task Run(NativePvfArchive original,string directory)
    {
        const int jar=7106;
        string script = NativeItemCatalog.For(original).Get(jar).Resource;
        var tokens = original.Tokens(script);
        int section = NativePvfSections.FindUnique(tokens,script,"[int data]");
        void Write(string path,int id,int count)
        {
            var bytes=NativePvfFixture.ChangeToken(original,script,tokens[section+3],(uint)id);
            NativePvfFixture.ChangeToken(original,script,tokens[section+4],100001,bytes);
            NativePvfFixture.ChangeToken(original,script,tokens[section+5],(uint)count,bytes);
            NativePvfFixture.Write(original,path,new Dictionary<string,byte[]> { [script]=bytes });
        }
        string pvf=Path.Combine(directory,"lottery.pvf");
        Write(pvf,3055,4);
        using var archive=new NativePvfArchive(pvf);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var template=CharacterTemplates.Load(archive)[11];
        var account=store.Login("lottery-pot",20,1);
        Check(store.Create(account,"JarOwner"u8.ToArray(),template)==0);
        var role=store.Characters(account.Id).Single();
        var def=NativeItemCatalog.For(archive).Get(jar);
        var seed=store.PickupMonsterStackable(account.Id,role.Id,template,archive,new("ground",0,jar,3,0,true,def.StackLimit));
        Check(seed.Error==0);
        int start=seed.Loaded.State.Money;
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log=new StringWriter();
        var clock=new NativeNetworkRecoverySelfTest.ManualTime(1796400001000);
        await using var host=new ServerHost(archive,directory,log,clock);
        archive.Dispose();
        var ch=ChannelCatalog.Enabled(original).Single(c=>c.ChannelId==11);
        await using var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,ch,timeout.Token);
        await client.Login(account.Login); await client.Select();
        async Task Open(int expectedId,int expected)
        {
            byte[] frame=client.Encode(27,BitConverter.GetBytes(seed.DestinationSlot));
            await client.Write(frame);
            var r=new PacketReader((await client.ReadUntil(1,27)).Body);
            Check(r.Byte()==1 && r.U16()==seed.DestinationSlot);
            int destination=r.U16();
            Check(r.I32()==expectedId && r.I32()==expected && (expectedId!=0 || destination==0));
            await client.Write(frame); await client.Send(13,[]); await client.ReadUntil(1,13);
        }
        await Open(3055,4);
        string next=Path.Combine(directory,"next.pvf"); Write(next,0,135);
        File.Move(next,pvf,true);
        await Open(0,135);
        var saved=store.LoadCharacter(account.Id,role.Id,template,original).State;
        Check(saved.Items.Single(i=>i.ItemId==jar).Count==1 &&
            saved.Items.Where(i=>i.ItemId==3055).Sum(i=>i.Count)==4 && saved.Money==start+135);
        Console.WriteLine("PASS native lottery jar, live PVF stackable and gold pools, slot acknowledgement and single-use inventory");
        short Give(int id,int quantity) => store.PickupMonsterStackable(account.Id,role.Id,template,original,
            NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(original).Get(id),quantity,0)).DestinationSlot;
        short boxSlot=Give(896,2);
        short keySlot=Give(900,1);
        Check(boxSlot>=3 && keySlot>=3);
        int beforeBox=client.Seen.Count;
        byte[] boxFrame=client.Encode(208,[..BitConverter.GetBytes(boxSlot),..BitConverter.GetBytes(keySlot)]);
        await client.Write(boxFrame); await client.Send(439,[]); await client.ReadUntil(1,439);
        var opened=client.Seen.Skip(beforeBox).SingleOrDefault(p=>p.Class==1 && p.Id==208);
        Check(opened!=null && opened.Body[0]==1 && BitConverter.ToInt16(opened.Body,1)==boxSlot &&
            BitConverter.ToInt16(opened.Body,3)==keySlot && BitConverter.ToUInt16(opened.Body,5)==2,"896 opens both PVF pools");
        var updates=client.Seen.Skip(beforeBox).Where(p=>p.Class==0 && p.Id==14 && p.Body[0]==0).ToArray();
        Check(updates.Count(p=>BitConverter.ToInt16(p.Body,3)==keySlot && BitConverter.ToInt32(p.Body,5)==-1)==1 &&
            updates.Count(p=>BitConverter.ToInt16(p.Body,3)==boxSlot)==1,"consumed key and remaining box updated once");
        await client.Write(boxFrame); await client.Send(439,[]); await client.ReadUntil(1,439);
        await client.Send(208,[..BitConverter.GetBytes(boxSlot),..BitConverter.GetBytes(keySlot)]);
        Check((await client.ReadUntil(1,208)).Body[0]==0,"second box needs another key");
        var afterBox=store.LoadCharacter(account.Id,role.Id,template,original).State;
        Check(afterBox.Items.Single(i=>i.ItemId==896).Count==1 && afterBox.Items.All(i=>i.ItemId!=900));
        Console.WriteLine("PASS CMD208 locked box 896, two pools, one key, replay and missing material");
        string boxPath=NativeItemCatalog.For(original).Get(896).Resource;
        var boxData=original.Read(boxPath);
        var boxTokens=original.Tokens(boxPath);
        for(int i=0;i<boxTokens.Count;i++)
            if(boxTokens[i].Text=="[random list]")
            {
                NativePvfFixture.ChangeToken(original,boxPath,boxTokens[i+5],3055,boxData);
                NativePvfFixture.ChangeToken(original,boxPath,boxTokens[i+6],1000001,boxData);
                NativePvfFixture.ChangeToken(original,boxPath,boxTokens[i+7],3,boxData);
            }
        NativePvfFixture.Write(original,next,new Dictionary<string,byte[]>{[boxPath]=boxData});
        File.Move(next,pvf,true);
        using(var rules=new NativePvfResources(pvf,2))
        {
            var material=NativeItemCatalog.For(original).Get(3055);
            Check(store.GmTopUpMaterial(role,rules,material,material.StackLimit-3).Slot>=0);
            short lastKey=Give(900,1);
            var overflow=client.Encode(208,[..BitConverter.GetBytes(boxSlot),..BitConverter.GetBytes(lastKey)]);
            await client.Write(overflow);
            var receipt=(await client.ReadUntil(1,208)).Body;
            await client.Write(overflow);await client.Send(439,[]);await client.ReadUntil(1,439);
            var paid=store.LoadCharacter(account.Id,role.Id,template,original).State;
            Check(receipt[0]==1 && BitConverter.ToUInt16(receipt,5)==1 && BitConverter.ToInt32(receipt,9)==3055 &&
                paid.Items.Single(i=>i.ItemId==3055).Count==material.StackLimit && !paid.Items.Any(i=>i.ItemId is 896 or 900) &&
                store.MailPage(account.Id,role.Id,clock.GetUtcNow().ToUnixTimeSeconds(),new(),false)
                    .Rows.Count(m=>m.Item is {ItemId:3055,Count:3})==1,"896 second reward must be mailed without redrawing");
            Console.WriteLine("PASS 896 two 3055 draws: merged one, mailed one and consumed only one key");
            Check(store.MailPage(account.Id,role.Id,clock.GetUtcNow().ToUnixTimeSeconds(),new(),false)
                .Rows.Single(m=>m.Item is {ItemId:3055,Count:3}).SenderName.AsSpan().SequenceEqual("游戏管理员"u8),"896 overflow sender");
            Check(client.Seen.Count(p=>p.Class==0 && p.Id==12 &&
                p.Body.AsSpan().IndexOf("×3，已通过邮件发放"u8)>=0)==1,"896 overflow result");
        }
        foreach(int i in Enumerable.Range(0,boxTokens.Count).Where(i=>boxTokens[i].Text=="[random list]"))
            NativePvfFixture.ChangeToken(original,boxPath,boxTokens[i+5],690001354,boxData);
        NativePvfFixture.Write(original,next,new Dictionary<string,byte[]>{[boxPath]=boxData});
        File.Move(next,pvf,true);
        short termsBox=Give(896,1),termsKey=Give(900,1);
        var terms=client.Encode(208,[..BitConverter.GetBytes(termsBox),..BitConverter.GetBytes(termsKey)]);
        long epoch=clock.GetUtcNow().ToUnixTimeSeconds();
        int Prior()=>store.ActiveContracts(account.Id,epoch).Where(x=>x.Type==92).Sum(x=>x.Seconds);
        int initialSeconds=Prior();
        await client.Write(terms);Check((await client.ReadUntil(1,208)).Body[0]==1);
        await client.Write(terms);await client.Send(439,[]);await client.ReadUntil(1,439);
        Check(Prior()==initialSeconds+6*86400 && store.LoadCharacter(account.Id,role.Id,template,original).State.Items.All(i=>i.ItemId!=690001354),
            "896 two pools grant three contract days each, once");
        var replies=new Dictionary<int,byte[]>();
        foreach(int pot in new[]{7486,7254})
        {
            if(pot==7254) clock.Advance(10000);
            var stock=store.PickupMonsterStackable(account.Id,role.Id,template,original,
                NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(original).Get(pot),1,0));
            Check(stock.Error==0);
            var frame=client.Encode(27,BitConverter.GetBytes(stock.DestinationSlot));
            await client.Write(frame);
            replies[pot]=(await client.ReadUntil(1,27)).Body;
            if(replies[pot][0]==1)
            {
                Check(BitConverter.ToUInt16(replies[pot],1)==stock.DestinationSlot);
                await client.Write(frame);await client.Send(13,[]);await client.ReadUntil(1,13);
            }
        }
        Check(replies.Values.All(x=>x[0]==1),$"real pools: 7486={Convert.ToHexString(replies[7486])}, 7254={Convert.ToHexString(replies[7254])}");
        await client.Send(7,[]);await client.ReadUntil(1,7);await client.Select();
        var persisted=store.LoadCharacter(account.Id,role.Id,template,original).State;
        var hat=persisted.Items.Single(x=>x.ItemId==47176);
        var egg=persisted.Items.Single(x=>x.ItemId==63006);
        Check(hat.Location=="avatar" && hat.AdditionalInfo>0 && hat.Avatar?.ExpiresUtc==1796400001+15*86400 &&
            egg.Location=="creature" && egg.AdditionalInfo>0 && egg.Creature?.Egg==true && egg.SealState==1 &&
            !persisted.Items.Any(x=>x.ItemId is 7486 or 7254));
        foreach(var (pot,item) in new[]{(7486,hat),(7254,egg)})
        {
            var bytes=replies[pot];
            Check(BitConverter.ToUInt16(bytes,3)==item.Slot && BitConverter.ToInt32(bytes,5)==item.ItemId);
        }
        Console.WriteLine($"PASS real lottery pools: 7486 -> 15-day avatar {hat.ItemId}, 7254 -> sealed egg {egg.ItemId}, replay and selection persistence");

    }

    private static void Check(bool value,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression=null)
    { if (!value) throw new InvalidDataException("Lottery pot: "+expression); }
}
