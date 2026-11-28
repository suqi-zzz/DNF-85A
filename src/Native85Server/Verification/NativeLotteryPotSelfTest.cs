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
        await using var host=new ServerHost(archive,directory,log);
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
    }

    private static void Check(bool value,[System.Runtime.CompilerServices.CallerArgumentExpression(nameof(value))] string? expression=null)
    { if (!value) throw new InvalidDataException("Lottery pot: "+expression); }
}
