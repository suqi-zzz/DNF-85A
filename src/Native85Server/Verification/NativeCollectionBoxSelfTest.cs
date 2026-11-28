using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCollectionBoxSelfTest
{
    internal static async Task Run(NativePvfArchive source,string directory)
    {
        const string boxPath="localization/collectbox/collectboxinfo.etc";
        const string extensionPath="stackable/arad/cash/2013_sao/10088964.stk";
        uint now=(uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var bytes=NativePvfFixture.ChangeAfter(source,boxPath,"[base expiration date]",1,now+86400);
        NativePvfFixture.ChangeAfter(source,boxPath,"[max expiration date]",1,now+7*86400,bytes);
        string pvf=Path.Combine(directory,"collect.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> {
            [boxPath]=bytes,[extensionPath]=NativePvfFixture.ChangeAfter(source,extensionPath,"[expiration date]",1,now+7*86400)
        });
        using var archive=new NativePvfArchive(pvf);
        var store=new LocalStore(Path.Combine(directory,"native85.db"));
        var account=store.Login("box",20,1);
        var template=CharacterTemplates.Load(archive)[0];
        if(store.Create(account,"Collector"u8.ToArray(),template)!=0) throw new InvalidDataException("收集箱夹具失败。");
        var role=store.Characters(account.Id).Single();var catalog=NativeItemCatalog.For(archive);
        ushort Grant(int id,int count)
        {
            var item=NativeItemFactory.Standalone.CreateDefault(catalog.Get(id),count,0) with { Location="ground" };
            var pickup=store.PickupMonsterStackable(account.Id,role.Id,template,archive,item);
            if(pickup.Error!=0)throw new InvalidDataException($"收集箱物品未入包 {id}/{pickup.Error}。");
            return (ushort)pickup.DestinationSlot;
        }
        const int bead=10090334, extension=10088964;
        ushort beadSlot=Grant(bead,2), extensionSlot=Grant(extension,1);
        var channel=ChannelCatalog.Enabled(archive).Single(c=>c.ChannelId==11);
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));using var log=new StringWriter();
        await using var host=new ServerHost(archive,directory,log);
        static byte[] Request(ushort slot,int item)
        {
            using var w=new PacketWriter();w.Byte(1);w.Byte(0);w.U16(slot);w.I32(item);return w.ToArray();
        }
        await using(var client=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token))
        {
            await client.Login(account.Login);await client.Select();await client.ReadUntil(0,674);
            await client.Send(690,[1]);await client.ReadUntil(1,690);await client.ReadUntil(0,674);
            await client.Send(691,Request(beadSlot,bead));
            if((await client.ReadUntil(1,691)).Body[0]!=1) throw new InvalidDataException("宝珠登记失败。");
            var state=new PacketReader((await client.ReadUntil(0,674)).Body);
            if(state.Byte()!=1 || state.Byte()!=1 || state.I32()<86300 || state.Byte()!=0 || state.Byte()!=1 || state.I32()!=bead)
                throw new InvalidDataException("收集箱入库回执错误。");
            await client.Send(691,Request(beadSlot,bead));
            if(!(await client.ReadUntil(1,691)).Body.AsSpan().StartsWith(new byte[] {0,18})) throw new InvalidDataException("重复珠未被拒绝。");
            await client.Send(693,Request(extensionSlot,extension));
            if((await client.ReadUntil(1,693)).Body[0]!=1) throw new InvalidDataException("延长宝箱期限失败。");
        }
        await using var again=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await again.Login(account.Login);await again.Select();var reconnect=new PacketReader((await again.ReadUntil(0,674)).Body);
        reconnect.Byte();reconnect.Byte();if(reconnect.I32()<172700 || reconnect.Byte()!=0 || reconnect.Byte()!=1 || reconnect.I32()!=bead)
            throw new InvalidDataException("重登未恢复收集箱。");
        using var take=new PacketWriter();take.Byte(1);take.I32(bead);
        await again.Send(692,take.ToArray());
        if((await again.ReadUntil(1,692)).Body[0]!=1)throw new InvalidDataException("收集箱取回失败。");
        await again.Send(692,take.ToArray());
        if(!(await again.ReadUntil(1,692)).Body.AsSpan().StartsWith(new byte[]{0,21}))throw new InvalidDataException("重复取回。");
        var saved=store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if(saved.Items.Where(i=>i.ItemId==bead).Sum(i=>i.Count)!=2 || saved.Items.Any(i=>i.ItemId==extension) ||
            saved.CollectionBoxes[1].Beads.Length!=0) throw new InvalidDataException("收集箱库存不一致。");
        Console.WriteLine("PASS collection box select, add, duplicate, PVF extension window, relog and return to inventory");
    }
}
