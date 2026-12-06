using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeCardBindRules
{
    private readonly Dictionary<int, (int Upgrade, int Special)> _rates = [];
    private readonly Dictionary<(bool Special, int Rarity), List<(int Item, int Weight)>> _pools = [];
    internal NativeCardBindRules(IReadOnlyList<ScriptToken> tokens, string path)
    {
        foreach (string tag in new[] { "[monstercard bind info]", "[monstercard bind only]", "[monstercard bind list]" })
        {
            int at = NativePvfSections.FindUnique(tokens, path, tag, false);
            if (at < 0) continue;
            for (++at; at < tokens.Count && tokens[at].Type != 5;)
            {
                if (at + 2 >= tokens.Count) throw new InvalidDataException($"卡片合成记录截断：{tag}");
                int id = tokens[at++].ScanInt(path), a = tokens[at++].ScanInt(path), b = tokens[at++].ScanInt(path);
                if (tag == "[monstercard bind info]")
                {
                    if (a is < 0 or > 10000 || b is < 0 or > 10000 || !_rates.TryAdd(id, (a,b)))
                        throw new InvalidDataException($"卡片合成概率错误：{id}");
                }
                else
                {
                    if (a is < 0 or > 3 || b is < 0 or > ushort.MaxValue) throw new InvalidDataException($"卡片合成权重错误：{id}");
                    var key = (tag == "[monstercard bind only]", a);
                    if (!_pools.TryGetValue(key, out var pool)) _pools.Add(key, pool = []);
                    pool.Add((id, b));
                }
            }
        }
    }
    internal IEnumerable<int> RateIndices => _rates.Keys.Order();
    internal int Draw(int index, int rarity)
    {
        if (!_rates.TryGetValue(index, out var rate) || rarity is < 0 or > 3) return 0;
        static int Roll(int upper) => NativeLibcRandom.Shared.GetRandInt(upper) % upper;
        if (Roll(10000) < rate.Upgrade) rarity = Math.Min(3, rarity + 1);
        if (!_pools.TryGetValue((Roll(10000) < rate.Special, rarity), out var pool)) return 0;
        int total = pool.Sum(entry => entry.Weight);
        if (total <= 0) return 0;
        int roll = Roll(total);
        foreach (var (item, weight) in pool)
        {
            if (item == 0 || weight == 0) continue;
            if (roll < weight) return item;
            roll -= weight;
        }
        return 0;
    }
}

internal readonly record struct CardBindRequest(ushort Tool, ushort First, ushort Second)
{
    internal static CardBindRequest Read(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new CardBindRequest(r.U16(), r.U16(), r.U16());
        r.EndWithCipherTail();
        return request;
    }
}

internal sealed partial class LocalStore
{
    internal (byte Error, LoadedCharacter? Owner, ItemGrant? Output) BindCards(LocalCharacter role, CardBindRequest request,
        NativePvfResources resources)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            var catalog = NativeItemCatalog.For(resources.Archive);
            var items = owner.State.Items.ToList();
            var slots = new[] { request.Tool, request.First, request.Second };
            var sources = slots.Select(slot => items.Find(i => i.Location == "main" && i.Slot == slot)).ToArray();
            if (sources.Any(i => i?.UnlockAtUtc != null)) return (213, null, null);
            if (sources.Any(i => i is not { Stackable: true })) return (17, null, null);
            var definitions = sources.Select(i => catalog.Get(i!.ItemId)).ToArray();
            if (definitions.Any(d => !d.Stackable) || definitions[0].CardBindRateIndex < 0) return (17, null, null);
            if (!definitions[1].BindableMonsterCard || !definitions[2].BindableMonsterCard) return (23, null, null);
            if (definitions[1].Rarity != definitions[2].Rarity) return (19, null, null);
            foreach (var group in slots.GroupBy(s => s))
            {
                var source = items.Find(i => i.Location == "main" && i.Slot == group.Key)!;
                int remaining = source.Count - group.Count();
                if (remaining < 0) return (17, null, null);
                if (remaining == 0) items.Remove(source);
                else items[items.IndexOf(source)] = source with { Count = remaining };
            }
            int result = resources.ExpertJobs.CardBinding?.Draw(definitions[0].CardBindRateIndex, definitions[1].Rarity) ?? 0;
            if (result <= 0 || !catalog.Contains(result)) return (19, null, null);
            var consumed = owner.State with { Items = items.ToArray() };
            if (!TryInsertNativeItems(consumed, [(result, 1)], catalog, out var inserted)) return (4, null, null);
            ValidateWorldState(role, inserted.State);
            SaveWorldAndItems(db, tx, role.Id, inserted.State);
            tx.Commit();
            return (0, owner with { State = inserted.State }, inserted.Changed.Single());
        }
    }
}
