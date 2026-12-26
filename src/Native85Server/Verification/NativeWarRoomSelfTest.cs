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
        int weightIndex = -1;
        for (int i = 0; i + 1 < tokens.Count; i++)
        {
            if(tokens[i].Text!="[server]" || tokens[i+1].ScanInt(channelFile)!=3) continue;
            int at=i+2;
            while(at<tokens.Count && tokens[at].Type!=5)
            {
                int rowAt=at;
                var row=ChannelCatalog.ReadRow(tokens,ref at,3,out var table);
                if(row.ChannelId!=11) continue;
                weightIndex=rowAt+(table.HasValue ? 8 : 7);
                break;
            }
            break;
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
                        if(!hits && !finish && job==1)
                        {
                            level.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Coins',4,'$.PaidCoins',4) WHERE character_id=$id";
                            level.ExecuteNonQuery();
                        }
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
                    if(!finish && !hits)
                    {
                        // Player 0 triggered the spawn via CMD439 above. Consume that reply before measuring deaths.
                        await players[0].ReadUntil(1,439);
                        int Coins(int seat)
                        {
                            var actor=roles[seat].Role;
                            return store.LoadCharacter(actor.AccountId,actor.Id,resources.Templates[actor.Job],resources.Archive).State.Coins;
                        }
                        async Task Fall(byte victim,byte killer)
                        {
                            var peer=players[victim];
                            await peer.Send(439,[]);await peer.ReadUntil(1,439);
                            int mark=peer.Seen.Count;
                            var death=peer.Encode(92,[killer]);
                            await peer.Write(death);await peer.Write(death);
                            await peer.Send(439,[]);await peer.ReadUntil(1,439);
                            var lost=peer.Seen.Skip(mark).SingleOrDefault(p=>p.Class==0 && p.Id==95);
                            if(lost==null || lost.Body[0]!=victim || lost.Body[1]!=0 || lost.Body[2]!=0 ||
                                BitConverter.ToUInt16(lost.Body,3)!=(killer==255 ? 0 : 30) ||
                                BitConverter.ToUInt16(lost.Body,5)!=(killer==255 ? ushort.MaxValue : worldIds[killer]))
                                throw new InvalidDataException($"war death expected seat {victim}, killer {killer}, received {string.Join(',',peer.Seen.Skip(mark).Select(p=>$"{p.Class}/{p.Id}/{Convert.ToHexString(p.Body)}"))}");
                        }
                        async Task Revive(int payer,ushort target,int error)
                        {
                            var peer=players[payer];var frame=peer.Encode(41,BitConverter.GetBytes(target));
                            await peer.Write(frame);var ack=(await peer.ReadUntil(1,41)).Body;
                            if(error!=0)
                            {
                                if(ack[0]!=0 || ack[1]!=error) throw new InvalidDataException($"war revival expected {error}, got {ack[0]}/{ack[1]}");
                                return;
                            }
                            if(ack[0]!=1 || BitConverter.ToUInt16(ack,1)!=target || ack[3]!=0)
                                throw new InvalidDataException("war revival acknowledgement");
                            await peer.Write(frame);
                            if((await peer.ReadUntil(1,41)).Body[0]!=0) throw new InvalidDataException("war revival replay");
                        }
                        await Fall(0,1);
                        if(!(await players[2].ReadUntil(1,92)).Body.AsSpan().StartsWith(new byte[]{1,1}))
                            throw new InvalidDataException("war killer slot broadcast");
                        await Revive(0,worldIds[0],17);
                        await Revive(1,ushort.MaxValue,21);
                        await Revive(1,worldIds[1],18);
                        using(var failedPayment=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                            {DataSource=Path.Combine(directory,"native85.db")}.ToString()))
                        {
                            failedPayment.Open();using var sql=failedPayment.CreateCommand();
                            sql.CommandText="CREATE TRIGGER fail_war_coin BEFORE UPDATE ON character_world_state WHEN json_extract(NEW.document,'$.Coins')<json_extract(OLD.document,'$.Coins') BEGIN SELECT RAISE(ABORT,'coin fixture'); END";
                            sql.ExecuteNonQuery();
                            try
                            {
                                await Revive(1,worldIds[0],17);
                                if(Coins(1)!=4) throw new InvalidDataException("战场复活写入失败仍扣币");
                            }
                            finally {sql.CommandText="DROP TRIGGER fail_war_coin";sql.ExecuteNonQuery();}
                        }
                        for(int used=1;used<=3;used++)
                        {
                            await Revive(1,worldIds[0],0);
                            var raised=(await players[2].ReadUntil(0,95)).Body;
                            if(raised[1]==0) raised=(await players[2].ReadUntil(0,95)).Body;
                            if(!raised.AsSpan().StartsWith(new byte[]{0,1,1,0,0,0,0}) || Coins(1)!=4-used || Coins(0)!=0)
                                throw new InvalidDataException("war payer, target or balance mismatch");
                            await Fall(0,255);
                        }
                        await Revive(1,worldIds[0],22);
                        await Fall(1,255);await Fall(2,255);
                        clock.Now=clock.Now.AddMilliseconds(9999);
                        await players[0].Send(439,[]);await players[0].ReadUntil(1,439);
                        if(players[0].Seen.Any(p=>p.Class==0 && p.Id==10)) throw new InvalidDataException("premature war defeat");
                        clock.Now=clock.Now.AddMilliseconds(1);await players[0].Send(439,[]);
                        foreach(var peer in players)
                            if(!(await peer.ReadUntil(0,10)).Body.AsSpan().StartsWith(new byte[]{0,4}))
                                throw new InvalidDataException("war defeat walkout reason");
                        await players[0].Send(90,[0,0]);
                        if(!(await players[0].ReadUntil(1,90)).Body.AsSpan().StartsWith(new byte[]{0,30}))
                            throw new InvalidDataException("war defeat reentry interval");
                        clock.Now=clock.Now.AddSeconds(resources.WarRooms.BanSeconds);
                        await players[0].Send(90,[0,0]);
                        if((await players[0].ReadUntil(1,90)).Body[0]!=1) throw new InvalidDataException("战场禁入期满未释放");
                        Console.WriteLine("PASS war death, paid target revival, quota, replay, all-dead timeout and reentry lock");
                    }
                    if(finish)
                    {
                        var field=new NativeWarField(resources.Archive,resources.Dungeons.Get(2000));
                        await players[2].Send(92,[255]);
                        var fallen=(await players[2].ReadUntil(0,95)).Body;
                        if(fallen[0]!=2 || fallen[1]!=0) throw new InvalidDataException("战场换波前死亡状态错误");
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
                            if(step==0 && !players[2].Seen.Any(p=>p.Class==0 && p.Id==95 &&
                                p.Body.AsSpan().StartsWith(new byte[]{2,1,0,0,0,0,0})))
                                throw new InvalidDataException("战场换波应免费复活倒地队员");
                            stateChange.U16();stateChange.U16();
                            if(stateChange.Byte()!=(step==field.Steps-1 ? 5 : 4)) throw new InvalidDataException("清场阶段错误。");
                            if(step==0 || step==field.Steps-1)
                            {
                                var peer=players[2];
                                int lifeStart=peer.Seen.Count;
                                await peer.Send(92,[255]);await peer.Send(439,[]);await peer.ReadUntil(1,439);
                                var life=peer.Seen.Skip(lifeStart).Where(p=>p.Class==0 && p.Id==95).ToArray();
                                if(life.Length!=1 || life[0].Body[0]!=2 || life[0].Body[1]!=0)
                                    throw new InvalidDataException($"war clear step {step+1}: expected dead seat 2, got {life.Length} transitions");
                                if(step==0)
                                {
                                    await peer.Send(41,BitConverter.GetBytes(worldIds[2]));
                                    if(!(await peer.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{0,17}))
                                        throw new InvalidDataException("war intermission must check the payer's coin balance");
                                }
                            }
                        }
                        var payout=new PacketReader(players[2].Seen.Single(p=>p.Class==0 && p.Id==92).Body);
                        payout.Byte();payout.Byte();payout.I32();
                        if(payout.I32()<=0) throw new InvalidDataException("战场结算无基础经验。");
                        var ranking=new PacketReader(players[2].Seen.Single(p=>p.Class==0 && p.Id==96).Body);
                        if(ranking.Byte()!=3 || ranking.Byte()!=1) throw new InvalidDataException("战场排名未使用实际积分。");
                        foreach(var pair in roles)
                        {
                            var saved=store.LoadCharacter(pair.Role.AccountId,pair.Role.Id,resources.Templates[pair.Role.Job],resources.Archive);
                            if(saved.State.Experience<=pair.Before.Experience) throw new InvalidDataException("战场经验未入库。");
                        }
                        Console.WriteLine($"PASS war-room full victory: {field.Steps} waves, actual kills, per-member experience and ranked seats");
                        clock.Now=clock.Now.AddSeconds(24);
                        await players[2].Send(439,[]);
                        if(!(await players[2].ReadUntil(0,95)).Body.AsSpan().StartsWith(new byte[]{2,1,0,0,0,0,0}))
                            throw new InvalidDataException("war results timer did not revive the fallen member");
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
                        var field=new NativeWarField(resources.Archive,resources.Dungeons.Get(2000));
                        clock.Now=clock.Now.AddSeconds(field.BattleMilliseconds/1000);
                        var victim=players[2];
                        await victim.Send(439,[]);await victim.ReadUntil(1,439);
                        int lifeStart=victim.Seen.Count;
                        for(int n=0;n<2;n++)
                        {
                            await victim.Send(92,[255]);await victim.Send(439,[]);await victim.ReadUntil(1,439);
                        }
                        var life=victim.Seen.Skip(lifeStart).Where(p=>p.Class==0 && p.Id==95).Select(p=>p.Body[1]);
                        if(!life.SequenceEqual(new byte[]{0,1,0,1}) || victim.Seen.Skip(lifeStart).Count(p=>p.Class==0 && p.Id==342)!=1)
                            throw new InvalidDataException("war timeout intermission expected two revivals and one penalty");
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
        var solo=store.Characters(account.Id).Single();
        store.SetTutorialFlag(account.Id,solo.Id,31);
        using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            db.Open(); using var seed=db.CreateCommand();
            seed.CommandText="UPDATE characters SET level=25 WHERE id=$role; UPDATE character_world_state SET document=json_set(document,'$.Village',2) WHERE character_id=$role; INSERT INTO gm_manifest(m_id,level) VALUES($account,1)";
            seed.Parameters.AddWithValue("$role",solo.Id); seed.Parameters.AddWithValue("$account",account.Id); seed.ExecuteNonQuery();
        }
        store.PickupMonsterGold(account.Id,solo.Id,resources.Templates[1],resources.Archive,15000);
        await using var client = await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token);
        await client.Login(account.Login);
        await client.Select();
        var frame = client.Seen.FirstOrDefault(p=>p.Class==0 && p.Id==87) ?? await client.ReadUntil(0,87);
        CheckRooms(frame.Body,1);
        CheckRooms(resources.WarRooms.List(channel.Port,0),3);
        Console.WriteLine("PASS war-room schedule: modified channel weight, peak slots, current open count, midnight wrap and six empty seats");
        async Task Gm(string text)
        {
            using var w=new PacketWriter();w.Ascii("//"+text);
            await client.Send(176,w.ToArray());
        }
        await Gm(resources.GameMasterCommands.StartMode!);
        await Gm("townatk 60");
        await client.ReadUntil(0,241);
        await Gm("move 1 500 300");
        var mobs=new PacketReader((await client.ReadUntil(0,238)).Body);
        if(mobs.Byte()==0) throw new InvalidDataException("城镇入侵没有生成怪物。");
        ushort invasionUid=mobs.U16(); mobs.U16();mobs.Byte();
        var x=mobs.U16();var y=mobs.U16();
        await Gm($"move 1 {x} {y}"); await client.Send(439,[]); await client.ReadUntil(1,439);
        using var target=new PacketWriter();target.U16(invasionUid);
        await client.Send(263,target.ToArray());
        if((await client.ReadUntil(1,263)).Body[0]!=1) throw new InvalidDataException("入侵复活场未开启");
        await client.Send(37,new byte[8]);await client.ReadUntil(0,30);
        WorldState Reload()=>store.LoadCharacter(account.Id,solo.Id,resources.Templates[1],resources.Archive).State;
        async Task Sync(){await client.Send(439,[]);await client.ReadUntil(1,439);}
        async Task<byte[]> Die()
        {
            int at=client.Seen.Count;
            await client.Send(40,[1,0,2,0]);await Sync();
            var death=client.Seen.Skip(at).SingleOrDefault(p=>p.Class==0 && p.Id==32 && p.Body[2]==0);
            if(death==null) throw new InvalidDataException("入侵战未收到死亡通知");
            return death.Body[..2];
        }
        var fallenUid=await Die();
        await client.Send(41,fallenUid);
        if(!(await client.ReadUntil(1,41)).Body.AsSpan().StartsWith(new byte[]{0,17}) || Reload().Coins!=0)
            throw new InvalidDataException("入侵战无币复活未拒绝");
        using(var coinDb=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {DataSource=Path.Combine(directory,"native85.db")}.ToString()))
        {
            coinDb.Open();using var grant=coinDb.CreateCommand();
            grant.CommandText="UPDATE character_world_state SET document=json_set(document,'$.Coins',1,'$.PaidCoins',1) WHERE character_id=$role";
            grant.Parameters.AddWithValue("$role",solo.Id);grant.ExecuteNonQuery();
        }
        var preFight=Reload();
        clock.Now=clock.Now.AddMilliseconds(2999);
        await client.Send(41,fallenUid);
        var revival=(await client.ReadUntil(1,41)).Body;
        if(revival[0]!=1 || revival[3]!=0 || Reload().Coins!=preFight.Coins-1)
            throw new InvalidDataException($"入侵战复活失败，余额 {preFight.Coins}，回包 {Convert.ToHexString(revival)}");
        clock.Now=clock.Now.AddMilliseconds(1);await Sync();
        await Die();
        int mark=client.Seen.Count;
        clock.Now=clock.Now.AddSeconds(3);await Sync();
        if(!client.Seen.Skip(mark).Any(p=>p.Class==0 && p.Id==24) || Reload().Stamina!=preFight.Stamina)
            throw new InvalidDataException("入侵战全灭三秒未无虚弱回城");
        var ghost=client.Seen.Skip(mark).Single(p=>p.Class==0 && p.Id==389).Body;
        if(BitConverter.ToInt32(ghost)!=30 || BitConverter.ToInt32(ghost,4)!=30)
            throw new InvalidDataException("入侵战失败缺少 30 秒幽灵倒计时");
        clock.Now=clock.Now.AddSeconds(30);
        Console.WriteLine("PASS village invasion: death, paid revival before 3s, defeat and release without weakness");
        await client.Send(263,target.ToArray());
        if((await client.ReadUntil(1,263)).Body[0]!=1) throw new InvalidDataException("入侵怪物未开启实例。");
        await client.Send(37,new byte[8]);await client.ReadUntil(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);
        await Gm("kill"); await client.Send(439,[]);await client.ReadUntil(1,439);
        await client.Send(264,[]);
        if((await client.ReadUntil(0,249)).Body[0]!=1 || (await client.ReadUntil(1,264)).Body[0]!=1)
            throw new InvalidDataException("入侵怪物未按实际清房结算。");
        await Gm("townatk success"); await client.ReadUntil(0,242);
        var outcome=await client.ReadUntil(0,553);
        if(outcome.Body[0]!=0) throw new InvalidDataException("防守成功标记错误。");
        await Gm("townatk 60");await client.ReadUntil(0,241);
        await Gm("townatk fail");await client.ReadUntil(0,242);
        if((await client.ReadUntil(0,553)).Body[0]!=1) throw new InvalidDataException("防守失败标记错误。");
        await Gm("townatk end");
        var reset=await client.ReadUntil(0,553);
        if(reset.Body[0]!=1 || reset.Body[1]!=2) throw new InvalidDataException("城镇入侵结局未清除。");
        Console.WriteLine("PASS village invasion start, real actor, fight, clear, return, success/failure and reset");
        await Gm("sdale 10");
        await Gm("move 7 700 300");
        await client.Send(439,[]);await client.ReadUntil(1,439);
        await client.Send(15,[]);await client.ReadUntil(0,27);
        await client.Send(16,[100,0,0,0,0]);
        var daleRoom=await client.ReadUntil(0,29);
        if(BitConverter.ToUInt16(daleRoom.Body,14)!=12000) throw new InvalidDataException("南部溪谷普通入场未加载原生起始地图。");
        await client.Send(37,new byte[8]);await client.ReadUntil(0,(ushort)NotificationType.ENUM_NOTIPACKET_FINISH_LOADING);
        await client.Send(42,[]);await client.ReadUntil(0,24);
        Console.WriteLine("PASS GM sdale via town area 7, CMD15/16 to real map 12000, load and town return");
        await client.Send(90,[0,0]);
        if((await client.ReadUntil(1,90)).Body[0]!=1) throw new InvalidDataException("单人战场入座失败。");
        var before=store.LoadCharacter(account.Id,solo.Id,resources.Templates[1],resources.Archive).State;
        using var mode=new PacketWriter(); mode.Ascii("//"+resources.GameMasterCommands.StartMode);
        await client.Send(176,mode.ToArray());
        using var start=new PacketWriter(); start.Ascii("//startwarroom");
        var command=client.Encode(176,start.ToArray());
        await client.Write(command); await client.Write(command);
        await client.ReadUntil(0,90);
        clock.Now=clock.Now.AddMilliseconds(resources.WarRooms.ReadyMilliseconds);
        await client.Send(439,[]); await client.ReadUntil(1,439);
        clock.Now=clock.Now.AddSeconds(11);
        await client.Send(439,[]);
        var soloWave=new PacketReader((await client.ReadUntil(0,91)).Body);
        var after=store.LoadCharacter(account.Id,solo.Id,resources.Templates[1],resources.Archive).State;
        if(soloWave.Byte()!=30 || soloWave.U16()==0 || before.Money-after.Money!=resources.WarRooms.EntryFee(2) || after.Fatigue-before.Fatigue!=4)
            throw new InvalidDataException("单人 GM 战场未按一人开场、扣费及刷怪。");
        Console.WriteLine("PASS solo GM war-room countdown, first wave, persisted entry fee and fatigue after command replay");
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
