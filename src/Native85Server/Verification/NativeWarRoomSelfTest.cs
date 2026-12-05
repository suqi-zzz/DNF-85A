using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeWarRoomSelfTest
{
    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now = new(2026, 11, 28, 17, 30, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    internal static async Task Run(NativePvfArchive source, string directory, bool seats = false,bool battle=false,bool hits=false,bool finish=false)
    {
        const string channelFile = "etc/channel_info.etc", warFile = "etc/wararea.etc";
        var tokens = source.Tokens(channelFile);
        int group = 0, weightIndex = -1;
        for (int i = 0; i + 16 <= tokens.Count; i++)
        {
            if (tokens[i].Text == "[server]") group = tokens[++i].ScanInt(channelFile);
            else if (group == 3 && tokens[i].Type == 2 && tokens[i].Integer == 11 && tokens[i+1].Type == 9)
            { weightIndex = i + 8; break; }
        }
        if (weightIndex < 0) throw new InvalidDataException("缺少测试频道。");
        string fixture = Path.Combine(directory, "warroom.pvf");
        NativePvfFixture.Write(source, fixture, new Dictionary<string, byte[]> {
            [channelFile] = NativePvfFixture.ChangeToken(source,channelFile,tokens[weightIndex],BitConverter.SingleToUInt32Bits(0.5f)),
            [warFile] = NativePvfFixture.ChangeAfter(source,warFile,"[counter]",1,2)
        });
        using var fixtureArchive = new NativePvfArchive(fixture);
        var fixtureChannels = ChannelCatalog.Enabled(fixtureArchive);
        using var resources = new NativePvfResources(fixture, 1, fixtureChannels);
        var channel = resources.Channels.Single(c => c.ChannelId == 11);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var account = store.Login("war-rooms",20,1);
        if (store.Create(account,"WarRooms"u8.ToArray(),resources.Templates[1]) != 0)
            throw new InvalidDataException("战场夹具建角失败。");
        using var log = new StringWriter();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var clock=new Clock();
        await using var host = new ServerHost(resources.Archive, directory, log, clock, channelsForTest: fixtureChannels);
        if (seats)
        {
            var players = new List<NativeNetworkRecoverySelfTest.Client>();
            var roles=new List<(LocalCharacter Role,WorldState Before)>();
            var worldIds=new List<ushort>();
            try
            {
                foreach (byte job in new byte[]{0,1,11})
                {
                    var user = store.Login("war-player"+job,20,1);
                    if (store.Create(user,System.Text.Encoding.ASCII.GetBytes("Battle"+(char)('A'+job)),resources.Templates[job])!=0)
                        throw new InvalidDataException("战场队员创建失败。");
                    var role = store.Characters(user.Id).Single();
                    store.SetTutorialFlag(user.Id,role.Id,31);
                    using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder {
                        DataSource=Path.Combine(directory,"native85.db") }.ToString());
                    db.Open(); using var level = db.CreateCommand();
                    level.CommandText="UPDATE characters SET level=25 WHERE id=$id";
                    level.Parameters.AddWithValue("$id",role.Id); level.ExecuteNonQuery();
                    if(battle)
                    {
                        store.PickupMonsterGold(user.Id,role.Id,resources.Templates[job],resources.Archive,15000);
                        roles.Add((role,store.LoadCharacter(user.Id,role.Id,resources.Templates[job],resources.Archive).State));
                    }
                    var peer=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
                    players.Add(peer);
                    await peer.Login(user.Login); await peer.Select();
                    await peer.Send(90,[1,0]);
                    if (!(await peer.ReadUntil(1,90)).Body.AsSpan().StartsWith(new byte[]{0,19}))
                        throw new InvalidDataException("关闭的战场仍可入座。");
                    await peer.Send(90,[0,0]);
                    if ((await peer.ReadUntil(1,90)).Body[0]!=1) throw new InvalidDataException("战场未接受队员。");
                    var update=new PacketReader((await peer.ReadUntil(0,89)).Body);
                    if(update.U16()!=0 || update.Byte()!=1 || update.Byte()!=players.Count-1 ||
                        update.Byte()!=0) throw new InvalidDataException("战场席位通知错误。");
                    worldIds.Add(update.U16());
                }
                foreach (var peer in players) await peer.ReadUntil(0,90);
                if(battle)
                {
                    clock.Now=clock.Now.AddMilliseconds(resources.WarRooms.ReadyMilliseconds);
                    await players[0].Send(439,[]); await players[0].ReadUntil(1,439);
                    await players[1].Send(439,[]); await players[1].ReadUntil(1,439);
                    clock.Now=clock.Now.AddSeconds(11);
                    await players[0].Send(439,[]);
                    var spawn=(await players[2].ReadUntil(0,91)).Body;
                    var r=new PacketReader(spawn);int max=r.Byte(),count=r.U16();
                    if(max!=30 || count==0) throw new InvalidDataException("战场第一批刷怪缺失。");
                    var ids=new HashSet<ushort>();
                    ushort firstUid=0;byte firstGroup=0;
                    for(int i=0;i<count;i++)
                    {
                        ushort uid=r.U16();byte groupIndex=r.Byte();
                        if(!ids.Add(uid) || groupIndex>3 || r.Byte()!=30) throw new InvalidDataException("战场首批怪物编号或等级有误。");
                        if(i==0) { firstUid=uid;firstGroup=groupIndex; }
                        r.Byte();r.Byte();r.U16();
                    }
                    var otherWave=await players[1].ReadUntil(0,91);
                    if(!spawn.SequenceEqual(otherWave.Body)) throw new InvalidDataException("队员收到不同的怪物。");
                    foreach(var pair in roles)
                    {
                        var saved=store.LoadCharacter(pair.Role.AccountId,pair.Role.Id,resources.Templates[pair.Role.Job],resources.Archive);
                        if(pair.Before.Money-saved.State.Money!=resources.WarRooms.EntryFee(2) || saved.State.Fatigue-pair.Before.Fatigue!=4)
                            throw new InvalidDataException("战场开场扣款或疲劳错误。");
                    }
                    Console.WriteLine($"PASS war battle: three clients, timed lock and start, {count} shared spawns, entry gold and fatigue");
                    if(finish)
                    {
                        var field=new NativeWarField(resources.Archive,resources.Dungeons.Get(2000));
                        for(int step=0;step<field.Steps;step++)
                        {
                            if(step>0)
                            {
                                clock.Now=clock.Now.AddSeconds(10);
                                await players[0].Send(439,[]);
                                var wave=new PacketReader((await players[2].ReadUntil(0,91)).Body);
                                wave.Byte();int size=wave.U16();ids.Clear();
                                for(int i=0;i<size;i++){ids.Add(wave.U16());wave.Bytes(6);}
                            }
                            foreach(var uid in ids)
                            {
                                var report=NativeNetworkGlobalTutorialSelfTest.DieMonster(uid);
                                System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(2),worldIds[1]);
                                await players[0].Send(39,report);
                                var killed=new PacketReader((await players[2].ReadUntil(0,38)).Body);
                                if(killed.U16()!=uid) throw new InvalidDataException("战场击杀同步错误。");
                            }
                            var stateChange=new PacketReader((await players[2].ReadUntil(0,88)).Body);
                            stateChange.U16();stateChange.U16();
                            if(stateChange.Byte()!=(step==field.Steps-1 ? 5 : 4)) throw new InvalidDataException("清场阶段错误。");
                        }
                        var payout=new PacketReader((await players[2].ReadUntil(0,92)).Body);
                        payout.Byte();payout.Byte();payout.I32();
                        if(payout.I32()<=0) throw new InvalidDataException("战场结算无基础经验。");
                        var ranking=new PacketReader((await players[2].ReadUntil(0,96)).Body);
                        if(ranking.Byte()!=3 || ranking.Byte()!=1) throw new InvalidDataException("战场排名未使用实际积分。");
                        foreach(var pair in roles)
                        {
                            var saved=store.LoadCharacter(pair.Role.AccountId,pair.Role.Id,resources.Templates[pair.Role.Job],resources.Archive);
                            if(saved.State.Experience<=pair.Before.Experience) throw new InvalidDataException("战场经验未入库。");
                        }
                        Console.WriteLine($"PASS war-room full victory: {field.Steps} waves, actual kills, per-member experience and ranked seats");
                    }
                    if(hits)
                    {
                        async Task Hit(int health,int expected)
                        {
                            using var report=new PacketWriter();report.I32(firstUid);report.I32(health);
                            report.U16(worldIds[1]);report.U16(1);
                            await players[0].Send(374,report.ToArray());
                            var got=new PacketReader((await players[2].ReadUntil(0,337)).Body);
                            if(got.I32()!=firstUid || got.U16()!=worldIds[1] || got.I32()!=health || got.U16()!=expected)
                                throw new InvalidDataException("战场伤害分档或重复报分有误。");
                        }
                        await Hit(50,resources.WarRooms.HitPoints(100,50,firstGroup)!.Value);
                        await Hit(50,0);await Hit(75,0);
                        await Hit(0,resources.WarRooms.HitPoints(50,0,firstGroup)!.Value);
                        Console.WriteLine("PASS war-room WP: cross-seat attribution, skipped thresholds, repeated and increasing HP earn zero");
                    }
                    return;
                }
                await players[0].Send(91,[0,2]);
                var state=new PacketReader((await players[2].ReadUntil(0,89)).Body);
                if(state.U16()!=0 || state.Byte()!=1 || state.Byte()!=0 || state.Byte()!=2)
                    throw new InvalidDataException("战场状态更新未广播。");
                await players[0].Send(91,[0,255]);
                var leave=new PacketReader((await players[2].ReadUntil(0,89)).Body);
                if(leave.U16()!=0 || leave.Byte()!=1 || leave.Byte()!=0 || leave.Byte()!=255 || leave.U16()!=ushort.MaxValue)
                    throw new InvalidDataException("战场离座未清理。");
                Console.WriteLine("PASS war-room closed slot, three different jobs join, third player starts, seat state and leave broadcast");
            }
            finally { foreach(var peer in players) await peer.DisposeAsync(); }
            return;
        }
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await client.Login(account.Login);
        await client.Select();
        var frame = client.Seen.FirstOrDefault(p=>p.Class==0 && p.Id==87) ?? await client.ReadUntil(0,87);
        CheckRooms(frame.Body,1);
        CheckRooms(resources.WarRooms.List(channel.Port,0),3);
        Console.WriteLine("PASS war-room schedule: modified channel weight, peak slots, current open count, midnight wrap and six empty seats");
    }

    private static void CheckRooms(byte[] body, int open)
    {
        var r = new PacketReader(body);
        if (r.U16() != 3) throw new InvalidDataException("高峰房数不符。");
        for (int i=0; i<3; i++)
        {
            if (r.U16()!=i || r.Byte()!=0 || r.Byte()!=2 || r.Byte()!=i ||
                r.Byte()!=(i<open ? 0 : 255) || r.U16()!=2000)
                throw new InvalidDataException("战场编号、等级组或开放时段不符。");
            for (int seat=0; seat<6; seat++)
                if (r.Byte()!=255 || r.U16()!=ushort.MaxValue) throw new InvalidDataException("未分配的战场席位错误。");
        }
    }
}
