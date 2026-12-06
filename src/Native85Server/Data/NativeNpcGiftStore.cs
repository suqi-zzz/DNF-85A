using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal readonly record struct NpcGiftRequest(ushort Npc, byte Space, ushort Slot, int Item, int Count)
{
    internal static NpcGiftRequest Read(byte[] body)
    {
        var r = new PacketReader(body);
        var gift = new NpcGiftRequest(r.U16(), r.Byte(), r.U16(), r.I32(), r.I32());
        r.EndWithCipherTail();
        return gift;
    }
}

internal sealed record NpcGiftResult(byte Error, LoadedCharacter? Owner = null)
{
    internal byte Count { get; init; }
    internal int Remaining { get; init; }
    internal int Level { get; init; }
    internal int Favor { get; init; }
    internal byte LevelChange { get; init; }
    internal byte FavorChange { get; init; }
    internal byte Reaction { get; init; }
    internal int? NewMood { get; init; }
    internal NpcGiftWeight? Reward { get; init; }
    internal IReadOnlyList<ItemGrant> ChangedSlots { get; init; } = [];

    internal byte[] Packet(NpcGiftRequest request)
    {
        if (Error != 0) return [0, Error];
        using var w = new PacketWriter();
        w.Byte(1); w.Byte((byte)(NewMood.HasValue ? 1 : 0)); w.U16(request.Npc);
        w.Byte(Count); w.Byte((byte)Level); w.Byte(request.Space); w.U16(request.Slot);
        w.I32(request.Item); w.I32(Remaining); w.Byte(0); w.Byte(LevelChange);
        w.Byte(FavorChange); w.Byte(Reaction); w.U16(checked((ushort)Favor));
        w.I32(Reward?.Item ?? 0); w.I32(Reward?.Count ?? 0);
        if (NewMood.HasValue) w.Byte((byte)NewMood.Value);
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal NpcGiftResult GiveNpcGift(LocalCharacter role, NpcGiftRequest gift, NativePvfResources resources,
        int channel, long now, long resetDay)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            var state = owner.State;
            var rules = resources.NpcFavor;
            if (!rules.Npcs.TryGetValue(gift.Npc, out var npc) ||
                !resources.TownTravel.Areas.TryGetValue((state.Village, state.Area), out var area) ||
                !area.ServerMap.NpcPositions.Any(n => n.Id == gift.Npc &&
                    Math.Abs((long)n.X - state.X) < 80 && Math.Abs((long)n.Y - state.Y) < 150))
                return new(22);
            if (gift.Space != 0 || gift.Count <= 0) return new(17);
            var source = state.Items.SingleOrDefault(item => item.Location == "main" && item.Slot == gift.Slot);
            if (source == null || source.ItemId != gift.Item) return new(17);
            var catalog = NativeItemCatalog.For(resources.Archive);
            var definition = catalog.Get(source.ItemId);
            if (definition.ImpossibleGift) return new(7);
            if (source.UnlockAtUtc.HasValue) return new(95);
            if (gift.Count > source.Count || !source.Stackable && gift.Count != 1) return new(17);
            var relationships = state.NpcRelationships.ToDictionary(entry => entry.Key, entry => entry.Value.At(now, rules));
            if (!relationships.TryGetValue(gift.Npc, out var relation))
            {
                if (relationships.Count >= 50) return new(22);
                relation = new(npc.InitialFavor, 0, resetDay);
            }
            int before = Math.Clamp(relation.Favor, 0, rules.Maximum);
            int gifts = relation.ResetDay == resetDay ? relation.Gifts : 0;
            int oldLevel = rules.Level(before);
            if (npc.DailyLimit > 0 && gifts >= npc.DailyLimit)
                return new(0, owner) { Favor = before, Level = oldLevel, Count = (byte)Math.Min(255, gifts),
                    Remaining = source.Count, Reaction = 2 };
            if (gifts >= ushort.MaxValue) return new(22);
            bool key = npc.Keys.Contains((gift.Item, gift.Count));
            int mood = rules.Mood(channel, gift.Npc, now);
            var effect = npc.Gift(mood, gift.Item, definition.GiftGroup, gift.Count);
            int after = key ? before : Math.Clamp(before + effect.Points, 0, rules.Maximum);
            if (rules.Level(after) == 4 && oldLevel < 4 && rules.MaxFavoriteNpcs > 0 &&
                relationships.Count(r => r.Key != gift.Npc && rules.Level(r.Value.Favor) == 4) >= rules.MaxFavoriteNpcs)
                after = rules.ThirdTierLimit;
            int level = rules.Level(after);
            static byte Change(int a, int b) => b > a ? (byte)1 : b < a ? (byte)2 : (byte)0;
            byte change = Change(before, after);
            var items = state.Items.ToList();
            int remaining = source.Count - gift.Count;
            if (remaining == 0) items.Remove(source);
            else items[items.IndexOf(source)] = source with { Count = remaining };
            var updated = state with { Items = items.ToArray() };
            IReadOnlyList<ItemGrant> changed = [];
            NpcGiftWeight? reward = null;
            if (!key && effect.Result == 0 && npc.Rewards.TryGetValue((level, mood, change), out var candidates))
            {
                foreach (var candidate in candidates.Where(c => c.Item != 0 && c.Weight > 0))
                {
                    var prototype = catalog.Get(candidate.Item);
                    if (!prototype.Stackable || prototype.InventoryCategory is 5 or 7 or 8) return new(7);
                    if (!TryInsertNativeItems(updated, [(candidate.Item, candidate.Count)], catalog, out _)) return new(4);
                }
                int total = candidates.Sum(c => c.Weight);
                if (total > 0)
                {
                    int roll = NativeLibcRandom.Shared.GetRandInt(total);
                    foreach (var c in candidates)
                    {
                        if (roll < c.Weight) { reward = c; break; }
                        roll -= c.Weight;
                    }
                }
                if (reward is { Item: > 0 })
                {
                    if (!TryInsertNativeItems(updated, [(reward.Item, reward.Count)], catalog, out var inserted)) return new(4);
                    updated = inserted.State;
                    changed = inserted.Changed;
                }
            }
            relationships[gift.Npc] = new(after, gifts + 1, resetDay) { TrustUntilUtc = level == 4 ? relation.TrustUntilUtc : null };
            updated = updated with { NpcRelationships = relationships };
            ValidateWorldState(role, updated);
            SaveWorldAndItems(db, tx, role.Id, updated);
            tx.Commit();
            return new(0, owner with { State = updated }) { Count = (byte)Math.Min(255, gifts + 1),
                Remaining = remaining, Favor = after, Level = level, LevelChange = Change(oldLevel, level),
                FavorChange = change, Reaction = key ? (byte)0 : effect.Result, Reward = reward, ChangedSlots = changed,
                NewMood = key ? rules.Mood(channel, gift.Npc, now, advance: true) : null };
        }
    }
}
