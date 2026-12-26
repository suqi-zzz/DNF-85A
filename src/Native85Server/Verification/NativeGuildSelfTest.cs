using Native85Server.Protocol;
using Native85Server.Runtime;
using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeGuildSelfTest
{
    internal static async Task Run(NativePvfArchive source, string directory)
    {
        const string resource = "etc/guild.etc";
        string pvf = Path.Combine(directory, "guild.pvf");
        NativePvfFixture.Write(source,pvf,new Dictionary<string,byte[]> { [resource] =
            NativePvfFixture.ChangeAfter(source,resource,"[guild create cost]",1,18) });
        using var archive = new NativePvfArchive(pvf);
        var store = new LocalStore(Path.Combine(directory,"native85.db"));
        var template = CharacterTemplates.Load(archive)[0];
        var account = store.Login("guild-owner",20,0);
        if (store.Create(account,"GuildOwner"u8.ToArray(),template) != 0) throw new InvalidDataException("guild fixture");
        var role = store.Characters(account.Id).Single();
        var owner = store.LoadCharacter(account.Id,role.Id,template,archive);
        store.SetTutorialFlag(account.Id,role.Id,31);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive,directory,log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await client.Login(account.Login); await client.Select();
        using var name = new PacketWriter(); name.Dstr("Arad"u8.ToArray());
        await client.Send(158,[]); await client.Send(68,[]);
        if ((await client.ReadUntil(1,68)).Body[1] != 109) throw new InvalidDataException("缺少公会名检查。");
        await client.Send(156,name.ToArray());
        if ((await client.ReadUntil(1,156)).Body[0] != 1) throw new InvalidDataException("公会名称检查失败。");
        int initial = owner.State.Money;
        if (initial < 18)
        {
            await client.Send(68,[]);
            if ((await client.ReadUntil(1,68)).Body[1] != 31) throw new InvalidDataException("资金不足未拒绝。");
        }
        int balance = store.PickupMonsterGold(account.Id,role.Id,template,archive,50).Loaded.State.Money;
        await client.Send(68,[]);
        if ((await client.ReadUntil(1,68)).Body[0] != 1) throw new InvalidDataException("公会创建失败。"+log);
        await client.Send(68,[]);
        if ((await client.ReadUntil(1,68)).Body[1] != 32) throw new InvalidDataException("重复创建。");
        CheckMembership(client,1);
        var saved = store.LoadCharacter(account.Id,role.Id,template,archive);
        if (saved.State.GuildId <= 0 || saved.State.Money != balance - 18 || !saved.State.GuildName.SequenceEqual("Arad"u8))
            throw new InvalidDataException("公会存档异常。");
        await client.Send(156,name.ToArray());
        if ((await client.ReadUntil(1,156)).Body[1] != 107) throw new InvalidDataException("公会名称重复检查。");
        var guest = store.Login("guild-member",20,1);
        var otherTemplate = CharacterTemplates.Load(archive)[11];
        if (store.Create(guest,"Member"u8.ToArray(),otherTemplate) != 0) throw new InvalidDataException("guild member fixture");
        var guestRole = store.Characters(guest.Id).Single();
        await using var other = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,timeout.Token);
        await other.Login(guest.Login); await other.Select();
        using var options = new PacketWriter(); options.I32(NativeGameOptionPackets.PayloadBytes);
        for (int i = 0; i < NativeGameOptionPackets.Count; i++) options.U16(0);
        await other.Send(197,options.ToArray()); await other.Send(439,[]); await other.ReadUntil(1,439);
        using var invite = new PacketWriter(); invite.Dstr(guestRole.Name);
        await client.Send(151,invite.ToArray());
        if ((await client.ReadUntil(1,151)).Body[0] != 1) throw new InvalidDataException("发起公会邀请。");
        var note = new PacketReader((await other.ReadUntil(0,147)).Body);
        if (!note.Dstr(22).SequenceEqual("Arad"u8) || !note.Dstr(29).SequenceEqual(role.Name))
            throw new InvalidDataException("公会邀请的来源不匹配。");
        await other.Send(152,[1]);
        if ((await other.ReadUntil(1,152)).Body[0] != 1 || (await client.ReadUntil(0,148)).Body[0] != 1 ||
            store.LoadCharacter(guest.Id,guestRole.Id,otherTemplate,archive).State.GuildId != saved.State.GuildId)
            throw new InvalidDataException("同意入会未保存。");
        await other.Send(152,[1]);
        if ((await other.ReadUntil(1,152)).Body[1] != 103) throw new InvalidDataException("旧邀请未清除。");
        CheckMembership(other,0);
        using var chat = new PacketWriter();
        chat.Byte(6); chat.U16(0); chat.U32(0); chat.Dstr("guild"u8.ToArray());
        await other.Send(17,chat.ToArray());
        var text = new PacketReader((await client.ReadUntil(0,65)).Body);
        if (text.Byte() != 6 || text.Byte() != 0 || !text.Dstr(29).SequenceEqual(guestRole.Name) ||
            text.Byte() != 0 || !text.Dstr(255).SequenceEqual("guild"u8)) throw new InvalidDataException("公会发言内容错误。");
        Console.WriteLine("PASS guild invitation, acceptance, membership on second job and consumed invitation");
        Console.WriteLine("PASS guild name preflight, configured fee, persistent membership and duplicate rejection");
        static void CheckMembership(NativeNetworkRecoverySelfTest.Client peer,byte grade)
        {
            int rank=peer.Seen.FindLastIndex(p=>p.Class==0 && p.Id==127);
            if(rank<0 || peer.Seen[rank].Body[0]!=grade || !peer.Seen.Skip(rank+1).Any(p=>p.Class==0 && p.Id==70))
                throw new InvalidDataException($"missing new guild grade {grade} and snapshot");
        }
    }
}
