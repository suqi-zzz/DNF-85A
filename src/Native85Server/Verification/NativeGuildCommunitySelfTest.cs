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
        if (infoOnly)
        {
            const string skill = "skill/swordman/experienceup.skl";
            changes[skill] = NativePvfFixture.ChangeAfter(archive,skill,"[purchase gold]",1,12);
            NativePvfFixture.ChangeAfter(archive,skill,"[purchase gsp]",1,2,changes[skill]);
            NativePvfFixture.ChangeAfter(archive,skill,"[level info]",2,40,changes[skill]);
            NativePvfFixture.ChangeAfter(archive,guildScript,"[guild storage upgrade info]",2,10,replacement);
            NativePvfFixture.ChangeAfter(archive,guildScript,"[guild storage upgrade info]",3,7,replacement);
            NativePvfFixture.ChangeAfter(archive,guildScript,"[guild storage upgrade info]",4,2,replacement);
            NativePvfFixture.ChangeAfter(archive,guildScript,"[guild storage upgrade info]",5,3,replacement);
        }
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
        await author.Login(account.Login);
        if(applicationsOnly)
        {
            await author.Send(8,[0,0,2]);
            var list=(await author.ReadUntil(0,2)).Body;
            int equipment=10+2+4+role.Name.Length+6;
            int guildId=BitConverter.ToInt32(list,equipment+1+list[equipment]*22);
            if(guildId!=created.Owner.State.GuildId)
                throw new InvalidDataException($"Guild roster expected {created.Owner.State.GuildId}, got {guildId}");
        }
        await author.Select();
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
            if(!roster.Any(p=>p.Body.AsSpan().IndexOf(memo)>=0) || store.GuildInfo(member.Id)!.Value.Body.AsSpan().IndexOf(news)<0)
                throw new InvalidDataException("名单或公会资料没有保存新文本。");
            Console.WriteLine("PASS guild announcement authorization, live delivery, member memo and persisted roster");
            return;
        }
        if (infoOnly)
        {
            await author.Send(261, []);
            if (!(await author.ReadUntil(1,261)).Body.AsSpan().StartsWith(new byte[]{0,181}))
                throw new InvalidDataException("未建基地的公会不应打开仓库。");
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=database }.ToString());
            db.Open();
            using var sql = db.CreateCommand();
            byte[] itemRecord = new byte[53];
            BitConverter.GetBytes(1047).CopyTo(itemRecord,1);
            BitConverter.GetBytes(3).CopyTo(itemRecord,6);
            sql.CommandText = """
                INSERT INTO native_guild_agit VALUES($guild,1,8);
                INSERT INTO native_guild_cargo(guild_id,slot,record) VALUES($guild,6,$record);
                INSERT INTO native_guild_profile(guild_id,guild_points,rank,message,power_side,power_join_count)
                    VALUES($guild,37,4,X'616263',2,3);
                INSERT INTO native_guild_skill VALUES($guild,200,2),($guild,180,5);
                INSERT INTO native_guild_progress VALUES($guild,78,5)
                    ON CONFLICT(guild_id) DO UPDATE SET experience=78,skill_points=5;
                UPDATE native_guild_finance SET level=2,fund=304 WHERE guild_id=$guild
                """;
            sql.Parameters.AddWithValue("$record",itemRecord);
            sql.Parameters.AddWithValue("$guild",created.Owner.State.GuildId);
            sql.ExecuteNonQuery();
            await author.Send(261, []);
            var cargo = new PacketReader((await author.ReadUntil(1,261)).Body);
            if (cargo.Byte()!=1 || cargo.I32()!=8 || cargo.U16()!=1 || cargo.U16()!=6
                || itemRecord.Any(b => cargo.Byte()!=b)) throw new InvalidDataException("公会仓库容量或物品记录不符。");
            Console.WriteLine("PASS guild cargo CMD261: missing base rejected, saved capacity and sparse 53-byte item returned");
            using var moveCargo = new PacketWriter();
            moveCargo.U16(6); moveCargo.I32(1047); moveCargo.U16(1); moveCargo.I32(0);
            await author.Send(249, moveCargo.ToArray());
            if (!(await author.ReadUntil(1,249)).Body.AsSpan().StartsWith(new byte[]{1,6,0,1,0}))
                throw new InvalidDataException("公会仓库移动未回执。");
            await author.Send(249, moveCargo.ToArray());
            if (!(await author.ReadUntil(1,249)).Body.AsSpan().StartsWith(new byte[]{0,202,6,0,1,0}))
                throw new InvalidDataException("公会仓库过期物品号未被拒绝。");
            await author.Send(261, []);
            cargo = new PacketReader((await author.ReadUntil(1,261)).Body);
            if (cargo.Byte()!=1 || cargo.I32()!=8 || cargo.U16()!=1 || cargo.U16()!=1 || itemRecord.Any(b => cargo.Byte()!=b))
                throw new InvalidDataException("仓库移位后未保留完整物品记录。");
            Console.WriteLine("PASS guild cargo CMD249: member slot validation, move 6 to 1 and stale request rejection");
            var gem = NativeItemCatalog.For(settings.Archive).Get(1047);
            var grant = store.PickupMonsterStackable(account.Id, role.Id, template, settings.Archive,
                NativeItemFactory.Standalone.CreateDefault(gem, 4, 0));
            if (grant.Error != 0) throw new InvalidDataException("公会仓库测试物品未入库。");
            using var deposit = new PacketWriter();
            deposit.Byte(0); deposit.U16((ushort)grant.DestinationSlot); deposit.I32(gem.Id); deposit.I32(2); deposit.U16(5);
            byte[] push = author.Encode(247, deposit.ToArray());
            await author.Write(push);
            var depositAck = (await author.ReadUntil(1,247)).Body;
            if (depositAck[0] != 1 || BitConverter.ToUInt16(depositAck,8) != 1)
                throw new InvalidDataException($"公会仓库同物品叠加失败 {Convert.ToHexString(depositAck)}");
            await author.Write(push);
            if ((await author.ReadUntil(1,247)).Body[0] != 0) throw new InvalidDataException("重复存入未拒绝。");
            using var pop = new PacketWriter();
            pop.U16(1); pop.I32(gem.Id); pop.I32(4); pop.Byte(0);
            await author.Send(248, pop.ToArray());
            var popAck = (await author.ReadUntil(1,248)).Body;
            if (popAck[0] != 1 || BitConverter.ToInt32(popAck,6) != 4) throw new InvalidDataException("仓库拆栈取出失败。");
            var inventory = store.LoadCharacter(account.Id, role.Id, template, settings.Archive).State;
            if (inventory.Items.Where(i=>i.ItemId==gem.Id && i.Location=="main").Sum(i=>i.Count) != 6)
                throw new InvalidDataException("角色背包保留数量有误。");
            Console.WriteLine("PASS guild cargo CMD247/248: partial deposit merged into prior slot, replay rejected, partial withdrawal persisted");
            await author.Send(262, []);
            var history = (await author.ReadUntil(1,262)).Body;
            if (history[0] != 1 || BitConverter.ToInt32(history,1) != 2)
                throw new InvalidDataException("公会仓库历史缺少存取记录。");
            for (int i = 0; i < 2; i++)
            {
                int offset = 5 + i * 57;
                if (BitConverter.ToUInt32(history,offset) == 0 || history[offset + 4] != 2-i
                    || !history.AsSpan(offset + 5,role.Name.Length).SequenceEqual(role.Name)
                    || BitConverter.ToInt32(history,offset + 35) != gem.Id || BitConverter.ToInt32(history,offset + 39) != 4-2*i)
                    throw new InvalidDataException("公会仓库记录与实际操作不符。");
            }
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
            var atLogin=author.Seen.ToList();
            int actor=atLogin.FindIndex(p=>p.Class==0 && p.Id==24);
            if(actor<0 || atLogin.FindIndex(p=>p.Class==0 && p.Id==70)<=actor)
                throw new InvalidDataException("guild snapshot preceded local town actor");
            static void GradeBeforeInfo(List<NativePacket> packets,byte grade)
            {
                int rank=packets.FindIndex(p=>p.Class==0 && p.Id==127);
                if(rank<0 || rank<=packets.FindIndex(p=>p.Class==0 && p.Id==24) ||
                    rank>=packets.FindIndex(p=>p.Class==0 && p.Id==70) || packets[rank].Body[0]!=grade)
                    throw new InvalidDataException($"Missing guild member grade {grade} between town actor and guild info");
            }
            GradeBeforeInfo(atLogin,1);
            await author.Send(336,[]);
            CheckInfo(await author.ReadUntil(0,70),true);
            await using var reader = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
            await reader.Login(guest.Login); await reader.Select();
            var initial = reader.Seen.FirstOrDefault(p=>p.Class==0 && p.Id==70);
            CheckInfo(initial ?? await reader.ReadUntil(0,70),false);
            GradeBeforeInfo(reader.Seen,0);
            await reader.Send(261,[]);
            if (!(await reader.ReadUntil(1,261)).Body.AsSpan().StartsWith(new byte[]{0,36}))
                throw new InvalidDataException("公会仓库成员等级校验错误。");
            async Task UpgradeError(byte expected)
            {
                await author.Send(265,[]);
                if (!(await author.ReadUntil(1,265)).Body.AsSpan().StartsWith(new byte[]{0,expected}))
                    throw new InvalidDataException("公会仓库扩容拒绝原因有误。");
            }
            await UpgradeError(179);
            sql.CommandText="INSERT INTO native_guild_war_points VALUES($guild,9)";
            sql.ExecuteNonQuery();
            await UpgradeError(185);
            var material = NativeItemFactory.Standalone.CreateDefault(NativeItemCatalog.For(settings.Archive).Get(3261),3,0);
            if (store.PickupMonsterStackable(account.Id,role.Id,template,settings.Archive,material).Error!=0)
                throw new InvalidDataException("公会仓库扩容材料未入包。");
            byte[] upgradeFrame = author.Encode(265,[]);
            await author.Write(upgradeFrame);
            if ((await author.ReadUntil(1,265)).Body[0]!=1 || BitConverter.ToInt32((await author.ReadUntil(1,261)).Body,1)!=11)
                throw new InvalidDataException("扩容未使用本次隔离 PVF 的容量增量。");
            await author.Write(upgradeFrame);
            if ((await author.ReadUntil(1,265)).Body[0]!=0) throw new InvalidDataException("公会仓库重复扩容。");
            sql.CommandText="SELECT fund FROM native_guild_finance WHERE guild_id=$guild";
            if ((long)sql.ExecuteScalar()! != 294) throw new InvalidDataException("公会资金扣减有误。");
            sql.CommandText="SELECT points FROM native_guild_war_points WHERE guild_id=$guild";
            if ((long)sql.ExecuteScalar()! != 2 || store.LoadCharacter(account.Id,role.Id,template,settings.Archive)
                .State.Items.Single(i=>i.ItemId==3261).Count!=1) throw new InvalidDataException("公会战争点或扩容材料扣减有误。");
            Console.WriteLine("PASS guild cargo upgrade: current PVF changed capacity 8 to 11, funds, war points and material charged once");
            byte[] purchase = [0,1,201,0,1];
            await reader.Send(29,purchase);
            if ((await reader.ReadUntil(1,29)).Body[0] != 0) throw new InvalidDataException("普通成员购买公会技能。");
            byte[] frame = author.Encode(29,purchase);
            var statsBefore = store.LoadCharacter(account.Id,role.Id,template,settings.Archive).State;
            await author.Write(frame);
            var ack = (await author.ReadUntil(1,29)).Body;
            if (ack[0]!=1 || ack[6]!=1 || ack[7]!=255 || ack[8]!=201 || ack[9]!=1)
                throw new InvalidDataException("公会技能购买回执有误 "+Convert.ToHexString(ack));
            await author.Write(frame);
            if ((await author.ReadUntil(1,29)).Body[0]!=0) throw new InvalidDataException("公会技能重放。");
            var statsAfter = store.LoadCharacter(account.Id,role.Id,template,settings.Archive).State;
            if (statsBefore.Sp!=statsAfter.Sp || !statsBefore.Skills.SequenceEqual(statsAfter.Skills))
                throw new InvalidDataException("公会技能写入了个人技能树。");
            sql.CommandText = """
                SELECT count(*) FROM native_guild_finance f JOIN native_guild_progress p USING(guild_id)
                JOIN native_guild_skill s USING(guild_id) WHERE f.guild_id=$guild AND f.fund=282 AND p.skill_points=3
                AND s.skill_id=201 AND s.level=1
                """;
            if ((long)sql.ExecuteScalar()! != 1) throw new InvalidDataException("公会技能资源扣除有误。");
            Console.WriteLine("PASS guild skill CMD29: master purchase, PVF-specific gold and GSP, member rejection and replay");
            var masterOwner = store.LoadCharacter(account.Id,role.Id,template,settings.Archive);
            var guestOwner = store.LoadCharacter(guest.Id,member.Id,settings.Templates[member.Job],settings.Archive);
            var skills = NativeSkillCatalog.For(settings.Archive);
            if (skills.GuildExperienceRate(masterOwner.Character) != 40 || skills.GuildExperienceRate(guestOwner.Character) != 0)
                throw new InvalidDataException("公会经验技能未按职级与当前 PVF 生效。");
            var dungeon = settings.Dungeons.Get(1);
            var scene = NativeSoloDungeon.Load(settings,masterOwner,dungeon,0);
            var mob = scene.Monsters.Values.SelectMany(rows => rows).First(m=>m.Team==100 && m.Kind==0);
            var baseAward = settings.Economy.SoloMonsterExperience(dungeon,0,mob,masterOwner.Character.Level,store.MonsterRewards,false);
            var hunt = store.AwardSoloMonsterKill(account.Id,role.Id,settings,scene,mob,false);
            if (baseAward.Total < 3 || hunt.Award.Total != baseAward.Total + baseAward.Total * 40 / 100 ||
                hunt.Owner.State.Experience != masterOwner.State.Experience + hunt.Award.Total)
                throw new InvalidDataException("公会击杀经验未按交易金额到账。");
            Console.WriteLine($"PASS guild EXP: {baseAward.Total} base became {hunt.Award.Total} with the revised 40% skill; unranked member rate zero");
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
            var featured=store.GuildFeaturedMember(created.Owner.State.GuildId,false);
            var rotated=store.GuildFeaturedMember(created.Owner.State.GuildId,true);
            if(featured[0]!=1 || featured.AsSpan().SequenceEqual(rotated) ||
                !new LocalStore(database).GuildFeaturedMember(created.Owner.State.GuildId,false).AsSpan().SequenceEqual(rotated))
                throw new InvalidDataException("今日公会成员没有重新选出并持久化。");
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
            if((await other.ReadUntil(0,127)).Body[0]!=5) throw new InvalidDataException("离会未清除客户端职级");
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
            await author.Send(439,[]);await author.ReadUntil(1,439);
            int Reminders()=>author.Seen.Count(p=>p.Class==0 && p.Id==12 &&
                p.Body.AsSpan().IndexOf("申请加入公会"u8)>=0 && p.Body.AsSpan().IndexOf(member.Name)>=0);
            if(Reminders()!=1) throw new InvalidDataException("new application missing officer notification");
            await applicant.Send(345,apply.ToArray());
            if ((await applicant.ReadUntil(1,345)).Body[1] != 18) throw new InvalidDataException("Duplicate guild application");
            await author.Send(439,[]);await author.ReadUntil(1,439);
            if(Reminders()!=1) throw new InvalidDataException("duplicate application notified officers twice");
            await applicant.Send(349,[]);
            if ((await applicant.ReadUntil(1,349)).Body[1] != 36) throw new InvalidDataException("Applicant list permissions");
            await applicant.Send(346,BitConverter.GetBytes(guild)); await applicant.ReadUntil(1,346); await Pending(false);
            await Submit(); await author.Send(348,BitConverter.GetBytes(member.Id)); await author.ReadUntil(1,348); await Pending(false);
            await Submit();
            await author.Send(7,[]);await author.ReadUntil(1,7);await author.Select();
            await author.Send(439,[]);await author.ReadUntil(1,439);
            if(!author.Seen.Any(p=>p.Class==0 && p.Id==12 && p.Body.AsSpan().IndexOf("有 1 条入会申请待审核"u8)>=0))
                throw new InvalidDataException("pending application missing on officer login");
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
            int beforeUpgrade=author.Seen.Count;
            await author.Write(upgrade);
            if ((await author.ReadUntil(1,73)).Body[0] != 1) throw new InvalidDataException("Live PVF upgrade");
            await author.Write(upgrade);
            await author.Send(67, []); await author.ReadUntil(1,67);
            cmd.CommandText = """
                SELECT count(*) FROM native_guild_finance f JOIN native_guild_progress p USING(guild_id)
                WHERE guild_id=$guild AND level=2 AND fund=40000 AND skill_points=1 AND experience=4893
                """;
            if (Convert.ToInt32(cmd.ExecuteScalar()) != 1) throw new InvalidDataException("Guild upgrade balances");
            if (store.LoadCharacter(account.Id,role.Id,template,archive).State.GuildLevel!=2 ||
                store.LoadCharacter(guest.Id,member.Id,template,archive).State.GuildLevel!=2 ||
                !author.Seen.Skip(beforeUpgrade).Any(p=>p.Class==0 && p.Id==(ushort)NotificationType.ENUM_NOTIPACKET_GUILD_INFO))
                throw new InvalidDataException("guild promotion must refresh the panel and both members' basic information");
            int lookupStart=author.Seen.Count;
            await author.Send(74,[1,..BitConverter.GetBytes(created.Owner.State.GuildId)]);
            await author.Send(67,[]);await author.ReadUntil(1,67);
            var lookup=author.Seen.Skip(lookupStart).SingleOrDefault(p=>p.Class==1 && p.Id==74);
            if(lookup==null) throw new InvalidDataException("guild lookup after promotion unanswered");
            var summary=new PacketReader(lookup.Body);
            if(summary.Byte()!=1 || summary.Byte()!=1 || summary.I32()!=created.Owner.State.GuildId ||
                summary.Byte()!=2 || (summary.Byte()&2)==0 || !summary.Dstr(30).SequenceEqual(created.Owner.State.GuildName))
                throw new InvalidDataException("guild lookup after promotion differs from current role");
            await author.Send(74,[1,0,0,0,0]);
            if((await author.ReadUntil(1,74)).Body[1]!=34) throw new InvalidDataException("invalid guild key accepted");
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
