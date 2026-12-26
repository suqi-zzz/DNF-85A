using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record PrivateStorePosition(byte Village, byte Area, short X, short Y, ushort DollSlot)
{
    internal static PrivateStorePosition Read(byte[] body)
    {
        var r = new PacketReader(body);
        var position = new PrivateStorePosition(r.Byte(), r.Byte(), unchecked((short)r.U16()), unchecked((short)r.U16()), r.U16());
        r.EndWithCipherTail();
        return position;
    }
}

internal sealed partial class NativeWorldSessions
{
    private sealed record PreparingStore(Binding Seller, PrivateStorePosition Position, int? DollId)
    {
        internal byte[]? Title { get; set; }
    }
    private readonly Dictionary<Guid, PreparingStore> _preparingStores = [];
    private readonly Dictionary<Guid, PreparingStore> _storeVisitors = [];

    private void PublishExistingStores(Binding recipient)
    {
        if (recipient.InDungeon) return;
        foreach (var batch in _machines.Values.Where(m => m.Owner.ServerGroup == recipient.ServerGroup &&
            m.Owner.ChannelId == recipient.ChannelId && m.Owner.Village == recipient.Village && m.Owner.Area == recipient.Area).Chunk(byte.MaxValue))
        {
            using var w = new PacketWriter(); w.Byte((byte)batch.Length);
            foreach (var machine in batch)
            {
                w.Byte(0);
                machine.Offer.Write(w,machine.Owner.WorldUid,(byte)recipient.Village,(byte)recipient.Area);
            }
            Notify(recipient,NotificationType.ENUM_NOTIPACKET_VILLAGE_OBJECT_LIST,w.ToArray());
        }
        var stalls = _preparingStores.Values.Where(s => s.Seller.ServerGroup == recipient.ServerGroup &&
            s.Seller.ChannelId == recipient.ChannelId && s.Position.Village == recipient.Village && s.Position.Area == recipient.Area);
        foreach (var batch in stalls.Chunk(byte.MaxValue))
        {
            using var w = new PacketWriter(); w.Byte((byte)batch.Length);
            foreach (var stall in batch)
            {
                w.Byte(1); w.U16(stall.Seller.WorldUid); w.Dstr(stall.Title ?? []);
                w.Byte((byte)(stall.Title == null ? 0 : 1));
                w.Byte(stall.Position.Village); w.Byte(stall.Position.Area);
                w.U16(unchecked((ushort)stall.Position.X)); w.U16(unchecked((ushort)stall.Position.Y)); w.Byte(stall.DollId.HasValue ? (byte)1 : (byte)0);
            }
            Notify(recipient, NotificationType.ENUM_NOTIPACKET_VILLAGE_OBJECT_LIST, w.ToArray());
        }
    }

    private static void WriteStoreItem(PacketWriter w, WorldItem item)
    {
        w.I32(item.ItemId); w.I32(item.WireAddInfo); w.Byte(item.Attributes);
        w.U16(checked((ushort)item.Durability)); w.I32(item.Enchantment);
        w.Byte(item.DisplayAmplifyType); w.U16(item.DisplayAmplifyValue);
        WorldPackets.ItemTail(w, item);
    }

    private void PublishStore(PreparingStore stall, bool opening)
    {
        using var w = new PacketWriter();
        w.U16(stall.Seller.WorldUid);
        var pos = stall.Position;
        if (opening)
        {
            w.Byte(pos.Village); w.Byte(pos.Area);
            w.U16(unchecked((ushort)pos.X)); w.U16(unchecked((ushort)pos.Y));
            w.Byte((byte)(pos.DollSlot != ushort.MaxValue ? 1 : 0));
        }
        var body = w.ToArray();
        var type = opening ? NotificationType.ENUM_NOTIPACKET_CREATE_PRIVATE_STORE : NotificationType.ENUM_NOTIPACKET_REMOVE_PRIVATE_STORE;
        foreach (var view in _inWorld.Values)
        {
            var to = view.Member;
            if (!to.InDungeon && to.ServerGroup == stall.Seller.ServerGroup && to.ChannelId == stall.Seller.ChannelId
                && to.Village == pos.Village && to.Area == pos.Area) Notify(to, type, body);
        }
    }

