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
        await using var host=new ServerHost(archive,directory,log);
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
        int money=store.PickupMonsterGold(account.Id,role.Id,template,archive,50).Loaded.State.Money;
        await client.Send(239,[]); var giveup=new PacketReader((await client.ReadUntil(1,239)).Body);
        if (giveup.Byte()!=1 || giveup.I32()!=money-33 || giveup.Byte()!=1) throw new InvalidDataException("放弃副职业费用不符。");
        var after=store.LoadCharacter(account.Id,role.Id,template,archive);
        if (after.State.ExpertJobType!=0 || after.State.ClearedQuests[quest]!=0 ||
            after.State.Skills.Any(s=>s.Id==193)) throw new InvalidDataException("放弃后的技能或任务未恢复。");
        Console.WriteLine("PASS profession quest, materials, skill grants, PVF giveup cost, restored completion and skill removal");
    }
}
