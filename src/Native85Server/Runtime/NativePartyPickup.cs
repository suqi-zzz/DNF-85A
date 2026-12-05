using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record PartyInventoryReload(Guid Selection, Guid Visit) : NativeDungeonPublication;

internal sealed partial class NativeWorldSessions
{
    internal sealed partial class Selection
    {
        internal PlayerDropResult DropPartyItem(Guid visit, PlayerDropRequest request)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party?.Dungeon is not { Run: { } run } dungeon || dungeon.Visit != visit ||
                    _binding == null || !dungeon.Members.Contains(_binding.SelectionId) ||
                    owner._trades.ContainsKey(_binding.SelectionId)) return new(19);
                var role = owner._inWorld[_binding.SelectionId].Character.Character;
                var result = owner.DungeonStore.DropDungeonItem(role, dungeon.Lease.Resources, run, worldUid, request);
                if (result.Notification != null)
                    foreach (var peer in dungeon.Present(party).Where(p => p.Member != _binding))
                        Notify(peer.Member, NotificationType.ENUM_NOTIPACKET_DROP_ITEM, result.Notification);
                return result;
            }
        }

        internal byte PickUpPartyItem(Guid visit, MonsterItemPickupRequest request)
        {
            lock (owner._worldGate)
            {
                var party = CurrentParty;
                if (party?.Dungeon is not { Run: { Current.Loaded: true } run } dungeon || dungeon.Visit != visit
                    || !dungeon.Members.Contains(_binding!.SelectionId)) return 19;
                if (!run.TryGetGroundItem(request.DropUniqueId, out var drop) || drop == null)
                    return request.ClientRarity <= 3 ? (byte)21 : (byte)81;
                var peers = dungeon.Present(party).Select(p => owner._inWorld[p.Member.SelectionId]).ToArray();
                var resources = dungeon.Lease.Resources;
                byte[] body;
                if (drop.Item.ItemId == 0)
                {
                    var shares = owner.DungeonStore.ShareGroundGold(peers.Select(p => p.Character.Character).ToArray(),
                        _binding.CharacterId, drop.Item.Count, resources);
                    var gains = new int?[party.Seats.Length];
                    for (int i = 0; i < peers.Length; i++)
                    {
                        var peer = peers[i].Member;
                        gains[Array.FindIndex(party.Seats, seat => seat?.Member.SelectionId == peer.SelectionId)] = shares[i].Gained;
                        if (shares[i].Gained < shares[i].Requested)
                            Notify(peer, NotificationType.ENUM_NOTIPACKET_MONEY_FULL,
                                MonsterItemPickupPackets.MoneyFullNotification(shares[i].Requested, shares[i].Gained));
                        peer.Queue.TryWrite(new PartyInventoryReload(peer.SelectionId, visit));
                    }
                    body = MonsterItemPickupPackets.GoldSuccessNotification(drop, worldUid, gains);
                }
                else
                {
                    var catalog = NativeItemCatalog.For(resources.Archive);
                    var definition = catalog.Get(drop.Item.ItemId);
                    var dice = new byte[party.Seats.Length];
                    var winner = owner._inWorld[_binding.SelectionId];
                    bool route = peers.Length > 1 && !drop.PlayerDropped;
                    if (route && (definition.Rarity == 4 || definition.RoutingPriority))
                    {
                        if (dungeon.Vote != null) return 18;
                        dungeon.Vote = new(drop,owner.DungeonTime.GetUtcNow().ToUnixTimeMilliseconds()+35000);
                        using var start = new PacketWriter(); start.I32(drop.Item.ItemId);
                        foreach (var peer in peers) Notify(peer.Member,NotificationType.ENUM_NOTIPACKET_SELECT_ROUTING,start.ToArray());
                        return 0;
                    }
                    if (dungeon.Vote?.Drop == drop) return 18;
                    if (route && definition.Rarity > 0)
                    {
                        int best = 0;
                        foreach (var peer in peers)
                        {
                            var role = peer.Character.Character;
                            var live = owner.DungeonStore.LoadCharacter(role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
                            if (!LocalStore.TryInsertPreparedItems(live.State, [drop.Item], catalog, out _)) continue;
                            int seat = Array.FindIndex(party.Seats, row => row?.Member.SelectionId == peer.Member.SelectionId);
                            dice[seat] = checked((byte)(NativeLibcRandom.Shared.GetRandInt(100) + 1));
                            if (dice[seat] > best) { best = dice[seat]; winner = peer; }
                        }
                        if (best == 0) return 4;
                    }
                    var recipient = winner.Character.Character;
                    byte category = 0;
                    short slot;
                    if (drop.PlayerDropped)
                    {
                        var result = owner.DungeonStore.PickupPlayerItem(recipient, resources, drop.Item);
                        if (result.Error != 0) return result.Error;
                        category = result.NotificationCategory;
                        slot = result.DestinationSlot;
                    }
                    else if (drop.Item.Stackable)
                    {
                        var result = owner.DungeonStore.PickupMonsterStackable(recipient.AccountId, recipient.Id,
                            resources.Templates[recipient.Job], resources.Archive, drop.Item);
                        if (result.Error != 0) return result.Error;
                        category = result.NotificationCategory; slot = result.DestinationSlot;
                    }
                    else
                    {
                        var result = owner.DungeonStore.PickupMonsterEquipment(recipient.AccountId, recipient.Id,
                            resources.Templates[recipient.Job], resources.Archive, drop.Item);
                        if (result.Error != 0) return result.Error;
                        slot = result.DestinationSlot;
                        category = result.NotificationCategory;
                    }
                    winner.Member.Queue.TryWrite(new PartyInventoryReload(winner.Member.SelectionId, visit));
                    body = MonsterItemPickupPackets.SuccessNotification(drop, worldUid, slot, category, winner.Member.WorldUid, dice);
                }
                if (!run.RemoveGroundItemAfterCommit(request.DropUniqueId, drop)) throw new InvalidOperationException("已提交的地面物品未能移除。");
                foreach (var peer in peers) Notify(peer.Member, NotificationType.ENUM_NOTIPACKET_GET_ITEM, body);
                return 0;
            }
        }
    }
}
