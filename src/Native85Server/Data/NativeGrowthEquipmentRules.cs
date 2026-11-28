using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record GrowthStep(ushort Maximum, byte Threshold, int FatiguePercent);
internal sealed class NativeGrowthEquipmentRules
{
    private readonly int _group, _death;
    private readonly Dictionary<int,int> _kinds = [];
    private readonly int[] _difficulty = new int[5];
    private readonly Dictionary<int,GrowthStep> _stages = [];

    internal NativeGrowthEquipmentRules(NativePvfArchive archive)
    {
        const string path = "etc/equipment_grow.etc";
        var tokens = archive.Tokens(path); int at = 0;
        void Need(string text) { if (at >= tokens.Count || tokens[at++].Text != text) throw new InvalidDataException(path + " " + text); }
        int Number(int min,int max)
        {
            if (at >= tokens.Count) throw new InvalidDataException(path);
            int value = tokens[at++].ScanInt(path);
            return value >= min && value <= max ? value : throw new InvalidDataException(path);
        }
        Need("[group]"); _group = Number(1,255);
        Need("[max level]"); int levels = Number(1,255);
        Need("[exp acquire]"); Need("death"); Need("[point]"); _death = Number(1,65535);
        Need("[kind]"); int kinds = Number(1,32);
        for (int i=0;i<kinds;i++)
            if (!_kinds.TryAdd(Number(0,255),Number(0,10000))) throw new InvalidDataException(path);
        Need("[level correction]");
        for (int i=0;i<6;i++) Number(int.MinValue,int.MaxValue);
        Need("[difficulty correction]");
        for (int i=0;i<_difficulty.Length;i++) _difficulty[i]=Number(0,10000);
        Need("[/exp acquire]");
        for (int i=0;i<levels;i++)
        {
            Need("[exp base]"); int stage = Number(1,levels); ushort max = (ushort)Number(0,65535); Number(0,1);
            byte threshold = 0; int penalty = 0;
            if (max!=0)
            {
                Need("[penalty]"); Need("fatigue"); threshold = (byte)Number(1,255); penalty=Number(0,100); Need("[/penalty]");
            }
            if ((stage==levels)!=(max==0) || !_stages.TryAdd(stage,new(max,threshold,penalty))) throw new InvalidDataException(path);
            Need("[/exp base]");
        }
        Need("[/group]");
    }

    internal GrowthStep? Rule(NativeItemDefinition def) => def.GrowthStage is { } key && key.Group == _group
        ? _stages.GetValueOrDefault(key.Stage) : null;

    internal WorldState Award(WorldState state, NativeItemCatalog items, int kind, byte difficulty)
    {
        if (difficulty >= _difficulty.Length || !_kinds.TryGetValue(kind == 0 ? 1 : kind,out int percent)) return state;
        WorldItem[]? changed = null;
        for (int i=0;i<state.Items.Length;i++)
        {
            var item = state.Items[i];
            if (item.Location != "equipment" || item.Slot is < 11 or > 22 || item.Identity == null ||
                Rule(items.Get(item.ItemId)) is not { Maximum: > 0 } rule || item.GrowthProgress >= rule.Maximum) continue;
            byte fatigue = (byte)Math.Min(byte.MaxValue,item.GrowthFatigue+1);
            long gain = (long)_death * percent/100 * _difficulty[difficulty]/100;
            if (fatigue >= rule.Threshold) gain = gain * rule.FatiguePercent/100;
            if (gain == 0 && percent > 0 && _difficulty[difficulty] > 0) gain = 1;
            if (gain == 0) continue;
            changed ??= state.Items.ToArray();
            changed[i] = item with { GrowthProgress=(ushort)Math.Min(rule.Maximum,item.GrowthProgress+gain),GrowthFatigue=fatigue };
        }
        return changed == null ? state : state with { Items = changed };
    }

    internal static IEnumerable<byte[]> Notices(WorldState before, WorldState after)
    {
        foreach (var item in after.Items.Where(i => i.Location=="equipment" && i.GrowthProgress!=0))
        {
            var old = before.Items.FirstOrDefault(i => i.Location=="equipment" && i.Slot==item.Slot && i.Identity==item.Identity);
            if (old==null || old.GrowthProgress>=item.GrowthProgress) continue;
            using var w = new PacketWriter();
            w.Byte(3); w.U16((ushort)item.Slot); w.U16((ushort)(item.GrowthProgress-old.GrowthProgress)); w.U16(item.GrowthProgress); w.Byte(item.GrowthFatigue);
            yield return w.ToArray();
        }
    }
}

internal sealed partial class LocalStore
{
    private static (List<(int ItemId,int Count)> Input,List<(int ItemId,int Count)> Output) ReadEquipmentConversion(
        NativePvfArchive archive, NativeItemDefinition def)
    {
        var tokens = archive.Tokens(def.Resource);
        var input = new List<(int ItemId,int Count)>();
        var output = new List<(int ItemId,int Count)>();
        bool section = false;
        for (int i=0;i<tokens.Count;i++)
        {
            if (tokens[i].Type!=5) continue;
            string? tag = tokens[i].Text;
            if (tag=="[emancipate]") section=true;
            else if (tag=="[/emancipate]") section=false;
            else if (section && tag is "[input]" or "[output]")
            {
                var rows = tag=="[input]" ? input : output;
                while (i+1<tokens.Count && tokens[i+1].Type!=5)
                {
                    if (i+2>=tokens.Count) throw new InvalidDataException(def.Resource);
                    int id=tokens[++i].ScanInt(def.Resource), count=tokens[++i].ScanInt(def.Resource);
                    if (count<=0) throw new InvalidDataException(def.Resource);
                    rows.Add((id,count));
                }
            }
        }
        return (input,output);
    }

    internal (byte Error,LoadedCharacter Owner,int Output) AdvanceGrowthEquipment(LocalCharacter role,
        NativePvfResources settings,int itemId,ushort slot)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction(deferred:false);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var target = owner.State.Items.SingleOrDefault(i => i.Location=="main" && i.Slot==slot);
            if (target?.ItemId != itemId || target.UnlockAtUtc.HasValue) return (21,owner,0);
            if (target.Identity == null) return (17,owner,0);
            var catalog = NativeItemCatalog.For(settings.Archive);
            var def = catalog.Get(itemId);
            if (settings.GrowthEquipment.Rule(def) is not { Maximum: > 0 } rule || target.GrowthProgress < rule.Maximum) return (23,owner,0);
            var (input,output) = ReadEquipmentConversion(settings.Archive,def);
            if (output.Count!=1 || output[0].Count!=1 || !catalog.Contains(output[0].ItemId) ||
                catalog.Get(output[0].ItemId).GrowthStage is not { } next || def.GrowthStage is not { } current ||
                next.Group!=current.Group || next.Stage!=current.Stage+1) return (23,owner,0);
            if (input.Count==0 || !HasNativeEventItems(owner.State,input,catalog)) return (17,owner,0);
            var removed = RemoveNativeEventItems(owner.State,input,catalog);
            if (!removed.Complete || !removed.State.Items.Contains(target)) return (17,owner,0);
            var replacement = target with { ItemId=output[0].ItemId,GrowthProgress=0,GrowthFatigue=0 };
            var updated = removed.State with { Items=removed.State.Items.Select(i=>i==target ? replacement : i).ToArray() };
            ValidateWorldState(role,updated);
            SaveWorldAndItems(db,tx,role.Id,updated); tx.Commit();
            return (0,owner with { State=updated },replacement.ItemId);
        }
    }
}
