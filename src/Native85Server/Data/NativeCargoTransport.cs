using System.Text.Json;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed class NativeCargoTransportRules
{
    private sealed class Rule
    {
        internal Dictionary<int,int> Grades { get; } = [];
        internal Dictionary<int,int> Rarities { get; } = [];
        internal HashSet<string> Equipment { get; } = new(StringComparer.Ordinal);
        internal HashSet<int> Excluded { get; } = [];
        internal HashSet<int> Included { get; } = [];
        internal bool ExcludesGrowth { get; set; }
    }

    private readonly Dictionary<int,Rule> _rules = [];

    internal NativeCargoTransportRules(NativePvfArchive archive)
    {
        const string file = "etc/cargotransportstone.etc";
        var tokens = archive.Tokens(file);
        int at = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(file) : throw new InvalidDataException(file);
        bool Data() => at < tokens.Count && tokens[at].Type != 5;
        string Text() => at < tokens.Count && tokens[at++] is { Type: 7, Text: string value }
            ? value : throw new InvalidDataException(file);
        void Close(string tag)
        {
            if (at >= tokens.Count || tokens[at++].Text != "[/" + tag[1..]) throw new InvalidDataException(file);
        }
        while (at < tokens.Count)
        {
            if (tokens[at++].Text != "[stone type]") throw new InvalidDataException(file);
            int type = Number();
            var rule = new Rule();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            while (at < tokens.Count && tokens[at].Text != "[/stone type]")
            {
                string tag = tokens[at++].Text ?? throw new InvalidDataException(file);
                if (!seen.Add(tag)) throw new InvalidDataException(file);
                switch (tag)
                {
                    case "[cargo transport stone grade]":
                    case "[cargo transport stone rarity weight]":
                        bool grade = tag == "[cargo transport stone grade]";
                        var table = grade ? rule.Grades : rule.Rarities;
                        while (Data())
                        {
                            int key = Number(), weight = Number();
                            if (weight <= 0 || (grade ? key is < 1 or > 100 || (key-1)%10 != 0 : key is < 0 or > 20) ||
                                !table.TryAdd(key,weight)) throw new InvalidDataException(file);
                        }
                        break;
                    case "[cargo transport stone enable equip type]":
                        while (Data())
                            if (!rule.Equipment.Add(Text())) throw new InvalidDataException(file);
                        break;
                    case "[cargo transport stone except index]":
                    case "[cargo transport stone include index]":
                        var ids = tag == "[cargo transport stone except index]" ? rule.Excluded : rule.Included;
                        while (Data())
                        {
                            int id = Number();
                            if (id <= 0 || !ids.Add(id)) throw new InvalidDataException(file);
                        }
                        break;
                    case "[cargo transport stone except etc]":
                        while (Data())
                        {
                            if (Text() != "growthType" || rule.ExcludesGrowth) throw new InvalidDataException(file);
                            rule.ExcludesGrowth = true;
                        }
                        break;
                    case "[ui index]":
                        if (Number() <= 0) throw new InvalidDataException(file);
                        break;
                    default: throw new InvalidDataException($"跨界石规则字段未知：{tag}");
                }
                Close(tag);
            }
            Close("[stone type]");
            if (rule.Grades.Count == 0 || rule.Rarities.Count == 0 || rule.Equipment.Count == 0 ||
                !seen.Contains("[cargo transport stone except etc]") || !seen.Contains("[cargo transport stone except index]") ||
                !seen.Contains("[ui index]") || (long)rule.Grades.Values.Max()*rule.Rarities.Values.Max() > ushort.MaxValue ||
                !_rules.TryAdd(type,rule)) throw new InvalidDataException(file);
        }
    }

    internal int Required(int type, NativeItemDefinition gear)
    {
        if (!_rules.TryGetValue(type,out var rule) || rule.Excluded.Contains(gear.Id) || gear.MinimumLevel <= 0) return 0;
        if (!(rule.Equipment.Contains(gear.EquipmentType) && !(gear.HasGrowthRecord && rule.ExcludesGrowth)) &&
            !rule.Included.Contains(gear.Id)) return 0;
        int bracket = (gear.MinimumLevel-1)/10*10+1;
        return rule.Grades.GetValueOrDefault(bracket) * rule.Rarities.GetValueOrDefault(gear.Rarity);
    }
}

