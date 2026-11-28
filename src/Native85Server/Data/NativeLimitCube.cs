using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record LimitCubeRequest(ushort MaterialSlot, int ExpectedMaterial, ushort CubeSlot)
{
    internal static LimitCubeRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new LimitCubeRequest(reader.U16(), reader.I32(), reader.U16());
        reader.EndWithCipherTail();
        return request;
    }
}

internal sealed class NativeLimitCube
{
    private readonly Dictionary<int,int> _inputs = [];
    private readonly List<(uint Cumulative, int Item, int Count)> _results = [];
    internal (int Item, int Count) Catalyst { get; private set; }
    internal int Required(int material) => _inputs.GetValueOrDefault(material);

    internal NativeLimitCube(NativePvfArchive archive, string path)
    {
        var tokens = archive.Tokens(path);
        uint total = 0;
        int i = 0;
        int Number() => i < tokens.Count ? tokens[i++].ScanInt(path) : throw new InvalidDataException(path);
        bool inside = false;
        while (i < tokens.Count)
        {
            var token = tokens[i++];
            if (token.Type != 5) continue;
            if (token.Text == "[upgrade limit cube info]") { inside = true; continue; }
            if (token.Text == "[/upgrade limit cube info]") { inside = false; continue; }
            if (!inside) continue;
            switch (token.Text)
            {
                case "[A condition item]":
                    while (i < tokens.Count && tokens[i].Type != 5)
                    {
                        int id = Number(), count = Number();
                        if (id <= 0 || count <= 0) throw new InvalidDataException(path);
                        _inputs.TryAdd(id, count);
                    }
                    break;
                case "[B condition item]":
                    Catalyst = (Number(), Number());
                    break;
                case "[result item]":
                    while (i < tokens.Count && tokens[i].Type != 5)
                    {
                        int id = Number(), count = Number();
                        total = checked(total + (uint)Number());
                        if (id <= 0 || count is <= 0 or > ushort.MaxValue) throw new InvalidDataException(path);
                        _results.Add((total,id,count));
                    }
                    break;
            }
        }
        if (inside || _results.Count == 0 || _inputs.Count == 0 || Catalyst.Item <= 0 || Catalyst.Count <= 0)
            throw new InvalidDataException(path);
    }

    internal (int Item,int Count) Draw(NativeMt19937 random)
    {
        uint roll = random.NextInclusive(_results[^1].Cumulative);
        var result = _results.First(r => r.Cumulative >= roll);
        return (result.Item,result.Count);
    }
}

internal sealed record LimitCubeResult(byte Error, LoadedCharacter? Owner = null, int[]? Slots = null, int Item = 0, int Count = 0);
internal sealed partial class LocalStore
{
    internal LimitCubeResult UseLimitCube(LocalCharacter role, NativePvfResources resources, LimitCubeRequest request)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var items = owner.State.Items.ToList();
            WorldItem? At(int slot) => items.SingleOrDefault(i => i.Location == "main" && i.Slot == slot);
            var material = At(request.MaterialSlot);
            var cube = At(request.CubeSlot);
            if (material?.UnlockAtUtc.HasValue == true) return new(1);
            if (material == null || material.ItemId != request.ExpectedMaterial || cube is not { Stackable: true }) return new(17);
            var catalog = NativeItemCatalog.For(resources.Archive);
            var prototype = catalog.Get(cube.ItemId);
            if (prototype.StackableType != "[upgrade limit cube]") return new(17);
            var rules = new NativeLimitCube(resources.Archive,prototype.Resource);
            int quantity = rules.Required(material.ItemId);
            if (quantity == 0) return new(17);
            bool Take(int slot,int id,int count)
            {
                var source = At(slot);
                if (source == null || source.ItemId != id || source.Count < count || source.UnlockAtUtc.HasValue) return false;
                if (source.Count == count) items.Remove(source);
                else items[items.IndexOf(source)] = source with { Count = source.Count - count };
                return true;
            }
            if (!Take(request.MaterialSlot, material.ItemId, quantity) || !Take(request.CubeSlot, cube.ItemId, 1)) return new(17);
            var catalyst = items.Where(i => i.Location == "main" && i.ItemId == rules.Catalyst.Item).MinBy(i => i.Slot);
            if (catalyst == null || !Take(catalyst.Slot,catalyst.ItemId,rules.Catalyst.Count)) return new(17);
            if (!_lotteryRandom.TryGetValue(cube.ItemId,out var random))
                _lotteryRandom.Add(cube.ItemId, random = new(unchecked((uint)_clock.GetUtcNow().ToUnixTimeSeconds())));
            var draw = rules.Draw(random);
            var output = catalog.Get(draw.Item);
            var generated = NativeItemFactory.Standalone.CreateDefault(output,output.Stackable ? draw.Count : 1,0);
            if (!output.Stackable)
                generated = generated with { AdditionalInfo = material.Stackable ? 0 : material.AdditionalInfo,
                    SealState = material.Stackable ? (byte)0 : material.SealState,
                    Attributes = (byte)((generated.Attributes & 31) | (material.Stackable ? 0 : material.Attributes & 0xe0)),
                    Enchantment = material.Stackable ? 0 : material.Enchantment };
            var debited = owner.State with { Items = items.ToArray() };
            if (!TryInsertPreparedItems(debited,[generated],catalog,out var inserted)) return new(17);
            int[] slots = new int[] { request.MaterialSlot, request.CubeSlot, catalyst.Slot, inserted.Changed.Single().Slot }.Distinct().ToArray();
            ValidateWorldState(role,inserted.State);
            SaveWorldAndItems(db,tx,role.Id,inserted.State);
            tx.Commit();
            return new(0,owner with { State = inserted.State },slots,draw.Item,draw.Count);
        }
    }
}
