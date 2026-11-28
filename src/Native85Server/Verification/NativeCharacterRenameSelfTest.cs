using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeCharacterRenameSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var template = CharacterTemplates.Load(archive)[0];
        var account = store.Login("rename-test", 20, 1);
        byte[] original = "FirstName"u8.ToArray(), taken = "TakenName"u8.ToArray(), next = "NewName"u8.ToArray();
        if (store.Create(account, original, template) != 0 || store.Create(account, taken, template) != 0)
            throw new InvalidDataException("改名专项建角失败。");
        var roles = store.Characters(account.Id);
        if (store.ChangeFriend(roles[1], original, true).Error != 0) throw new InvalidDataException("好友夹具失败。");
        const int cardId = 2660698;
        var card = NativeItemCatalog.For(archive).Get(cardId);
        var pickup = store.PickupMonsterStackable(account.Id, roles[0].Id, template, archive,
            new WorldItem("ground", 0, cardId, 1, 0, true, card.StackLimit));
        if (pickup.Error != 0) throw new InvalidDataException("改名卡未入包。");
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        async Task ExpectRename(NativeNetworkRecoverySelfTest.Client client, byte[] name, byte error)
        {
            using var w = new PacketWriter();
            w.Byte(0); w.Dstr(original); w.Dstr(name); w.Byte(3);
            await client.Send(135, w.ToArray());
            byte[] reply = (await client.ReadUntil(1, 135)).Body;
            if (reply[0] != (error == 0 ? 1 : 0) || error != 0 && reply[1] != error)
                throw new InvalidDataException($"改名期望错误码 {error}，收到 {Convert.ToHexString(reply)}。");
        }
        await using (var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
        {
            await first.Login(account.Login);
            await ExpectRename(first, next, 7);
            await first.Select();
            await first.Send(507, BitConverter.GetBytes(checked((short)pickup.DestinationSlot)));
            if ((await first.ReadUntil(1, 507)).Body[0] != 1 || (await first.ReadUntil(1, 7)).Body[0] != 1)
                throw new InvalidDataException("用卡未返回选角。");
        }
        var owner = store.Characters(account.Id)[0];
        if (!owner.RenamePending || store.LoadCharacter(account.Id, owner.Id, template, archive).State.Items.Any(i => i.ItemId == cardId))
            throw new InvalidDataException("重连前扣卡与改名资格不一致。");
        await using var again = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await again.Login(account.Login);
        await ExpectRename(again, taken, 20);
        await ExpectRename(again, next, 0);
        await ExpectRename(again, next, 7);
        await again.Select();
        if (store.Characters(account.Id)[0].RenamePending || store.FindMailRecipient(original) != null ||
            store.FindMailRecipient(next)?.Character.Id != owner.Id || !store.Friends(roles[1].Id).Single().Name.SequenceEqual(next))
            throw new InvalidDataException("改名后收件人或好友名称未同步。");
        Console.WriteLine("PASS rename card, return to roster, reconnect, duplicate, replay, friend and mail lookup");
    }
}
