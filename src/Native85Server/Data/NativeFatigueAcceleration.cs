using System.Runtime.CompilerServices;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed class NativeFatigueAcceleration
{
    private const string EventPath = "event/fatigue/eventfatigue.etc";
    private const string BuffPath = "etc/variousbufflist.etc";
    private readonly HashSet<int> _dungeons = [];
    private static readonly ConditionalWeakTable<NativePvfArchive,NativeFatigueAcceleration> Catalogs = new();
    internal static NativeFatigueAcceleration For(NativePvfArchive archive) => Catalogs.GetValue(archive, a=>new(a));
    internal ushort Limit { get; }
    internal int Buff { get; }
    internal int Rarity { get; }
    internal int RarityBonus { get; }
    internal int BossBonus { get; }
    private readonly int[] _parameters = [];
    internal bool Supports(int dungeon) => Limit != 0 && _dungeons.Contains(dungeon);

    private NativeFatigueAcceleration(NativePvfArchive archive)
    {
        if (archive.ResolveServerScript(EventPath) == null || archive.ResolveServerScript(BuffPath) == null) return;
        var eventRows = archive.Tokens(EventPath);
        var areas = new List<int>();
        ushort limit = 0;
        bool ordinary = false;
        for (int i=0;i<eventRows.Count;i++)
        {
            if (eventRows[i].Type != 5) continue;
            switch(eventRows[i].Text)
            {
                case "[max fatigue]": limit = checked((ushort)eventRows[++i].ScanInt(EventPath)); break;
                case "[apply buff index]": Buff = eventRows[++i].ScanInt(EventPath); break;
                case "[apply dungeon type]": ordinary = eventRows[++i].Text == "normal"; break;
                case "[apply area list]":
                    while (i+1<eventRows.Count && eventRows[i+1].Type is 2 or 3 or 4) areas.Add(eventRows[++i].ScanInt(EventPath));
                    break;
            }
        }
        if (limit==0 || !ordinary || Buff<=0 || areas.Count==0) return;
        var buffs=archive.Tokens(BuffPath);
        var effects=new Dictionary<string,int[]>();
        bool selected=false,apply=false,oneMatch=false,hasGroup=false,hasIcon=false;
        string? name=null;
        for(int i=0;i<buffs.Count;i++)
        {
            if(buffs[i].Type!=5)continue;
            if(buffs[i].Text=="[index]") { selected=buffs[++i].ScanInt(BuffPath)==Buff; continue; }
            if(!selected)continue;
            switch(buffs[i].Text)
            {
                case "[/index]": selected=false; break;
                case "[system group]": hasGroup=!string.IsNullOrEmpty(buffs[++i].Text); break;
                case "[icon index]": hasIcon=buffs[++i].ScanInt(BuffPath)>=0; break;
                case "[effect]": name=null; break;
                case "[name]": name=buffs[++i].Text; break;
                case "[apply type]": apply=true; break;
                case "[/apply type]": apply=false; break;
                case "[type]" when apply: oneMatch=buffs[++i].Text=="dungeon_one_match"; break;
                case "[param]":
                    var args=new List<int>();
                    while(i+1<buffs.Count && buffs[i+1].Type is 2 or 3 or 4) args.Add(buffs[++i].ScanInt(BuffPath));
                    if(apply) _parameters=args.ToArray();
                    else if(name!=null && !effects.TryAdd(name,args.ToArray())) return;
                    break;
            }
        }
        if(!hasGroup || !hasIcon || !oneMatch || _parameters is not [1,0] || effects.Count!=6 ||
            !new[]{"physical_attack","physical_defence","magical_attack","magical_defence"}.All(k=>effects.GetValueOrDefault(k) is {Length:1}) ||
            effects.GetValueOrDefault("unique_rarity_item_drop_rate") is not [var rarity,var rarityBonus] ||
            effects.GetValueOrDefault("boss_drop_rate") is not [var bossBonus] || rarity is <0 or >5 || rarityBonus<0 || bossBonus<0) return;
        var world=NativeWorldMapCatalog.For(archive);
        foreach(int id in areas)
        {
            if(!world.Maps.TryGetValue(id,out var map))return;
            _dungeons.UnionWith(map.ExistingDungeonIds);
        }
        Rarity=rarity; RarityBonus=rarityBonus; BossBonus=bossBonus; Limit=limit;
    }

    internal byte[] Packet(WorldState state,int? dungeon=null,bool ordinary=true)
    {
        using var w=new PacketWriter();
        w.U16(Limit); w.Byte(Limit==0 ? (byte)0 : dungeon.HasValue && (!ordinary || !Supports(dungeon.Value))
            ? (byte)3 : state.AcceleratedFatigue ? (byte)1 : (byte)0);
        return w.ToArray();
    }
    internal byte[] BuffPacket(bool add)
    {
        using var w=new PacketWriter(); w.Byte(1); w.I32(Buff);
        if(add) foreach(int parameter in _parameters)w.I32(parameter);
        return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal (byte Error,LoadedCharacter Owner) ToggleAcceleration(LocalCharacter role,NativePvfResources settings,bool enabled)
    {
        lock(_gate)
        {
            using var db=Open(); using var tx=db.BeginTransaction();
            var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
            if(settings.Acceleration.Limit==0)return (178,owner);
            if(enabled && owner.State.Fatigue<=settings.Acceleration.Limit)return (22,owner);
            var state=owner.State with { AcceleratedFatigue=enabled };
            SaveWorldDocument(db,tx,role.Id,state);tx.Commit();
            return (0,owner with { State=state });
        }
    }
}
