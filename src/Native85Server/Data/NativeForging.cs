using Native85Server.Protocol;

namespace Native85Server.Data;

internal readonly record struct ForgeRequest(ushort Slot, uint Item, ushort Material)
{
    internal static ForgeRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new ForgeRequest(reader.U16(),reader.U32(),reader.U16());
        _ = reader.Dstr(128);
        reader.EndWithCipherTail();
        return request;
    }
}

internal sealed class NativeForging
{
    private readonly Dictionary<int,(int Id,int Count)> _materials = [];
    private readonly List<(int Rate,float Weight)> _steps = [];
    private readonly float[] _rarities;
    internal int Maximum { get; }

    internal NativeForging(NativePvfArchive archive)
    {
        const string path = "etc/upgrade_separate.etc";
        var tokens = archive.Tokens(path);
        ScriptToken[] Section(string tag,int width)
        {
            int index = NativePvfSections.FindUnique(tokens,path,tag);
            var data = tokens.Skip(index+1).TakeWhile(t=>t.Type!=5).ToArray();
            if (data.Length==0 || data.Length%width!=0)
                throw new InvalidDataException($"{path} {tag} 缺少完整记录，实际 {data.Length} 个字段。");
            return data;
        }
        Maximum = Section("[separate upgrade max]",1).Single().ScanInt(path);
        var table = Section("[table]",4);
        for (int i=0;i<table.Length;i+=4)
        {
            int rate = table[i+2].ScanInt(path);
            float weight = table[i+3].ScanFloat(path);
            if (rate is <0 or >10000 || !float.IsFinite(weight) || weight<0)
                throw new InvalidDataException($"{path} 锻造等级 {i/4+1} 概率或倍率无效。");
            _steps.Add(((int)(rate / 10000f * 10000f),weight));
        }
        _rarities = Section("[item weights by rarity]",6).Select(t=>t.ScanFloat(path)).ToArray();
        if (Maximum is <1 or >255 || Maximum>_steps.Count || _rarities.Length!=6 || _rarities.Any(v=>!float.IsFinite(v)||v<0))
            throw new InvalidDataException($"{path} 锻造上限或稀有度表无效。");
        var grades = Section("[item weights by grade]",3);
        for (int i=0;i<grades.Length;i+=3)
        {
            int grade=grades[i].ScanInt(path), item=grades[i+1].ScanInt(path), count=grades[i+2].ScanInt(path);
            if (item<=0 || count<=0 || !_materials.TryAdd(grade,(item,count)))
                throw new InvalidDataException($"{path} 装备品级 {grade} 的锻造材料无效。");
        }
    }

    internal (int Item,int Count,int Rate)? Quote(NativeItemDefinition gear,int level,byte forging)
    {
        if (!_materials.TryGetValue(gear.UpgradeGradeAt(level),out var material)) return null;
        var step = _steps[forging];
        float rate = _rarities[gear.Rarity]*step.Weight+0.0000001f;
        return (material.Id,Math.Max(1,checked((int)(material.Count*(double)rate))),step.Rate);
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner,byte[] Reply) ForgeWeapon(LocalCharacter role,NativePvfResources resources,
        ForgeRequest request,Func<uint,uint>? draw = null)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            (LoadedCharacter,byte[]) Reject(ushort error) => (owner,NativeTownEconomyPackets.UpgradeUnavailable(error));
            var items = owner.State.Items.ToList();
            var target = items.Find(i=>i.Location=="main" && i.Slot==request.Slot);
            if (target==null || target.ItemId!=request.Item) return Reject(4);
            if (target.UnlockAtUtc.HasValue) return (owner,[0,213]);
            var gear = NativeItemCatalog.For(resources.Archive).Get(target.ItemId);
            if (gear.EquipmentSlot!=11 || target.Stackable || !gear.AllowsUpgradeLevel(3,role.Level)) return Reject(19);
            if (target.Forging>=resources.Forging.Maximum) return Reject(95);
            if (resources.Forging.Quote(gear,role.Level,target.Forging) is not {} quote) return Reject(13);
            var ore = items.Find(i=>i.Location=="main" && i.Slot==request.Material);
            if (ore==null || !ore.Stackable || ore.ItemId!=quote.Item || ore.Count<quote.Count) return Reject(22);
            if (ore.UnlockAtUtc.HasValue) return (owner,[0,213]);
            if (target.Durability!=gear.Durability) return Reject(7);
            draw ??= _nativeEquipmentUpgradeRandom.NextInclusive;
            bool success = quote.Rate==0 || draw(100000)<=10*quote.Rate;
            byte next = checked((byte)(target.Forging+(success ? 1 : 0)));
            items[items.IndexOf(target)] = target with { Forging=next };
            int remaining = ore.Count-quote.Count;
            if (remaining==0) items.Remove(ore);
            else items[items.IndexOf(ore)] = ore with { Count=remaining };
            var state = owner.State with {Items=items.ToArray()};
            SaveWorldAndItems(db,tx,role.Id,state);
            using var w = new PacketWriter();
            w.Byte(1); w.U16(request.Material); w.I32(remaining); w.Byte(target.Forging);
            w.Byte(success ? (byte)0 : (byte)1); w.Byte(next); w.U16(request.Slot);
            tx.Commit();
            return (owner with {State=state},w.ToArray());
        }
    }
}
