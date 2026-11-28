using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed class NativeExtractionRules
{
    private readonly Dictionary<int, int> _toolLevels = [];
    private readonly Dictionary<int,List<(int Item, int Weight)>> _materials = [];
    private readonly int _job;
    internal NativeExtractionRules(int job, IReadOnlyList<ScriptToken> tokens, string resource)
    {
        _job = job;
        string name = job switch { 1 => "enchanter", 2 => "alchemist", 4 => "doll_controller", _ => throw new InvalidDataException(resource) };
        int at = NativePvfSections.FindUnique(tokens, resource, $"[{name} extraction info]", false);
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(resource) : throw new InvalidDataException(resource);
        bool Data() => at < tokens.Count && tokens[at].Type != 5;
        if (at >= 0)
        {
            at++;
            while (Data())
                if (!_toolLevels.TryAdd(Number(), Number())) throw new InvalidDataException($"提取器等级重复：{resource}");
        }
        at = NativePvfSections.FindUnique(tokens, resource, $"[{name} extraction result item]", false);
        if (at < 0) return;
        at++;
        while (Data())
        {
            int item = Number(), group = 0;
            if (job == 2)
            {
                if (at == tokens.Count) throw new InvalidDataException(resource);
                group = tokens[at++].Text switch { "food" => 0, "life" => 1, "jewel" => 2, _ => throw new InvalidDataException(resource) };
            }
            if (job == 4)
            {
                int low = Number(), high = Number();
                group = (low, high) switch { (> 0, <= 30) => 0, (> 30, <= 50) => 1, (> 50, <= 80) => 2, _ => throw new InvalidDataException(resource) };
            }
            int weight = Number();
            if (item <= 0 || weight < 0) throw new InvalidDataException(resource);
            if (!_materials.TryGetValue(group, out var pool)) _materials.Add(group, pool = []);
            pool.Add((item, weight));
        }
    }
    internal (int Item, int Count, byte Error) Extract(NativeItemDefinition tool, NativeItemDefinition gear, NativeMt19937 random)
    {
        int level = gear.MinimumLevel == 0 ? gear.Grade : gear.MinimumLevel;
        if (tool.ExtractionTools == null || !tool.ExtractionTools.TryGetValue(_job, out var index) ||
            !_toolLevels.TryGetValue(index, out int maximum) || level > maximum) return (0,0,13);
        int group = _job switch
        {
            1 => 0,
            2 => gear.EquipmentSlot switch { 11 => 2, >= 13 and <= 17 => 0, >= 18 and <= 22 => 1, _ => -1 },
            _ => level <= 30 ? 0 : level <= 50 ? 1 : level <= 80 ? 2 : -1
        };
        if (!_materials.TryGetValue(group, out var pool)) return (0,0,1);
        int total = pool.Sum(e => e.Weight);
        if (total <= 0) return (0,0,1);
        int roll = checked((int)random.NextInclusive((uint)total-1));
        int offset = _job == 4 ? group * 20 : 0;
        int count = Math.Max(1, (gear.Grade - offset) / (_job == 2 ? 5 : 10));
        foreach (var row in pool)
        {
            if (roll < row.Weight) return (row.Item, count, 0);
            roll -= row.Weight;
        }
        throw new InvalidDataException("提取物概率合计无效。");
    }
}

internal readonly record struct ExtractionRequest(byte Job, ushort Tool, ushort Gear)
{
    internal static ExtractionRequest Read(byte[] bytes)
    {
        var r = new PacketReader(bytes);
        var request = new ExtractionRequest(r.Byte(), r.U16(), r.U16());
        r.EndWithCipherTail();
        return request;
    }
}

internal sealed partial class LocalStore
{
    private readonly NativeMt19937 _extractionRandom = new(unchecked((uint)Random.Shared.NextInt64()));
    internal (LoadedCharacter? Owner, byte[] Reply) ExtractEquipment(LocalCharacter role, NativePvfResources resources,
        ExtractionRequest request)
    {
        lock (_gate)
        {
            var rules = resources.ExpertJobs.Extraction(request.Job);
            if (rules == null) return (null, [0,1]);
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            if (owner.State.ExpertJobType != request.Job) return (null, [0,19]);
            var items = owner.State.Items.ToList();
            var tool = items.Find(i => i.Location == "main" && i.Slot == request.Tool);
            var gear = items.Find(i => i.Location == "main" && i.Slot == request.Gear);
            if (tool is not { Stackable: true, Count: > 0 } || gear is not { Stackable: false, Count: 1 }) return (null,[0,17]);
            var catalog = NativeItemCatalog.For(resources.Archive);
            var definition = catalog.Get(gear.ItemId);
            if (definition.InventoryCategory != 1 || definition.EquipmentSlot is < 11 or > 22) return (null,[0,17]);
            if (definition.Rarity != 2) return (null,[0,140]);
            if (!gear.Identified) return (null,[0,174]);
            if (definition.ImpossibleDisjoint) return (null,[0,23]);
            if (definition.AttachType == "[trade delete]") return (null,[0,17]);
            if (gear.UnlockAtUtc.HasValue) return (null,[0,213]);
            var output = rules.Extract(catalog.Get(tool.ItemId), definition, _extractionRandom);
            if (output.Error != 0) return (null,[0,output.Error]);
            items.Remove(gear);
            var before = owner.State with { Items=items.ToArray() };
            if (!TryInsertNativeItems(before, [(output.Item,output.Count)], catalog, out var result) || result.Changed.Count != 1)
                return (null,[0,17]);
            using var w = new PacketWriter();
            w.Byte(1); w.U16(request.Gear); w.Byte(1); w.U16(checked((ushort)result.Changed[0].Slot));
            w.I32(output.Item); w.I32(output.Count);
            ValidateWorldState(role,result.State);
            SaveWorldAndItems(db,tx,role.Id,result.State);
            tx.Commit();
            return (owner with { State=result.State }, w.ToArray());
        }
    }
}
