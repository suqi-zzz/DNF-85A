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
