using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCardBindSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const string script = "character/expertjob/enchanter.exj";
        var data = NativePvfFixture.ChangeAfter(source, script, "[monstercard bind info]", 2, 10000);
        string path = Path.Combine(directory, "card-bind.pvf");
        NativePvfFixture.Write(source, path, new Dictionary<string, byte[]> { [script] = data });
        using var archive = new NativePvfArchive(path);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var account = store.Login("card-bind", 20, 1);
        var template = CharacterTemplates.Load(archive)[0];
        if (store.Create(account, "CardBinder"u8.ToArray(), template) != 0) throw new InvalidDataException("卡片合成夹具建角失败。");
        var role = store.Characters(account.Id).Single();
        var catalog = NativeItemCatalog.For(archive);
        ushort Grant(int item, int count)
        {
            var result = store.PickupMonsterStackable(account.Id, role.Id, template, archive,
                new WorldItem("ground", 0, item, count, 0, true, catalog.Get(item).StackLimit));
            if (result.Error != 0) throw new InvalidDataException($"卡片夹具物品未入包 {item}");
            return checked((ushort)result.DestinationSlot);
        }
        ushort tool = Grant(2600479,2), common = Grant(3619,2), rare = Grant(3600,1);
        using var log = new StringWriter();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await using var host = new ServerHost(archive, directory, log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await client.Login(account.Login); await client.Select();
        byte[] Make(ushort other)
        {
            using var w = new PacketWriter(); w.U16(tool); w.U16(common); w.U16(other);
            return w.ToArray();
        }
        await client.Send(411, Make(rare));
        if (!(await client.ReadUntil(1,411)).Body.AsSpan().StartsWith(new byte[] {0,19}))
            throw new InvalidDataException("不同稀有度没有被拒绝。");
        var frame = client.Encode(411, Make(common));
        await client.Write(frame);
        var receipt = new PacketReader((await client.ReadUntil(1,411)).Body);
        if (receipt.Byte()!=1 || receipt.U16()!=tool || receipt.U16()!=common || receipt.U16()!=common || receipt.Byte()!=1)
            throw new InvalidDataException("原版合成消耗槽回包错误。");
        ushort slot = receipt.U16(); int product = receipt.I32();
        if (catalog.Get(product).Rarity!=1 || receipt.I32()!=1) throw new InvalidDataException("隔离配置的升阶未生效。");
        await client.Write(frame); await client.Send(439,[]); await client.ReadUntil(1,439);
        var saved = store.LoadCharacter(account.Id, role.Id, template, archive).State;
        if (saved.Items.Any(i=>i.ItemId==3619) || saved.Items.Single(i=>i.ItemId==2600479).Count!=1 ||
            saved.Items.Single(i=>i.ItemId==product && i.Slot==slot).Count!=1 || saved.Items.Single(i=>i.ItemId==3600).Count!=1)
            throw new InvalidDataException("合成收据和库存不一致。");
        Console.WriteLine("PASS card bind variable PVF rate, mixed rarity refusal, same-stack materials, exact reward and replay");
    }
}