    private bool RemovePreparingStore(Guid selection, bool disconnect = false)
    {
        _storeVisitors.Remove(selection);
        if (!_preparingStores.TryGetValue(selection, out var stall)) return false;
        try
        {
            if (stall.Title != null && DungeonStore.RecallStoreGoods(stall.Seller.CharacterId))
                stall.Seller.Queue.TryWrite(new NativeMailPublication(stall.Seller.CharacterId));
        }
        catch (Exception ex) when (disconnect && ex is Microsoft.Data.Sqlite.SqliteException or IOException)
        {
            log?.Invoke($"PRIVATE_STORE recall deferred to character selection character={stall.Seller.CharacterId} reason={ex.Message}");
        }
        _preparingStores.Remove(selection);
        foreach (var visitor in _storeVisitors.Where(v => ReferenceEquals(v.Value, stall)).Select(v => v.Key).ToArray())
        {
            _storeVisitors.Remove(visitor);
            if (_inWorld.TryGetValue(visitor, out var view))
                Notify(view.Member, NotificationType.ENUM_NOTIPACKET_FROCE_REMOVE_PRIVATE_STORE, []);
        }
        PublishStore(stall, false);
        return true;
    }

    internal sealed partial class Selection
    {
        internal bool BusyPrivateStore
        {
            get
            {
                lock (owner._worldGate)
                    return _binding != null && (owner._preparingStores.ContainsKey(_binding.SelectionId)
                        || owner._storeVisitors.ContainsKey(_binding.SelectionId));
            }
        }
        internal byte CreatePrivateStore(PrivateStorePosition pos, NativePvfResources settings, ChannelDefinition channel,
            LoadedCharacter character)
        {
            lock (owner._worldGate)
            {
                if (_binding is not { InDungeon: false } binding || channel.IsPvp || channel.Environment is 2 or 7
                    || binding.Village != pos.Village || binding.Area != pos.Area || pos.Village == 7
                    || !settings.Towns.Towns.TryGetValue(pos.Village, out var town) || town.GateArea == pos.Area
                    || !town.Areas.TryGetValue(pos.Area, out var area)) return 62;
                if (owner._preparingStores.ContainsKey(binding.SelectionId) || owner._storeVisitors.ContainsKey(binding.SelectionId) || owner._trades.ContainsKey(binding.SelectionId)
                    || owner._machines.ContainsKey(binding.SelectionId) || CurrentParty?.Dungeon != null) return 60;
                // VM 0x85BCE30 uses 0xffff exclusively for premium 8, never for a shop doll.
                bool permit=owner.DungeonStore.ActiveContracts(character.Character.AccountId,owner.DungeonTime.GetUtcNow().ToUnixTimeSeconds()).Any(c=>c.Type==8);
                if (permit != (pos.DollSlot==ushort.MaxValue)) return 63;
                if (!area.PrivateStoreEnabled) return 62;
                var map = settings.TownTravel.Areas[(pos.Village, pos.Area)].ServerMap;
                if (map.NpcPositions.Any(npc => Math.Abs((long)npc.X - pos.X) < 80 && Math.Abs((long)npc.Y - pos.Y) < 150))
                    return 82;
                if (area.Type == "[dungeon gate]") return 62;
                int? dollId=null;
                if(!permit)
                {
                    var doll = character.State.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == pos.DollSlot);
                    if (doll is not { Stackable: true, Count: > 0 } ||
                        NativeItemCatalog.For(settings.Archive).Get(doll.ItemId).ShopDollIndex == -1) return 22;
                    dollId=doll.ItemId;
                }
                if (owner._preparingStores.Values.Any(s => s.Seller.ServerGroup == binding.ServerGroup &&
                    s.Seller.ChannelId == binding.ChannelId && s.Position.Village == pos.Village && s.Position.Area == pos.Area
                    && Math.Abs(s.Position.X - pos.X) < 50 && Math.Abs(s.Position.Y - pos.Y) < 80)) return 56;
                var stall = new PreparingStore(binding, pos, dollId);
                owner._preparingStores.Add(binding.SelectionId, stall);
                owner.PublishStore(stall, true);
                owner.LeaveRecruitment(binding);
                return 0;
            }
        }

