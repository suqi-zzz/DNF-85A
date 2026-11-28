using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeGuildCommunitySelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory, bool rosterOnly = false, bool growthOnly = false, bool applicationsOnly = false,
        bool departureOnly = false, bool rolesOnly = false,bool attendanceOnly=false,bool booksOnly=false, bool infoOnly=false,
        bool messagesOnly=false)
    {
        string database = Path.Combine(directory, "native85.db");
        const string guildScript = "etc/guild.etc";
        string fixture = Path.Combine(directory, "community.pvf");
        var replacement=NativePvfFixture.ChangeAfter(archive,guildScript,"[guild create cost]",1,100);
        var changes=new Dictionary<string,byte[]> { [guildScript]=replacement };
        if (booksOnly)
        {
            NativePvfFixture.ChangeAfter(archive,guildScript,"[guild exp book]",2,3000,replacement);
            string ordinary=NativeItemCatalog.For(archive).Get(1200).Resource;
            changes[ordinary]=NativePvfFixture.ChangeAfter(archive,ordinary,"[guild power war point]",1,57);
        }
        NativePvfFixture.Write(archive,fixture,changes);
        using var settings = new NativePvfResources(fixture, 1);
        var store = new LocalStore(database);
        var template = settings.Templates[0];
        var account = store.Login("board-owner", 20, 1);
        var guest = store.Login("board-member", 20, 1);
        if (store.Create(account, "Author"u8.ToArray(), template) != 0 ||
            store.Create(guest, "Reader"u8.ToArray(), template) != 0) throw new InvalidDataException("公会夹具建角失败。");
        var role = store.Characters(account.Id).Single();
        var member = store.Characters(guest.Id).Single();
        store.PickupMonsterGold(account.Id, role.Id, template, archive, settings.GuildCreateCost + 100);
        var created = store.CreateGuild(role, "Board"u8.ToArray(), [], settings);
        if (created.Owner == null || !applicationsOnly && store.AcceptGuildInvite(member, created.Owner.State.GuildId, role.Id, settings).Owner == null)
            throw new InvalidDataException("公会资金与留言板测试夹具失败。");
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(settings.Archive, directory, log);
        var channel = settings.Channels.Single(c => c.ChannelId == 11);
        await using var author = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await author.Login(account.Login); await author.Select();
        if(messagesOnly)
        {
            await using var reader=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await reader.Login(guest.Login);await reader.Select();
            static byte[] TextBody(byte[] value) {using var w=new PacketWriter();w.Dstr(value);return w.ToArray();}
            var news="Guild meeting"u8.ToArray();
            await reader.Send(154,TextBody(news));
            if(!(await reader.ReadUntil(1,154)).Body.AsSpan().StartsWith(new byte[]{0,36})) throw new InvalidDataException("成员可修改公告。");
            await author.Send(154,TextBody(news));
            if((await author.ReadUntil(1,154)).Body[0]!=1 ||
                !new PacketReader((await reader.ReadUntil(0,141)).Body).Dstr(100).SequenceEqual(news))
                throw new InvalidDataException("公会公告未广播。");
            var memo="Ready"u8.ToArray();await reader.Send(224,TextBody(memo));
            if((await reader.ReadUntil(1,224)).Body[0]!=1) throw new InvalidDataException("成员备注写入失败。");
            var receipt=new PacketReader((await reader.ReadUntil(0,197)).Body);
            if(!receipt.Dstr(30).SequenceEqual(member.Name) || !receipt.Dstr(20).SequenceEqual(memo))
                throw new InvalidDataException("个人备注回执字段错位。");
            var roster=store.GuildRoster(role,new Dictionary<int,byte>(),true);
            if(!roster.Any(p=>p.Body.AsSpan().IndexOf(memo)>=0) || store.GuildInfo(member.Id)!.AsSpan().IndexOf(news)<0)
                throw new InvalidDataException("名单或公会资料没有保存新文本。");
            Console.WriteLine("PASS guild announcement authorization, live delivery, member memo and persisted roster");
            return;
        }
        if (infoOnly)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
            db.Open();
            using var sql = db.CreateCommand();
            sql.CommandText = """
                INSERT INTO native_guild_profile(guild_id,guild_points,rank,message,power_side,power_join_count)
                    VALUES($guild,37,4,X'616263',2,3);
                INSERT INTO native_guild_skill VALUES($guild,200,2),($guild,180,5);
                INSERT INTO native_guild_progress VALUES($guild,78,5)
                    ON CONFLICT(guild_id) DO UPDATE SET experience=78,skill_points=5;
                UPDATE native_guild_finance SET level=2,fund=304 WHERE guild_id=$guild
                """;
            sql.Parameters.AddWithValue("$guild",created.Owner.State.GuildId);
            sql.ExecuteNonQuery();
            void CheckInfo(NativePacket snapshot, bool master)
            {
                var data = new PacketReader(snapshot.Body);
                if (!data.Dstr(32).SequenceEqual("Board"u8.ToArray()) || data.Byte()!=(master ? 1 : 0)
                    || data.Byte()!=2 || data.Byte()!=1 || data.U16()!=2 || data.Byte()!=0 || data.I32()!=37
                    || data.Byte()!=4 || data.I32()!=78 || data.U16()!=5 || data.Byte()!=(master ? 1 : 0)
                    || master && (data.I32()!=200 || data.Byte()!=2) ||
                    !data.Dstr(100).SequenceEqual("abc"u8.ToArray()) || data.Byte()!=2 || data.Byte()!=3 ||
                    data.I32()!=304 || !data.Dstr(21).SequenceEqual(role.Name))
                    throw new InvalidDataException("公会资料与当前成员或数据库不符。");
            }
            // Drain the initial snapshot before requesting the newly committed one.
            if (!author.Seen.Any(p=>p.Class==0 && p.Id==70)) await author.ReadUntil(0,70);
            await author.Send(336,[]);
            CheckInfo(await author.ReadUntil(0,70),true);
            await using var reader = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await reader.Login(guest.Login); await reader.Select();
            var initial = reader.Seen.FirstOrDefault(p=>p.Class==0 && p.Id==70);
            CheckInfo(initial ?? await reader.ReadUntil(0,70),false);
            Console.WriteLine("PASS guild info: requester refresh, member login, distinct skill visibility, current funds and master");
            return;
        }
        if (booksOnly)
        {
            await using var reader=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await reader.Login(guest.Login); await reader.Select();
            int Seed(LocalCharacter who,int item,int count)
            {
                var def=NativeItemCatalog.For(settings.Archive).Get(item);
                var pickup=store.PickupMonsterStackable(who.AccountId,who.Id,template,settings.Archive,
                    new("ground",0,item,count,0,true,def.StackLimit));
                if(pickup.Error!=0) throw new InvalidDataException("guild book fixture "+pickup.Error);
                return pickup.DestinationSlot;
            }
            async Task Use(NativeNetworkRecoverySelfTest.Client client,int slot,int expected,int value)
            {
                await client.Send(30,BitConverter.GetBytes((ushort)slot));
                var r=new PacketReader((await client.ReadUntil(1,30)).Body);
                if(expected!=0)
                {
                    if(r.Byte()!=0 || r.Byte()!=expected) throw new InvalidDataException("guild book denial");
                }
                else if(r.Byte()!=1 || r.U16()!=slot || r.Byte()!=16 || r.I32()!=value) throw new InvalidDataException("guild book receipt");
            }
            int locked=Seed(member,690000220,1),normal=Seed(member,1200,2),master=Seed(role,690000220,1);
            await Use(reader,locked,219,0);
            await Use(reader,normal,0,57);
            await Use(author,master,0,3000);
            await Use(reader,normal,210,0);
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString());
            db.Open(); using var sql=db.CreateCommand();
            sql.CommandText="SELECT experience FROM native_guild_progress WHERE guild_id=$g";
            sql.Parameters.AddWithValue("$g",created.Owner.State.GuildId);
            if(Convert.ToInt32(sql.ExecuteScalar())!=3057) throw new InvalidDataException("guild book progression");
            var inventory=store.LoadCharacter(guest.Id,member.Id,template,settings.Archive).State.Items;
            if(!inventory.Any(i=>i.ItemId==690000220 && i.Count==1) || !inventory.Any(i=>i.ItemId==1200 && i.Count==1))
                throw new InvalidDataException("guild book rejected debit");
            Console.WriteLine("PASS guild books: member and master PVF values, role eligibility, actual credit and no debit at level threshold");
            return;
        }
        if (attendanceOnly)
        {
            var accounts=new List<LocalAccount>{guest};
            foreach(string suffix in new[]{"A","B","C"})
            {
                var extra=store.Login("attendance-"+suffix,20,1);
                if(store.Create(extra,System.Text.Encoding.ASCII.GetBytes("Attendee"+suffix),template)!=0 ||
                    store.AcceptGuildInvite(store.Characters(extra.Id).Single(),created.Owner.State.GuildId,role.Id,settings).Error!=0)
                    throw new InvalidDataException("attendance member");
                accounts.Add(extra);
            }
            async Task Query(int count,int phase,int target,int xp,int next,int nextXp)
            {
                await author.Send(352,[7]); var r=new PacketReader((await author.ReadUntil(1,352)).Body);
                if (r.Byte()!=1 || r.Byte()!=7 || r.I32()!=count || r.I32()!=5 || r.I32()!=phase ||
                    r.I32()!=target || r.I32()!=xp || r.I32()!=next || r.I32()!=nextXp)
                    throw new InvalidDataException("guild attendance fields");
            }
            await Query(1,-1,0,0,5,1);
            foreach (var a in accounts.Append(accounts[0]))
            {
                await using var attendee=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
                await attendee.Login(a.Login); await attendee.Select();
            }
            var award=new PacketReader((await author.ReadUntil(0,308)).Body);
            if(award.I32()!=5 || award.I32()!=1) throw new InvalidDataException("guild attendance milestone");
            await Query(5,0,5,1,10,1);
            using var db=new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
            db.Open(); using var sql=db.CreateCommand();
            sql.CommandText="SELECT experience FROM native_guild_progress WHERE guild_id=$guild";
            sql.Parameters.AddWithValue("$guild",created.Owner.State.GuildId);
            if((long)sql.ExecuteScalar()! != 1) throw new InvalidDataException("guild attendance duplicate reward");
            Console.WriteLine("PASS guild attendance: five unique logins, reselect, real guild table, broadcast and one experience award");
            return;
        }
        if (rolesOnly)
        {
            await using var other = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await other.Login(guest.Login); await other.Select();
            async Task<byte[]> Set(NativeNetworkRecoverySelfTest.Client peer,ushort opcode,byte[] who,byte grade=0)
            {
                using var w = new PacketWriter(); w.Dstr(who);
                if (opcode==126) w.Byte(grade);
                await peer.Send(opcode,w.ToArray()); return (await peer.ReadUntil(1,opcode)).Body;
            }
            if ((await Set(author,155,member.Name))[1]!=86 || (await Set(other,155,role.Name))[1]!=36)
                throw new InvalidDataException("Guild delegate eligibility");
            var promoted = new PacketReader(await Set(author,126,member.Name,2));
            if (promoted.Byte()!=1 || promoted.Byte()!=0 || !promoted.Dstr(29).SequenceEqual(member.Name) || promoted.Byte()!=2)
                throw new InvalidDataException("Deputy appointment");
            await other.Send(349,[]);
            if ((await other.ReadUntil(1,349)).Body[0]!=1) throw new InvalidDataException("Deputy applicant list");
            if ((await Set(author,155,member.Name))[0]!=1) throw new InvalidDataException("Master transfer");
            await other.ReadUntil(0,150);
            if ((await Set(author,155,member.Name))[1]!=36 || (await Set(other,126,role.Name,2))[0]!=1)
                throw new InvalidDataException("Transferred guild authority");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
            db.Open(); using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT grade FROM native_guild_roles WHERE character_id=$role";
            cmd.Parameters.AddWithValue("$role",member.Id);
            if (Convert.ToInt32(cmd.ExecuteScalar())!=1) throw new InvalidDataException("New master not persisted");
            cmd.Parameters["$role"].Value=role.Id;
            if (Convert.ToInt32(cmd.ExecuteScalar())!=2) throw new InvalidDataException("Old master not promoted");
            Console.WriteLine("PASS guild deputy appointment, deputy access, master transfer, old master authority loss and durable roles");
            return;
        }
        if (departureOnly)
        {
            await using var other = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await other.Login(guest.Login); await other.Select();
            async Task<byte[]> Leave(NativeNetworkRecoverySelfTest.Client who,byte[] target)
            {
                using var w = new PacketWriter(); w.Dstr(target);
                await who.Send(153,w.ToArray());
                return (await who.ReadUntil(1,153)).Body;
            }
            if ((await Leave(author,[]))[1]!=4 || (await Leave(other,role.Name))[1]!=36 || (await Leave(author,role.Name))[1]!=87)
                throw new InvalidDataException("Guild departure authority");
            var kicked = new PacketReader(await Leave(author,member.Name));
            if (kicked.Byte()!=1 || kicked.Byte()!=2 || !kicked.Dstr(22).SequenceEqual("Board"u8) ||
                !kicked.Dstr(29).SequenceEqual(member.Name)) throw new InvalidDataException("Guild kick acknowledgement");
            await other.ReadUntil(0,151);
            if (store.LoadCharacter(member.AccountId,member.Id,template,archive).State.GuildId!=0 ||
                store.AcceptGuildInvite(member,created.Owner.State.GuildId,role.Id,settings).Error!=104)
                throw new InvalidDataException("Departed membership or three-day wait");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder {DataSource=database}.ToString());
            db.Open(); using var sql = db.CreateCommand();
            sql.CommandText = "UPDATE native_guild_departure SET departed_utc=departed_utc-259201";
            sql.ExecuteNonQuery();
            if (store.AcceptGuildInvite(member,created.Owner.State.GuildId,role.Id,settings).Error!=0) throw new InvalidDataException("Rejoin");
            if ((await Leave(other,[]))[0]!=1) throw new InvalidDataException("Voluntary leave");
            if ((await Leave(author,[]))[0]!=1) throw new InvalidDataException("Last member dismissal");
            sql.CommandText = "SELECT count(*) FROM native_guild_expired WHERE id=$guild";
            sql.Parameters.AddWithValue("$guild",created.Owner.State.GuildId);
            if (Convert.ToInt32(sql.ExecuteScalar())!=1 || store.LoadCharacter(role.AccountId,role.Id,template,archive).State.GuildId!=0)
                throw new InvalidDataException("Guild archive");
            Console.WriteLine("PASS guild departure, master and member authority, kick, three-day rejoin, voluntary leave and final dissolution");
            return;
        }
        if (applicationsOnly)
        {
            await using var applicant = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
            await applicant.Login(guest.Login); await applicant.Select();
            int guild = created.Owner.State.GuildId;
            using var apply = new PacketWriter(); apply.Dstr("Board"u8.ToArray()); apply.Dstr("invite me"u8.ToArray());
            using var name = new PacketWriter(); name.Dstr("Board"u8.ToArray());
            await applicant.Send(344,name.ToArray());
            var summary = new PacketReader((await applicant.ReadUntil(1,344)).Body);
            if (summary.Byte() != 1 || !summary.Dstr(22).SequenceEqual("Board"u8) || !summary.Dstr(29).SequenceEqual(role.Name)
                || summary.I32() != 0 || summary.I32() != 1) throw new InvalidDataException("Guild search");
            async Task Submit()
            {
                await applicant.Send(345,apply.ToArray());
                var r = new PacketReader((await applicant.ReadUntil(1,345)).Body);
                if (r.Byte() != 1 || r.I32() != guild) throw new InvalidDataException("Guild submission");
            }
            async Task Pending(bool present)
            {
                await applicant.Send(362,[]);
                var r = new PacketReader((await applicant.ReadUntil(0,305)).Body);
                if (r.Byte() != (present ? 1 : 0) || present && r.I32() != guild) throw new InvalidDataException("Guild pending state");
            }
            await Submit(); await Pending(true);
            await applicant.Send(345,apply.ToArray());
            if ((await applicant.ReadUntil(1,345)).Body[1] != 18) throw new InvalidDataException("Duplicate guild application");
            await applicant.Send(349,[]);
            if ((await applicant.ReadUntil(1,349)).Body[1] != 36) throw new InvalidDataException("Applicant list permissions");
            await applicant.Send(346,BitConverter.GetBytes(guild)); await applicant.ReadUntil(1,346); await Pending(false);
            await Submit(); await author.Send(348,BitConverter.GetBytes(member.Id)); await author.ReadUntil(1,348); await Pending(false);
            await Submit();
            await author.Send(349,[]);
            var list = new PacketReader((await author.ReadUntil(1,349)).Body);
            if (list.Byte() != 1 || list.I32() != 1 || list.I32() != member.Id || !list.Dstr(29).SequenceEqual(member.Name)
                || list.Byte() != member.Job || list.Byte() != member.GrowType || list.Byte() != member.Level ||
                list.Byte() != guest.Sex || !list.Dstr(25).SequenceEqual("invite me"u8)) throw new InvalidDataException("Guild applicant record");
            await applicant.DisposeAsync();
            await author.Send(347,BitConverter.GetBytes(member.Id));
            var approved = new PacketReader((await author.ReadUntil(1,347)).Body);
            if (approved.Byte() != 1 || approved.I32() != member.Id) throw new InvalidDataException("Offline approval");
            await using var again = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await again.Login(guest.Login); await again.Select();
            await again.Send(345,apply.ToArray());
            if ((await again.ReadUntil(1,345)).Body[1] != 18 ||
                store.LoadCharacter(guest.Id,member.Id,template,archive).State.GuildId != guild) throw new InvalidDataException("Joined membership");
            Console.WriteLine("PASS named guild lookup, application, duplicate refusal, pending info, owner list, cancel, deny and offline approval");
            return;
        }
        if (growthOnly)
        {
            settings.Dispose(); // ServerHost holds its own archive snapshot.
            await using var ordinary = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
            await ordinary.Login(guest.Login); await ordinary.Select();
            await ordinary.Send(73, []);
            if ((await ordinary.ReadUntil(1,73)).Body[1] != 83) throw new InvalidDataException("Member upgrade permission");
            await author.Send(73, []);
            if ((await author.ReadUntil(1,73)).Body[1] != 22) throw new InvalidDataException("Guild fund eligibility");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.Parameters.AddWithValue("$guild", created.Owner.State.GuildId);
            cmd.CommandText = "UPDATE native_guild_finance SET level=1,fund=350000 WHERE guild_id=$guild";
            cmd.ExecuteNonQuery();
            await author.Send(73, []);
            if ((await author.ReadUntil(1,73)).Body[1] != 84) throw new InvalidDataException("Guild experience eligibility");
            cmd.CommandText = "INSERT INTO native_guild_progress(guild_id,experience) VALUES($guild,4893)";
            cmd.ExecuteNonQuery();
            byte[] altered = NativePvfFixture.ChangeAfter(archive, guildScript, "[guild levelup cost]", 5, 4893);
            altered = NativePvfFixture.ChangeAfter(archive, guildScript, "[guild levelup price]", 4, 31, altered);
            string next = Path.Combine(directory, "next.pvf");
            NativePvfFixture.Write(archive, next, new Dictionary<string, byte[]> { [guildScript] = altered });
            File.Move(next, fixture, true);
            byte[] upgrade = author.Encode(73, []);
            cmd.CommandText = "CREATE TRIGGER deny_levelup BEFORE UPDATE ON native_guild_progress BEGIN SELECT RAISE(ABORT,'guild growth fault'); END";
            cmd.ExecuteNonQuery();
            await author.Write(upgrade);
            if ((await author.ReadUntil(1,73)).Body[1] != 34) throw new InvalidDataException("Guild upgrade fault");
            cmd.CommandText = "SELECT fund FROM native_guild_finance WHERE guild_id=$guild";
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 350000) throw new InvalidDataException("Guild upgrade rollback");
            cmd.CommandText = "DROP TRIGGER deny_levelup"; cmd.ExecuteNonQuery();
            await author.Write(upgrade);
            if ((await author.ReadUntil(1,73)).Body[0] != 1) throw new InvalidDataException("Live PVF upgrade");
            await author.Write(upgrade);
            await author.Send(67, []); await author.ReadUntil(1,67);
            cmd.CommandText = """
                SELECT count(*) FROM native_guild_finance f JOIN native_guild_progress p USING(guild_id)
                WHERE guild_id=$guild AND level=2 AND fund=40000 AND skill_points=1 AND experience=4893
                """;
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 1) throw new InvalidDataException("Guild upgrade balances");
            Console.WriteLine("PASS guild level up, authority, insufficient funds and experience, PVF replacement, transaction retry and replay");
            return;
        }
        if (rosterOnly)
        {
            async Task CheckMembers(ushort opcode, params (LocalCharacter Role, byte Channel, byte Grade)[] expected)
            {
                await author.Send(opcode, []);
                var packet = new PacketReader((await author.ReadUntil(1, opcode)).Body);
                if (packet.Byte() != 1 || packet.I32() != created.Owner.State.GuildId || !packet.Dstr(22).SequenceEqual("Board"u8) ||
                    packet.I32() != 0 || packet.U16() != 2 || packet.Byte() != expected.Length)
                    throw new InvalidDataException("公会名单的总人数或本页人数错误。");
                foreach (var row in expected)
                {
                    if (!packet.Dstr(29).SequenceEqual(row.Role.Name) || packet.Dstr(20).Length != 0 ||
                        packet.U16() != row.Role.Level || packet.Byte() != row.Role.Job || packet.Byte() != row.Role.GrowType ||
                        packet.Byte() != row.Channel || packet.Byte() != 1 || packet.Byte() != 0 || packet.Byte() != row.Grade || packet.I32() < 0)
                        throw new InvalidDataException("公会成员信息错误。");
                }
            }
            await CheckMembers(67, (role,11,1));
            await CheckMembers(140, (role,11,1), (member,255,0));
            await using var second = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
            await second.Login(guest.Login);
            await second.Select();
            await CheckMembers(67, (role,11,1), (member,11,0));
            Console.WriteLine("PASS guild roster includes offline members on request, online count, ranks and channel");
            return;
        }
        byte[] donation = author.Encode(343, BitConverter.GetBytes(40));
        await author.Write(donation);
        if ((await author.ReadUntil(1,343)).Body[0] != 1) throw new InvalidDataException("捐款未受理。");
        await author.Write(donation);
        if ((await author.ReadUntil(1,343)).Body[0] != 0) throw new InvalidDataException("捐款重放。");
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open(); using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT fund FROM native_guild_finance";
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 40 ||
                store.LoadCharacter(account.Id,role.Id,template,archive).State.Money != created.Owner.State.Money - 40)
                throw new InvalidDataException("公会或角色余额错误。");
        }
        await using var viewer = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await viewer.Login(guest.Login); await viewer.Select();
        int newest = 0;
        for (int i = 0; i < 11; i++)
        {
            using var write = new PacketWriter(); write.Ascii($"Message {i}");
            await author.Send(338, write.ToArray());
            var r = new PacketReader((await author.ReadUntil(1,338)).Body);
            if (r.Byte() != 1 || r.Byte() != i + 1 || r.Byte() != Math.Min(10, i + 1) ||
                r.Byte() != 1 || r.Byte() != role.Job || r.Byte() != 1 || !r.Dstr(30).SequenceEqual(role.Name))
                throw new InvalidDataException($"留言分页或发帖身份异常 {i}。");
            newest = r.I32(); r.I32();
            if (r.Ascii(119) != $"Message {i}") throw new InvalidDataException("留言排序或正文错误。");
        }
        await viewer.Send(337, [0]);
        var first = (await viewer.ReadUntil(1,337)).Body;
        var last = (await viewer.ReadUntil(1,337)).Body;
        if (!first.AsSpan().StartsWith(new byte[] {1,11,10,1,role.Job,0}) || !last.AsSpan().StartsWith(new byte[] {1,11,1}))
            throw new InvalidDataException("其他成员看不到完整留言。");
        await viewer.Send(339, BitConverter.GetBytes(newest));
        if ((await viewer.ReadUntil(1,339)).Body[0] != 0) throw new InvalidDataException("成员删除了他人留言。");
        await author.Send(339, BitConverter.GetBytes(newest));
        if ((await author.ReadUntil(1,339)).Body[0] != 1) throw new InvalidDataException("作者删帖失败。");
        await viewer.Send(337, [1]);
        if (!(await viewer.ReadUntil(1,337)).Body.AsSpan().StartsWith(new byte[] {1,10,10}))
            throw new InvalidDataException("删帖后刷新不正确。");
        Console.WriteLine("PASS guild donation atomic balances and replay, board write, pagination, membership and deletion");
    }
}
