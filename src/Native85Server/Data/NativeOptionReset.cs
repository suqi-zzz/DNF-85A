using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record OptionResetRequest(ushort ItemSlot, ushort MaterialSlot, ushort Number)
{
    internal static OptionResetRequest Read(byte[] body)
    {
        var r = new PacketReader(body);
        var request = new OptionResetRequest(r.U16(), r.U16(), r.U16());
        r.EndWithCipherTail();
        return request;
    }
}

internal sealed class NativeOptionResetRules
{
    private sealed record Band(int Begin, int End, uint Cumulative);
    private readonly Dictionary<byte,List<Band>> _bands = [];
    private readonly HashSet<int> _gradeless = [];

    internal NativeOptionResetRules(NativePvfArchive archive)
    {
        foreach (string path in NativeRandomOptionCatalog.RuleFiles)
        {
            var tokens = archive.Tokens(path);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Type != 5) continue;
                if (tokens[i].Text == "[gradeless postfix]")
                {
                    while (i + 1 < tokens.Count && tokens[i + 1].Type != 5) _gradeless.Add(tokens[++i].ScanInt(path));
                }
                else if (tokens[i].Text == "[postfix grade modification]")
                {
                    while (i + 1 < tokens.Count && tokens[i + 1].Type != 5)
                    {
                        if (tokens.Count - i <= 5) throw new InvalidDataException(path);
                        byte rarity = checked((byte)tokens[++i].ScanInt(path));
                        _ = tokens[++i].ScanInt(path);
                        int begin = tokens[++i].ScanInt(path), end = tokens[++i].ScanInt(path);
                        uint weight = checked((uint)tokens[++i].ScanInt(path));
                        if (begin < 0 || end <= begin) throw new InvalidDataException(path);
                        if (!_bands.TryGetValue(rarity, out var bands)) _bands.Add(rarity, bands = []);
                        bands.Add(new(begin, end, checked((bands.LastOrDefault()?.Cumulative ?? 0) + weight)));
                    }
                }
            }
        }
    }

    internal byte Reset(NativeEquipmentOptions options, int rarity, ushort number, NativeMt19937 weights,
        NativeMt19937 values, out NativeEquipmentOptions updated)
    {
        updated = options;
        if (options.First.Index == 0 || number > 2) return 19;
        NativeOptionField field = number switch { 0 => options.First, 1 => options.Second, _ => options.Third };
        bool changed = options.Changed.Index != 0 && (options.ChangedSeed & 3) == number;
        byte index = changed ? options.Changed.Index : field.Index;
        if (index == 0 || _gradeless.Contains(index)) return 23;
        if (!_bands.TryGetValue(checked((byte)rarity), out var bands) || bands[^1].Cumulative == 0) return 19;
        uint roll = weights.NextInclusive(bands[^1].Cumulative - 1);
        Band band = bands.First(b => roll < b.Cumulative);
        byte value = (byte)Math.Min(100u, (uint)band.Begin + values.NextInclusive((uint)(band.End - band.Begin - 1)));
        field = field with { First = value, Second = value };
        updated = number switch { 0 => options with { First = field }, 1 => options with { Second = field }, _ => options with { Third = field } };
        if (changed) updated = updated with { Changed = options.Changed with { First = value, Second = value } };
        return 0;
    }
}

internal sealed partial class LocalStore
{
    private (NativeMt19937 Weights, NativeMt19937 Values)? _resetStreams;

    internal (byte Error,LoadedCharacter? Owner) ChangeEquipmentOption(LocalCharacter role,NativePvfResources settings,ushort slot,byte number)
    {
        lock (_gate)
        {
            using var db=Open();
            using var tx=db.BeginTransaction(deferred:false);
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            var target=owner.State.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==slot);
            if(target?.RandomOptions is not { } options) return (17,null);
            if(target.UnlockAtUtc.HasValue) return (213,null);
            if(number>2 || options.First.Index==0) return (19,null);
            if((number switch { 0=>options.First,1=>options.Second,_=>options.Third }).Index==0) return (17,null);
            if(options.Changed.Index!=0 && (options.ChangedSeed&3)!=number) return (4,null);
            var item=NativeItemCatalog.For(settings.Archive).Get(target.ItemId);
            if(settings.OptionGive.ChangeCost(item) is not int price) return (17,null);
            if(owner.State.Money<price) return (10,null);
            if(settings.OptionGive.Generate(item,options,number) is not { } updated) return (19,null);
            var state=owner.State with { Money=owner.State.Money-price,
                Items=owner.State.Items.Select(i=>i==target ? i with { RandomOptions=updated } : i).ToArray() };
            SaveWorldAndItems(db,tx,role.Id,state);
            tx.Commit();
            return (0,owner with {State=state});
        }
    }

    internal (byte Error, LoadedCharacter? Owner) ResetEquipmentOption(LocalCharacter role, NativePvfResources settings,
        OptionResetRequest request)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, settings.Templates[role.Job], settings.Archive);
            var items = owner.State.Items;
            var target = items.SingleOrDefault(i => i.Location == "main" && i.Slot == request.ItemSlot);
            if (target == null) return (17, null);
            if (target.UnlockAtUtc.HasValue) return (213, null);
            if (target.RandomOptions is not { } options || options.First.Index == 0 || request.Number > 2) return (19, null);
            var material = items.SingleOrDefault(i => i.Location == "main" && i.Slot == request.MaterialSlot);
            if (material is not { Stackable: true, ItemId: 15 or 897 or 690000114, Count: > 0 }) return (21, null);
            var definition = NativeItemCatalog.For(settings.Archive).Get(target.ItemId);
            uint seed = unchecked((uint)_clock.GetUtcNow().ToUnixTimeSeconds());
            var streams = _resetStreams ??= (new NativeMt19937(seed), new NativeMt19937(seed));
            byte error = settings.OptionReset.Reset(options, definition.Rarity, request.Number, streams.Weights, streams.Values, out var updated);
            if (error != 0) return (error, null);
            var state = owner.State with { Items = items.Where(i => i != material || i.Count > 1)
                .Select(i => i == material ? material with { Count = material.Count - 1 }
                    : i == target ? target with { RandomOptions = updated } : i).ToArray() };
            ValidateWorldState(role, state);
            SaveWorldAndItems(db, tx, role.Id, state);
            tx.Commit();
            return (0, owner with { State = state });
        }
    }
}