        internal (byte Error, LoadedCharacter? Character) DisplayPrivateStore(StoreDisplay display, NativePvfResources resources)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._preparingStores.TryGetValue(_binding.SelectionId, out var stall)
                    || stall.Title != null) return (21, null);
                var role = owner._inWorld[_binding.SelectionId].Character.Character;
                var result = owner.DungeonStore.DisplayStoreGoods(role, stall.DollId, display, resources);
                if (result.Error != 0) return result;
                stall.Title = display.Title;
                using var w = new PacketWriter();
                w.U16(_binding.WorldUid); w.Dstr(display.Title); w.Byte(stall.DollId.HasValue ? (byte)1 : (byte)0);
                var body = w.ToArray();
                foreach (var peer in owner._inWorld.Values.Select(v => v.Member))
                    if (!peer.InDungeon && peer.ServerGroup == serverGroup && peer.ChannelId == channelId &&
                        peer.Village == stall.Position.Village && peer.Area == stall.Position.Area)
                        Notify(peer, NotificationType.ENUM_NOTIPACKET_COMPLETE_DISPLAY, body);
                return result;
            }
        }

        internal byte RemovePrivateStore()
        {
            lock (owner._worldGate)
                return _binding != null && owner.RemovePreparingStore(_binding.SelectionId) ? (byte)0 : (byte)59;
        }

        internal byte[] VisitStore(ushort seller)
        {
            lock (owner._worldGate)
            {
                if (_binding is not { InDungeon: false } binding || seller == worldUid) return [0,21];
                var stall = owner._preparingStores.Values.FirstOrDefault(s => s.Seller.WorldUid == seller &&
                    s.Seller.ServerGroup == serverGroup && s.Seller.ChannelId == channelId &&
                    s.Position.Village == binding.Village && s.Position.Area == binding.Area && s.Title != null);
                if (stall == null) return [0,59];
                if (owner._storeVisitors.ContainsKey(binding.SelectionId)) return [0,20];
                var rows = owner.DungeonStore.StoreGoodsList(stall.Seller.CharacterId);
                using var w = new PacketWriter(); w.Byte(1); w.U16(seller); w.Byte(checked((byte)rows.Count));
                foreach (var row in rows) { w.U16((ushort)row.Slot); w.I32(row.Price); WriteStoreItem(w, row.Item); }
                owner._storeVisitors.Add(binding.SelectionId, stall);
                return w.ToArray();
            }
        }

        internal byte[] ExitStore()
        {
            lock (owner._worldGate)
                return _binding != null && owner._storeVisitors.Remove(_binding.SelectionId) ? [1] : [0,21];
        }

        internal (byte[] Reply, LoadedCharacter? Buyer) BuyFromStore(int slot, int quantity, NativePvfResources resources,
            int environment, long dayStart, bool preview)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._storeVisitors.TryGetValue(_binding.SelectionId, out var stall)
                    || owner._trades.ContainsKey(_binding.SelectionId)) return ([0,21], null);
                var seller = owner._inWorld[stall.Seller.SelectionId].Character.Character;
                var buyer = owner._inWorld[_binding.SelectionId].Character.Character;
                var sale = owner.DungeonStore.BuyStoreGoods(buyer, seller, slot, quantity, resources, environment, dayStart, preview);
                if (sale.Receipt is not { } sold) return ([0,sale.Error], null);
                using var reply = new PacketWriter(); reply.Byte(1);
                if (preview) { reply.U16((ushort)slot); reply.I32(sold.Goods.Price); }
                else
                {
                    reply.I32(sold.Buyer.State.Money); reply.I32(sold.Buyer.State.WinPoints); reply.I32(sold.Cera);
                    reply.U16(checked((ushort)sold.Destination));
                    using var changed = new PacketWriter(); changed.U16((ushort)slot); changed.I32(quantity);
                    var body = changed.ToArray();
                    foreach (var visitor in owner._storeVisitors.Where(v => ReferenceEquals(v.Value, stall)))
                        Notify(owner._inWorld[visitor.Key].Member, NotificationType.ENUM_NOTIPACKET_PRIVATE_STORE_ITEM, body);
                    using var merchant = new PacketWriter(); merchant.Byte(1); merchant.I32(sold.SellerMoney);
                    merchant.I32(sold.Goods.Item.ItemId); merchant.U16((ushort)slot); merchant.I32(sold.Goods.Item.WireAddInfo);
                    merchant.Dstr(buyer.Name); merchant.I32(sold.Total); merchant.I32(sold.Commission);
                    Notify(stall.Seller, NotificationType.ENUM_NOTIPACKET_BUY_PRIVATE_STORE_ITEM, merchant.ToArray());
                    stall.Seller.Queue.TryWrite(new NativeMailPublication(seller.Id));
                }
                WriteStoreItem(reply, sold.Goods.Item);
                return (reply.ToArray(), preview ? null : sold.Buyer);
            }
        }
    }
}
