using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record EnchantReply(Guid Selection, CommandType Command, byte[] Body) : NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    private sealed record EnchantInvite(Guid Sender,byte Type);
    private sealed class EnchantMission(Binding enchanter, Binding customer, byte type)
    {
        internal Binding Enchanter { get; } = enchanter;
        internal Binding Customer { get; } = customer;
        internal bool CustomerCard => type is 7 or 8;
        internal WorldItem? Equipment { get; set; }
        internal WorldItem? Card { get; set; }
        internal int Fee { get; set; }
        internal int? Recipe { get; set; }
        internal NativePvfRuntime.Lease? Quote { get; set; }
    }
    private readonly Dictionary<Guid,EnchantInvite> _enchantInvites = [];
    private readonly Dictionary<Guid,EnchantMission> _enchantMissions = [];

    private void LeaveEnchant(Binding leaving, bool notify)
    {
        _enchantInvites.Remove(leaving.SelectionId);
        foreach (var id in _enchantInvites.Where(p => p.Value.Sender == leaving.SelectionId).Select(p => p.Key).ToArray())
            _enchantInvites.Remove(id);
        if (!_enchantMissions.TryGetValue(leaving.SelectionId,out var session)) return;
        _enchantMissions.Remove(session.Enchanter.SelectionId); _enchantMissions.Remove(session.Customer.SelectionId);
        session.Quote?.Dispose();
        if (notify) Notify(session.Enchanter.SelectionId == leaving.SelectionId ? session.Customer : session.Enchanter,
            NotificationType.ENUM_NOTIPACKET_CANCEL_ENCHANT,[]);
    }

    internal sealed partial class Selection
    {
        internal byte EnchantPeer(NativePartyPeer request, bool responding)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._inWorld.TryGetValue(_binding.SelectionId,out var me)) return 19;
                var other = owner._inWorld.Values.FirstOrDefault(v => v.Member.ServerGroup == serverGroup &&
                    v.Member.ChannelId == channelId && v.Member.WorldUid == request.Target);
                if (other == null || other.Member.SelectionId == _binding.SelectionId) return 3;
                if (other.Member.InDungeon || me.Member.InDungeon || owner._trades.ContainsKey(me.Member.SelectionId) ||
                    owner._trades.ContainsKey(other.Member.SelectionId) || owner._enchantMissions.ContainsKey(me.Member.SelectionId) ||
                    owner._enchantMissions.ContainsKey(other.Member.SelectionId)) return 19;
                if (owner._storeVisitors.ContainsKey(other.Member.SelectionId) || owner._preparingStores.ContainsKey(other.Member.SelectionId)) return 61;
                bool meIsEnchanter = (request.Type is 6 or 8) != responding;
                var enchanter = meIsEnchanter ? me : other;
                var customer = meIsEnchanter ? other : me;
                if (enchanter.Character.State.ExpertJobType != 1) return 23;
                using var w = new PacketWriter();
                w.U16(worldUid); w.Byte(request.Type);
                if (!responding)
                {
                    owner._enchantInvites[other.Member.SelectionId] = new(_binding.SelectionId,request.Type);
                    w.I32(other.Member.WorldUid);
                    Notify(other.Member,NotificationType.ENUM_NOTIPACKET_REQUEST_PEER,w.ToArray());
                    return 0;
                }
                if (!owner._enchantInvites.TryGetValue(_binding.SelectionId,out var invite) ||
                    invite != new EnchantInvite(other.Member.SelectionId,request.Type)) return 3;
                owner._enchantInvites.Remove(_binding.SelectionId);
                var mission = new EnchantMission(enchanter.Member,customer.Member,request.Type);
                owner._enchantMissions[enchanter.Member.SelectionId] = owner._enchantMissions[customer.Member.SelectionId] = mission;
                w.I32(request.Input);
                Notify(other.Member,NotificationType.ENUM_NOTIPACKET_RESPONSE_PEER,w.ToArray());
                return 0;
            }
        }

        internal byte? PutEnchant(byte type, int value, NativePvfResources settings)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._enchantMissions.TryGetValue(_binding.SelectionId,out var mission)) return null;
                bool customer = _binding.SelectionId == mission.Customer.SelectionId;
                if (type > 2 || !customer && (type != 2 || mission.CustomerCard) || type == 2 && customer != mission.CustomerCard) return 3;
                var role = owner._inWorld[_binding.SelectionId].Character.Character;
                var live = owner.DungeonStore.LoadCharacter(role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
                if (mission.Recipe.HasValue) return 20;
                if (type == 0)
                {
                    if (mission.Fee > 0) return 20;
                    if (value < 0) return 95;
                    var artisan = owner._inWorld[mission.Enchanter.SelectionId].Character.Character;
                    var balance = owner.DungeonStore.LoadCharacter(artisan.AccountId,artisan.Id,settings.Templates[artisan.Job],settings.Archive).State.Money;
                    if ((long)value + balance > settings.QuestRewards.MoneyLimit(artisan.Level)) return 95;
                    if (live.State.Money < value) return 22;
                    mission.Fee = value;
                }
                else
                {
                    if (type == 1 ? mission.Equipment != null : mission.Card != null) return 20;
                    if ((value & 255) != 0) return 21;
                    int slot = (value >> 8) & 65535;
                    var item = live.State.Items.SingleOrDefault(i => i.Location == "main" && i.Slot == slot);
                    if (item == null) return 21;
                    var def = NativeItemCatalog.For(settings.Archive).Get(item.ItemId);
                    if (type == 1)
                    {
                        if (item.Stackable || def.EquipmentSlot is < 11 or > 22) return 23;
                        mission.Equipment = item;
                    }
                    else
                    {
                        if (!item.Stackable || def.StackableType != "[material expert job]") return 23;
                        mission.Card = item;
                    }
                    value = item.ItemId;
                }
                using var notice = new PacketWriter(); notice.Byte(type); notice.I32(value);
                Notify(customer ? mission.Enchanter : mission.Customer,NotificationType.ENUM_NOTIPACKET_PUT_ITEM_FOR_ENCHANT,notice.ToArray());
                return 0;
            }
        }

        internal byte TryCommissionEnchant(int recipe, NativePvfRuntime.Lease lease)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._enchantMissions.TryGetValue(_binding.SelectionId,out var m)) return 22;
                if (m.Enchanter.SelectionId != _binding.SelectionId) return 3;
                if (m.Equipment == null) return 21;
                if (m.Card == null) return 20;
                var caster = owner._inWorld[m.Enchanter.SelectionId].Character.Character;
                var client = owner._inWorld[m.Customer.SelectionId].Character.Character;
                var quote = owner.DungeonStore.CommissionEnchant(caster,client,m.Fee,m.CustomerCard,m.Equipment,m.Card,recipe,lease.Resources,false);
                m.Quote?.Dispose(); m.Quote = null;
                if (quote.Error != 0) { m.Recipe = null; m.Card = null; return quote.Error; }
                m.Recipe = recipe; m.Quote = lease.Retain();
                using var w = new PacketWriter(); w.Byte(1); w.U16((ushort)quote.Rate); w.Byte(1); w.I32(recipe);
                Notify(m.Customer,NotificationType.ENUM_NOTIPACKET_TRY_ENCHANT,w.ToArray());
                return 0;
            }
        }

        internal byte[]? DecideEnchant(byte choice)
        {
            lock (owner._worldGate)
            {
                if (_binding == null || !owner._enchantMissions.TryGetValue(_binding.SelectionId,out var m)) return null;
                if (m.Customer.SelectionId != _binding.SelectionId) return [0,3];
                var reply = CommandType.ENUM_CMDPACKET_TRY_ENCHANT;
                if (choice == 2) { owner.LeaveEnchant(_binding,true); return null; }
                if (choice == 0)
                {
                    if (m.Card == null) return [0,21];
                    m.Card = null; m.Recipe = null; m.Quote?.Dispose(); m.Quote = null;
                    m.Enchanter.Queue.TryWrite(new EnchantReply(m.Enchanter.SelectionId,reply,[1,3]));
                    return null;
                }
                if (choice != 1 || !m.Recipe.HasValue || m.Quote == null) return [0,17];
                var artisan = owner._inWorld[m.Enchanter.SelectionId].Character.Character;
                var customer = owner._inWorld[m.Customer.SelectionId].Character.Character;
                var result = owner.DungeonStore.CommissionEnchant(artisan,customer,m.Fee,m.CustomerCard,m.Equipment,m.Card,m.Recipe.Value,m.Quote.Resources,true);
                if (result.Error != 0)
                {
                    m.Enchanter.Queue.TryWrite(new EnchantReply(m.Enchanter.SelectionId,CommandType.ENUM_CMDPACKET_AGREE_ENCHANT,[0,result.Error]));
                    owner.LeaveEnchant(_binding,false);
                    return [0,result.Error];
                }
                if(NativeExpertProgressNotice.Create(m.Enchanter.SelectionId,result.Artisan!,result.Progress,m.Quote.Resources) is { } progress)
                    m.Enchanter.Queue.TryWrite(progress);
                m.Enchanter.Queue.TryWrite(new EnchantReply(m.Enchanter.SelectionId,reply,result.Report!));
                m.Enchanter.Queue.TryWrite(new NativeTradeInventoryReload(m.Enchanter.SelectionId));
                m.Customer.Queue.TryWrite(new NativeTradeInventoryReload(m.Customer.SelectionId));
                owner.LeaveEnchant(_binding,false);
                return [1,result.Success ? (byte)1 : (byte)0];
            }
        }

        internal void CloseEnchant()
        {
            lock (owner._worldGate) if (_binding != null) owner.LeaveEnchant(_binding,true);
        }
    }
}
