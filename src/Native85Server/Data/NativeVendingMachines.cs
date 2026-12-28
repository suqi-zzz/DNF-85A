using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record VendorReward(int Item,int Count,int Weight,bool Listed);
internal sealed record VendorRequest(uint Machine,uint Group,ushort Slot)
{
    internal static VendorRequest Read(byte[] bytes)
    {
        var r=new PacketReader(bytes);
        var request=new VendorRequest(r.U32(),r.U32(),r.U16()); r.EndWithCipherTail();
        return request;
    }
}
internal sealed record VendorGroup(int Material,int Cost,VendorReward[] Normal,VendorReward[] Bonus);
internal sealed class NativeVendingMachines
{
    private readonly Dictionary<(uint Machine,uint Group),VendorGroup> _groups=[];
    internal VendorGroup? Find(VendorRequest request) => _groups.GetValueOrDefault((request.Machine,request.Group));

    internal NativeVendingMachines(NativePvfArchive archive)
    {
        foreach(var (id,file) in NativeCharacterInitialData.Index(archive,"etc/vendingmachine.lst"))
        {
            string path="etc/"+file;
            var tokens=archive.Tokens(path);
            int at=0,group=0,material=-1,cost=0;
            VendorReward[] normal=[],bonus=[];
            int Number() => at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
            VendorReward[] Outputs()
            {
                var rows=new List<VendorReward>();
                while(at<tokens.Count && tokens[at].Type!=5)
                {
                    int item=Number(),weight=Number(),count=Number();
                    bool listed=Number()==1;
                    if(item<0 || weight<0 || count<=0) throw new InvalidDataException(path);
                    rows.Add(new(item,count,weight,listed));
                }
                if(rows.Count!=0 && rows.Sum(r=>r.Weight)<=0) throw new InvalidDataException(path);
                return rows.ToArray();
            }
            while(at<tokens.Count)
            {
                if(tokens[at++] is not {Type:5,Text:{ } tag}) continue;
                switch(tag)
                {
                    case "[item group]": group=0; material=-1; cost=0; normal=[]; bonus=[]; break;
                    case "[group num]": group=Number(); break;
                    case "[material]": material=Number(); cost=Number(); break;
                    case "[output]": normal=Outputs(); break;
                    case "[bonus output]": bonus=Outputs(); break;
                    case "[/item group]":
                        if(material<0 || cost<=0 || normal.Length==0 || group<0) throw new InvalidDataException(path);
                        _groups.TryAdd(((uint)id,(uint)group),new(material,cost,normal,bonus));
                        break;
                }
            }
        }
    }
}

internal sealed record VendorPurchase(byte Error,LoadedCharacter? Owner=null,byte[]? Reply=null,VendorReward? Announcement=null,
    byte[]? QuantityMessage=null)
{
    internal IReadOnlyList<byte[]> MailResults {get;init;}=[];
}
internal sealed partial class LocalStore
{
    internal static string PrizeName(NativePvfArchive archive,string path)
    {
        var tokens=archive.Tokens(path);
        int at=NativePvfSections.FindUnique(tokens,path,"[name]")+1;
        var text=NativeScriptStrings.ReadText(archive,tokens,ref at,path);
        return System.Text.Encoding.UTF8.GetString(NativeScriptStrings.ClientText(text.Span,160));
    }

    private static byte[] MailedPrizeResult(NativePvfArchive archive,NativeItemDefinition item,int count)
    {
        using var text=new PacketWriter();
        text.U32(0);
        text.Dstr(System.Text.Encoding.UTF8.GetBytes($"抽奖获得 [{PrizeName(archive,item.Resource)}]（{item.Id}）×{count}，已通过邮件发放。"));
        return text.ToArray();
    }

    private readonly NativeMt19937 _vendorRandom = new(unchecked((uint)Random.Shared.NextInt64()));

