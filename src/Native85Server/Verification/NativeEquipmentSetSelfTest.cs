using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeEquipmentSetSelfTest
{
    internal static async Task Run(NativePvfArchive archive, string directory)
    {
        string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database);
        var account = store.Login("equipment-set", 20, 1);
        var template = CharacterTemplates.Load(archive)[0];
        if (store.Create(account, "Wardrobe"u8.ToArray(), template) != 0) throw new InvalidDataException("换装角色夹具。");
        var role = store.Characters(account.Id).Single();
        using(var resources=new NativePvfResources(archive.Path,1))
        {
            var armor=store.GmGiveSet(role,resources,100411);
            var armorIds=NativeEquipmentPartSets.For(resources.Archive).Resolve(100411,role.Job)!;
            var restoredArmor=store.LoadCharacter(account.Id,role.Id,template,archive).State;
            if(armor.Parts!=5 || !armorIds.All(part=>restoredArmor.Items.Count(i=>i.Location=="main" && i.ItemId==part.Id)==1))
                throw new InvalidDataException("216 套普通装备未完整入包。");
            var gunner=store.Login("set-gunner",20,1);
            if(store.Create(gunner,"GunnerSet"u8.ToArray(),resources.Templates[2])!=0) throw new InvalidDataException("装扮套装夹具失败。");
            var avatarRole=store.Characters(gunner.Id).Single();
            int occupied=0;
            while(occupied+8<=105)
            {
                var granted=store.GmGiveSet(avatarRole,resources,48823);
                occupied+=8;
                if(granted.Parts!=8 || granted.Owner.State.Items.Count(i=>i.Location=="avatar" && i.Avatar!=null)!=occupied)
                    throw new InvalidDataException("48823 上衣及七个装扮部件未完整入包。");
            }
            if(store.GmGiveSet(avatarRole,resources,48823).Parts!=0 ||
                store.LoadCharacter(gunner.Id,avatarRole.Id,resources.Templates[2],archive).State.Items.Count(i=>i.Location=="avatar")!=occupied)
                throw new InvalidDataException("装扮栏余位不足时仍发放了部分套装。");
            Console.WriteLine("PASS GM itemset: real five-piece armour, eight-piece avatar with selected top, full bag atomic refusal and reload");
        }
        var initial = store.LoadCharacter(account.Id, role.Id, template, archive);
        var weapon = initial.State.Items.Single(i => i.Location == "equipment" && i.Slot == 11);
        var original = weapon with { UnlockAtUtc = 0 };
        var alternate = weapon with { Location = "reserve_equipment", Attributes = 1 };
        var state = initial.State with { Items = [..initial.State.Items.Where(i => i != weapon), original, alternate] };
        var catalog=NativeItemCatalog.For(archive);
        var materials=new[]{3012,3151,3015,3156,3028,3069,3027,3176,7454};
        state=state with {Money=2404,Items=[..state.Items,..materials.Select((id,i)=>
            NativeItemFactory.Standalone.CreateDefault(catalog.Get(id),1,122+i))]};
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$role";
            cmd.Parameters.AddWithValue("$role", role.Id);
            cmd.Parameters.AddWithValue("$state", System.Text.Json.JsonSerializer.Serialize(state));
            cmd.ExecuteNonQuery();
        }
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        using var log = new StringWriter();
        await using var host = new ServerHost(archive, directory, log);
        var channel = ChannelCatalog.Enabled(archive).Single(c => c.ChannelId == 11);
        var grantAccount=store.Login("gm-outfits",20,1);
        var gunnerTemplate=CharacterTemplates.Load(archive)[2];
        if(store.Create(grantAccount,"OutfitGrant"u8.ToArray(),gunnerTemplate)!=0) throw new InvalidDataException("装扮通知夹具建角失败");
        var grantRole=store.Characters(grantAccount.Id).Single();
        using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=database}.ToString()))
        {
            db.Open();using var cmd=db.CreateCommand();
            cmd.CommandText="INSERT INTO gm_manifest(m_id,level) VALUES($account,1)";
            cmd.Parameters.AddWithValue("$account",grantAccount.Id);cmd.ExecuteNonQuery();
        }
        await using(var gm=await NativeNetworkRecoverySelfTest.Client.Connect(host,channel,deadline.Token))
        {
            await gm.Login(grantAccount.Login);await gm.Select();
            byte[] Command(string text)
            {
                using var w=new PacketWriter();w.Ascii("//"+text);
                return gm.Encode(176,w.ToArray());
            }
            await gm.Write(Command(NativeGameMasterCommands.Load(archive).StartMode!));
            async Task Grant(string text,int count)
            {
                WorldItem[] Outfits()=>store.LoadCharacter(grantAccount.Id,grantRole.Id,gunnerTemplate,archive)
                    .State.Items.Where(i=>i.Location=="avatar").OrderBy(i=>i.Slot).ToArray();
                var old=Outfits();
                int at=gm.Seen.Count;
                var frame=Command(text);
                await gm.Write(frame);await gm.Write(frame);
                await gm.Send(439,[]);await gm.ReadUntil(1,439);
                var added=Outfits().ExceptBy(old.Select(i=>i.Slot),i=>i.Slot).ToArray();
                var packets=gm.Seen.Skip(at).Where(p=>p.Class==0 && (p.Id==465 || p.Id is 13 or 14 && p.Body[0]==1)).ToArray();
                if(added.Length!=count || packets.Length!=(count==0 ? 0 : count+1))
                    throw new InvalidDataException($"{text} expected {count} avatar deltas and one reward list on success, got {added.Length} items and packets {string.Join(',',packets.Select(p=>p.Id))}");
                if(count==0) return;
                var reward=new PacketReader(packets[^1].Body);
                if(packets[^1].Id!=465 || reward.Byte()!=count) throw new InvalidDataException("装扮获得列表数量错误");
                for(int i=0;i<count;i++)
                    if(packets[i].Id!=14 || BitConverter.ToUInt16(packets[i].Body,1)!=1 ||
                        BitConverter.ToUInt16(packets[i].Body,3)!=added[i].Slot || BitConverter.ToInt32(packets[i].Body,5)!=added[i].ItemId ||
                        reward.I32()!=added[i].ItemId || reward.I32()!=1) throw new InvalidDataException($"装扮入包通知与实际格子不符 {i}");
                reward.EndWithCipherTail();
            }
            await Grant("avatar 48823 7 0",1);
            await Grant("avatar 48823 0 0",1);
            await Grant("itemset 48823",8);
            await Grant("avatar 3037 0 0",0);
            Console.WriteLine("PASS GM outfit deltas and NOTI465: timed, permanent, eight-piece set, duplicate frames and rejected grant");
        }
        await using (var first = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token))
        {
            await first.Login(account.Login); await first.Select();
            int start=first.Seen.Count;
            await first.Send(35,[220,0,0,1,5,100,0]);
            await first.Send(439, []);
            await first.ReadUntil(1, 439);
            if(first.Seen.Skip(start).Any(p=>p.Class==0 && p.Id is 13 or 14 && p.Body[0]==0))
                throw new InvalidDataException("first town movement republished old items as new");
            if(!first.Seen.Single(p=>p.Class==0 && p.Id==13 && p.Body[0]==0).Body.AsSpan().StartsWith(WorldPackets.Inventory(state)))
                throw new InvalidDataException("initial bag differs from saved inventory");
            void CheckBag(int mark)
            {
                var savedBag=store.LoadCharacter(account.Id,role.Id,template,archive).State;
                var rows=new Dictionary<int,int>();
                foreach(var packet in first.Seen.Skip(mark).Where(p=>p.Class==0 && p.Body.Length>0 && p.Body[0]==0))
                {
                    if(packet.Id==13) throw new InvalidDataException("sort reset the entire main bag");
                    if(packet.Id!=14) continue;
                    int count=BitConverter.ToUInt16(packet.Body,1);
                    for(int i=0;i<count;i++)
                    {
                        int pos=3+i*32;
                        int slot=BitConverter.ToUInt16(packet.Body,pos),id=BitConverter.ToInt32(packet.Body,pos+2);
                        if(slot<3 || id is 0 or 1 or 2) throw new InvalidDataException("currency mixed with inventory slots");
                        rows[slot]=id;
                    }
                }
                if(savedBag.Money!=2404 || savedBag.Items.Where(i=>i.Location=="main").Any(i=>rows.GetValueOrDefault(i.Slot)!=i.ItemId) ||
                    rows[121]!=3012 || rows[130]!=-1)
                    throw new InvalidDataException("missing bag slot refresh or stale sort source");
            }
            start=first.Seen.Count;
            await first.Send(20,[0]);await first.ReadUntil(1,20);await first.ReadUntil(0,251);
            CheckBag(start);
            var list = new PacketReader(first.Seen.Single(p => p.Class == 0 && p.Id == 339).Body);
            list.U16();
            if (list.Byte() != 1 || list.Byte() != 1 || list.Byte() != 11 || list.I32() != weapon.ItemId)
                throw new InvalidDataException("备用装备首次显示异常。");
            await first.Send(394,[0,0,0]);
            if ((await first.ReadUntil(1,394)).Body[0] != 1) throw new InvalidDataException("首轮换装失败。");
            await first.Send(394,[0,0,0]);
            if ((await first.ReadUntil(1,394)).Body[0] != 0) throw new InvalidDataException("旧状态重复生效。");
            var saved = store.LoadCharacter(account.Id,role.Id,template,archive).State;
            if (saved.ChannelEquipmentSet != 1 || saved.Items.Single(i=>i.Location=="equipment" && i.Slot==11).Attributes != 1 ||
                saved.Items.Single(i=>i.Location=="reserve_equipment" && i.Slot==11).UnlockAtUtc != 0)
                throw new InvalidDataException("换装后物品或锁状态不一致。");
        }
        await using var again = await NativeNetworkRecoverySelfTest.Client.Connect(host, channel, deadline.Token);
        await again.Login(account.Login); await again.Select();
        await again.Send(439, []);
        await again.ReadUntil(1, 439);
        var restored = new PacketReader(again.Seen.Single(p => p.Class == 0 && p.Id == 339).Body);
        restored.U16();
        if (restored.Byte()!=0 || restored.Byte()==0) throw new InvalidDataException("备用栏在重登后丢失。");
        await again.Send(394,[1,0,0]);
        if ((await again.ReadUntil(1,394)).Body[0]!=1) throw new InvalidDataException("还原装备失败。");
        var final = store.LoadCharacter(account.Id,role.Id,template,archive).State;
        if (final.ChannelEquipmentSet!=0 || final.Items.Single(i=>i.Location=="equipment" && i.Slot==11)!=original ||
            final.Items.Single(i=>i.Location=="reserve_equipment" && i.Slot==11)!=alternate)
            throw new InvalidDataException("还原后的两套武器归属错误。");
        Console.WriteLine("PASS equipment set, stale request, locked weapon, second set inventory and reconnect");
    }
}