internal readonly record struct CargoTransportRequest(ushort Material, ushort Equipment)
{
    internal static CargoTransportRequest Read(byte[] body)
    {
        var reader = new PacketReader(body);
        var request = new CargoTransportRequest(reader.U16(),reader.U16());
        reader.EndWithCipherTail();
        return request;
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner,byte[] Reply) TransportEquipment(LocalCharacter role, NativePvfResources resources,
        CargoTransportRequest request, int place)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred:false);
            var cargo = ReadAccountCargo(db,tx,role.AccountId);
            if (cargo == null) return (null,[0,17]);
            var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
            var items = owner.State.Items.ToList();
            var stone = items.Find(i=>i.Location=="main" && i.Slot==request.Material);
            var gear = items.Find(i=>i.Location=="main" && i.Slot==request.Equipment);
            if (stone == null || gear == null || request.Material == request.Equipment) return (null,[0,19]);
            if (stone.UnlockAtUtc.HasValue || gear.UnlockAtUtc.HasValue) return (null,[0,213]);
            var catalog = NativeItemCatalog.For(resources.Archive);
            if (!stone.Stackable || catalog.Get(stone.ItemId).CargoTransportType is not int type || gear.Stackable || gear.Count!=1)
                return (null,[0,7]);
            var places = NativeStackableUseCatalog.For(resources.Archive).Get(stone.ItemId).UsablePlaces;
            if (places.Length != 0 && !places.Contains(place) && !(place==4 && places.Contains(1))) return (null,[0,7]);
            var definition = catalog.Get(gear.ItemId);
            if (definition.InventoryCategory != 1 || definition.EquipmentSlot is < 11 or > 22 ||
                definition.AttachType is "[account]" or "[free]" ||
                definition.AttachType is "[sealing]" or "[sealing trade]" && gear.SealState==1 ||
                definition.AttachType=="[trade limit]" && (gear.Attributes>>5)>0) return (null,[0,7]);
            int cost = resources.CargoTransport.Required(type,definition);
            if (cost <= 0 || definition.HasGrowthRecord && (definition.GrowthStage == null || gear.Identity == null)) return (null,[0,7]);
            if (stone.Count < cost) return (null,[0,22]);
            int left = stone.Count-cost;
            if (left > ushort.MaxValue) return (null,[0,7]);
            var occupied = ReadCargoItems(db,tx,role.AccountId,cargo.Capacity).Select(i=>i.Slot).ToHashSet();
            int slot = Enumerable.Range(0,cargo.Capacity).FirstOrDefault(i=>!occupied.Contains(i),-1);
            if (slot < 0 || slot > ushort.MaxValue) return (null,[0,4]);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO account_cargo_items(m_id,slot,document) VALUES($account,$slot,$document)";
            cmd.Parameters.AddWithValue("$account",role.AccountId);
            cmd.Parameters.AddWithValue("$slot",slot);
            cmd.Parameters.AddWithValue("$document",JsonSerializer.Serialize(gear with { Location="account-cargo", Slot=slot, GrowthProgress=0, GrowthFatigue=0 }));
            cmd.ExecuteNonQuery();
            if (left==0) items.Remove(stone);
            else items[items.IndexOf(stone)] = stone with { Count=left };
            items.Remove(gear);
            var updated = owner.State with { Items=items.ToArray() };
            ValidateWorldState(role,updated);
            SaveWorldAndItems(db,tx,role.Id,updated);
            tx.Commit();
            using var reply = new PacketWriter();
            reply.Byte(1); reply.U16(request.Material); reply.U16(request.Equipment);
            reply.U16((ushort)left); reply.U16((ushort)slot);
            return (owner with { State=updated },reply.ToArray());
        }
    }
}