    internal VendorPurchase? Vend(LocalCharacter role,NativePvfResources resources,VendorRequest request,NativeChannelEffects effects)
    {
        var group=resources.VendingMachines.Find(request);
        if(group==null) return null;
        lock(_gate)
        {
            using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var state=owner.State;
            var catalog=NativeItemCatalog.For(resources.Archive);
            VendorReward Draw(VendorReward[] pool)
            {
                int roll=(int)_vendorRandom.NextInclusive((uint)(pool.Sum(r=>r.Weight)-1));
                foreach(var row in pool) { if(roll<row.Weight) return row; roll-=row.Weight; }
                throw new InvalidDataException("售货机奖池权重无效。");
            }
            long purchaseTime=_clock.GetUtcNow().ToUnixTimeSeconds();
            var reservations=new List<NativeGlobalEffectRule>();
            var main=Draw(group.Normal);
            bool EffectReward(VendorReward row) => catalog.Contains(row.Item) &&
                (catalog.Get(row.Item).StackableType=="[global effect]" || catalog.Get(row.Item).EquipmentSlot==23);
            if(effects.Occupied)
            {
                int tries=1;
                while(EffectReward(main))
                {
                    if(tries++>=3) return new(1);
                    main=Draw(group.Normal);
                }
            }
            var bonus=group.Bonus.Length>0 && LoadEventParameter(db,tx,35,_clock.GetUtcNow().ToUnixTimeSeconds()).HasValue ?
                Draw(group.Bonus) : null;
            bool Free(string location,IEnumerable<int> page) => page.Count(slot=>!state.Items.Any(i=>i.Location==location && i.Slot==slot))>=2;
            if(new[]{1,2,3,10,9}.Any(page=>!Free("main",NativeItemDefinition.StorageSlots(page,state.InventoryCapacity).Where(i=>i>8))) ||
                !Free("avatar",Enumerable.Range(0,105)) || !Free("creature",Enumerable.Range(0,140)) ||
                !Free("creature",Enumerable.Range(140,49))) return new(4);
            int remaining;
            if(group.Material<=2)
            {
                int balance=group.Material switch {0=>state.Money,1=>state.Coins,_=>state.WinPoints};
                if(balance<group.Cost) return new(22);
                remaining=balance-group.Cost;
                state=group.Material switch {0=>state with {Money=remaining},1=>state.SpendCoins(group.Cost),
                    _=>state with {WinPoints=remaining}};
            }
            else
            {
                var ticket=state.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==request.Slot);
                if(ticket?.ItemId!=group.Material || !ticket.Stackable) return new(17);
                if(ticket.UnlockAtUtc.HasValue) return new(213);
                if(ticket.Count<group.Cost) return new(22);
                remaining=ticket.Count-group.Cost;
                state=state with {Items=state.Items.Where(i=>i!=ticket || remaining>0)
                    .Select(i=>i==ticket ? i with {Count=remaining} : i).ToArray()};
            }
            var slots=new List<(byte Space,int Slot)>();
            var mailResults=new List<byte[]>();
            bool Grant(VendorReward prize)
            {
                if(prize.Item<=2)
                {
                    state=prize.Item switch {0=>state with {Money=checked(state.Money+Math.Min(prize.Count,
                        Math.Max(0,NativeGoldLimits.Load(resources.Archive).AtLevel(role.Level)-state.Money)))},
                        1=>state.CreditEventCoins(prize.Count),_=>state with {WinPoints=checked(state.WinPoints+prize.Count)}};
                    slots.Add((0,prize.Item)); return true;
                }
                if(!catalog.Contains(prize.Item)) return false;
                var item=catalog.Get(prize.Item);
                if(item.StackableType=="[global effect]")
                {
                    reservations.AddRange(NativeGlobalEffectRule.Read(resources.Archive,item));
                    return true;
                }
                if(item.Avatar is { } avatar)
                {
                    int slot=Enumerable.Range(0,105).First(i=>!state.Items.Any(x=>x.Location=="avatar" && x.Slot==i));
                    var created=CreateAvatar(db,tx,item,role.Id,slot,0,new(item.PeriodDays,0,0,0,
                        avatar.Options.FirstOrDefault(o=>o.Sockets.Length>0)?.Sockets ?? []),_clock.GetUtcNow().ToUnixTimeSeconds());
                    state=state with {Items=[..state.Items,created]}; slots.Add((1,slot)); return true;
                }
                if(item.InventoryCategory==5 && item.CreatureSubtype==1)
                {
                    int slot=Enumerable.Range(0,140).First(i=>!state.Items.Any(x=>x.Location=="creature" && x.Slot==i));
                    using var allocate=db.CreateCommand(); allocate.Transaction=tx;
                    allocate.CommandText="INSERT INTO creature_item_ids(charac_no) VALUES($id) RETURNING ui_id";
                    allocate.Parameters.AddWithValue("$id",role.Id);
                    long expires=item.PeriodDays>0 ? _clock.GetUtcNow().ToUnixTimeSeconds()+86400L*item.PeriodDays : item.ExpirationDate;
                    var egg=new WorldItem("creature",slot,item.Id,1,item.Durability) {AdditionalInfo=checked((int)(long)allocate.ExecuteScalar()!),
                        SealState=item.AttachType=="[sealing]" ? (byte)1 : (byte)0,Creature=new(true,100,0,expires)};
                    state=state with {Items=[..state.Items,egg]}; slots.Add((7,slot)); return true;
                }
                if(item.IsSupportedCreatureSupply)
                {
                    var supply=NativeItemFactory.Standalone.CreateDefault(item,prize.Count,0);
                    if(!TryInsertCreatureSupply(state,supply,item,out var updated,out int slot)) return false;
                    state=updated; slots.Add((7,slot)); return true;
                }
                if(item.InventoryCategory is 5 or 6 or 7 or 8 || item.RandomOption ||
                    NativeCeraSpecialIds.Contains(item.Id) || NativeCeraCatalog.For(resources.Archive).PremiumItems.Contains(item.Id)) return false;
                var reward=NativeItemFactory.Standalone.CreateDefaultForInventoryAttempt(item,item.Stackable ? prize.Count : 1);
                if(!TryInsertPreparedItems(state,[reward],catalog,out var grant))
                {
                    if(!reward.OverflowsStack(state,catalog)) return false;
                    var title=NativeScriptStrings.For(resources.Archive).Lookup(4,"game_server_msg_250"u8,true);
                    InsertMail(db,tx,role.Id,0,NativeScriptStrings.ClientText(title.Span,20),CashShopMailText(resources.Archive),
                        0,reward with {Location="mail",Slot=0},purchaseTime,MailExpiration(DateTimeOffset.FromUnixTimeSeconds(purchaseTime)));
                    mailResults.Add(MailedPrizeResult(resources.Archive,item,reward.Count));
                    return true;
                }
                state=grant.State; slots.Add((0,grant.Changed.Single().Slot)); return true;
            }
            if(!Grant(main))
            {
                main=group.Normal[0];
                if(!Grant(main)) return new(1);
            }
            if(bonus!=null && !Grant(bonus)) return new(1);
            using var w=new PacketWriter();
            w.Byte(1); w.U16(request.Slot); w.I32(remaining);
            w.I32(main.Item); w.I32(main.Count); w.I32(bonus?.Item ?? -1); w.I32(bonus?.Count ?? 0);
            w.U16(checked((ushort)slots.Count));
            foreach(var (space,slot) in slots)
            {
                byte[] data=space switch {1=>WorldPackets.AvatarList(state,slot),7=>WorldPackets.CreatureFeedList(state,slot),
                    _=>InventoryPackets.UpdatedSlot(state,new(0,slot,0))};
                w.Byte(space); w.Bytes(data[3..]);
            }
            ValidateWorldState(role,state); SaveWorldAndItems(db,tx,role.Id,state);
            bool listed=group.Normal.Concat(group.Bonus).Any(row=>row.Listed && row.Item==main.Item && row.Count==main.Count);
            byte[]? message=null;
            if(!listed && main.Count>=2)
            {
                // The translated 46000 expects %s,%d,%s but the client supplies name,item,count.
                var itemName=PrizeName(resources.Archive,catalog.Get(main.Item).Resource);
                using var text=new PacketWriter();
                text.U32(0);
                text.Dstr(System.Text.Encoding.UTF8.GetBytes($"[{System.Text.Encoding.UTF8.GetString(role.Name)}] 从自动贩卖机获得了 {main.Count} 个 [{itemName}]。"));
                message=text.ToArray();
            }
            var body=w.ToArray(); tx.Commit();
            if(mailResults.Count!=0) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
            if(reservations.Count>0) effects.Reserve(reservations,role.Name,purchaseTime);
            return new(0,owner with {State=state},body,listed || message!=null ? null : main,message) {MailResults=mailResults};
        }
    }
}
