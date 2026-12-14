using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record GmMissionProgress(int Id, ushort Current, ushort Target);
internal sealed class NativePvpMissionBook
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativePvpMissionBook> Books = new();
    internal static NativePvpMissionBook For(NativePvfArchive archive) => Books.GetValue(archive, a => new(a));

    private sealed record Combo(ushort Current, ushort Target, (int ItemId,int Count)[] Rewards);
    private sealed record Row(int Id, int Kind, string Condition, bool Daily, int Previous, int MinRank, int EndRank,
        int MinRate, int EndRate, int? Job, ushort Target, float Ratio, (int ItemId,int Count)[] Rewards,
        Dictionary<(int Job,int Growth), Combo> Combos);

    private readonly SortedDictionary<int,Row> _rows = [];
    private readonly int[] _experience;
    private readonly int[] _frequent;
    private readonly (int Id,int Weight)[] _casual;
    private readonly int _draws;

    private NativePvpMissionBook(NativePvfArchive archive)
    {
        const string system = "etc/missionsystem.etc";
        var common = archive.Tokens(system);
        int[] Numbers(string tag)
        {
            int start = NativePvfSections.FindUnique(common,system,tag)+1;
            return common.Skip(start).TakeWhile(t => t.Type != 5).Select(t => t.ScanInt(system)).ToArray();
        }
        _experience = Numbers("[mission reward exp table]");
        var frequent = Numbers("[frequent daily mission]");
        var casual = Numbers("[casual daily mission]");
        if (_experience.Length != 30 || frequent.Length == 0 || frequent.Length != frequent[0]+1 ||
            casual.Length == 0 || casual.Length%2 != 1 || casual[0] < 0 || casual[0] > casual.Length/2)
            throw new InvalidDataException(system);
        _frequent = frequent[1..];
        _draws = casual[0];
        _casual = casual.Skip(1).Chunk(2).Select(x => (x[0],x[1])).ToArray();
        var index=NativeCharacterInitialData.Index(archive,"pvp_mission/mission.lst");
        foreach (var (id,name) in index)
        {
            string path = "pvp_mission/"+name;
            var t = archive.Tokens(path);
            int At(string tag, bool required=true) => NativePvfSections.FindUnique(t,path,tag,required);
            int Num(int n) => (uint)n < t.Count ? t[n].ScanInt(path) : throw new InvalidDataException(path);
            (int ItemId,int Count)[] Reward(int at)
            {
                var items = new List<(int,int)>();
                if (at < 0) return [];
                while (++at < t.Count && t[at].Type != 5)
                {
                    int item = Num(at), count = Num(++at);
                    if (item < 0 || count <= 0) throw new InvalidDataException(path+" [reward item]");
                    items.Add((item,count));
                }
                return items.ToArray();
            }
            int kind=Num(At("[kind]")+1), rank=At("[rank range]"), rate=At("[rate range]",false);
            int previous=Num(At("[prev mission]")+1), cond=At("[condition]")+1;
            if(previous!=-1 && !index.ContainsKey(previous))
                throw new InvalidDataException($"{path} [prev mission] {previous} 未登记在 pvp_mission/mission.lst。");
            int job=At("[target character]",false), ratio=At("[difficulty_ratio]",false);
            int target=0;
            var combos=new Dictionary<(int,int),Combo>();
            (int ItemId,int Count)[] rewards=[];
            if (kind is 31 or 32)
            {
                for (int at=cond+1; at<t.Count; at++)
                {
                    if (t[at].Type!=5 || t[at].Text!="[job]") continue;
                    int type=NativeJobIds.FromTag(t[++at].Text!), grow=Num(++at), size=Num(++at);
                    if(size < 0 || size > 8 || at+size*2+1>=t.Count) throw new InvalidDataException(path+" [job]");
                    ushort current=0, total=0;
                    for(int n=0;n<size;n++)
                    {
                        _=Num(++at); int value=Num(++at)&15;
                        if(n<4) current=(ushort)((current<<4)|value);
                        else total=(ushort)((total<<4)|value);
                    }
                    if(size>4) total=(ushort)(total<<((8-size)*4));
                    if(t[at+1].Text!="[reward item]") throw new InvalidDataException(path+" [job] reward");
                    combos.Add((type,grow),new(current,total,Reward(at+1)));
                }
            }
            else
            {
                target=t[cond].Text switch {
                    "[winning streak]" or "[remain HP]" or "[remains HP]" or "[remainS HP]" or "[kill]" or "[within]" => Num(cond+3),
                    "[move_channel]" or "[move_channel_total]" => 1,
                    "[join]" or "[winning count]" or "[kill count]" or "[hereafter join]" or "[hereafter winning count]" or "[hereafter kill count]" or "[revenge]" => Num(cond+2),
                    _ => throw new InvalidDataException(path+" [condition] "+t[cond].Text)
                };
                rewards=Reward(At("[reward item]",false));
            }
            if(id is <=0 or >=256 || kind is <=0 or >35)
                throw new InvalidDataException($"{path} 决斗任务编号须为 1–255、类别须为 1–35，实际编号 {id}、类别 {kind}。");
            _rows.Add(id,new(id,kind,t[cond].Text!,t[At("[grade]")+1].Text=="[daily]",previous,Num(rank+1),Num(rank+2),
                rate<0?-1:Num(rate+1),rate<0?-1:Num(rate+2),job<0?null:NativeJobIds.FromTag(t[job+1].Text!),
                checked((ushort)target),ratio<0?0:t[ratio+1].ScanFloat(path),rewards,combos));
        }
        if (_frequent.Concat(_casual.Select(x=>x.Id)).Any(id=>!_rows.TryGetValue(id,out var row)||!row.Daily) ||
            _casual.Any(x=>x.Weight<=0)) throw new InvalidDataException(system+" daily mission");
    }

    internal Dictionary<int,GmMissionProgress> Select(LoadedCharacter role, WorldPvpMissions saved, bool daily)
    {
        var job=((int)role.Character.Job, role.Character.FirstGrowType);
        var slots=saved.Active.Where(p=>_rows.TryGetValue(p.Value.Id,out var row) && row.Kind==p.Key
            && (row.Combos.Count==0 || row.Combos.ContainsKey(job)) && (p.Key!=27 || saved.Within==row.Id))
            .ToDictionary();
        int grade=role.Character.PvpRecord.Grade, rate=10*BitOperations.PopCount((uint)saved.History&1023u);
        bool Eligible(Row r) => (!r.Job.HasValue || r.Job==job.Item1) && (r.MinRank==-1 || grade>=r.MinRank && grade<r.EndRank)
            && (r.MinRate==-1 || rate>=r.MinRate && rate<r.EndRate) && (r.Combos.Count==0 || r.Combos.ContainsKey(job))
            && (r.Condition switch {
                "[move_channel_total]" => !saved.Cleared.Contains(r.Id) && r.Previous!=-1 && !saved.Cleared.Contains(r.Previous)
                    && !slots.ContainsKey(7) && !slots.ContainsKey(27) && saved.Within==0,
                "[within]" => saved.Within==r.Id && !saved.Cleared.Contains(r.Id),
                "[remainS HP]" or "[remains HP]" => !saved.Cleared.Contains(r.Id),
                "[join]" or "[winning count]" or "[kill count]" or "[move_channel]" or "[combo clear]" =>
                    !saved.Cleared.Contains(r.Id) && (r.Previous==-1 || saved.Cleared.Contains(r.Previous)),
                _ => true
            });
        void Add(Row r)
        {
            if(slots.ContainsKey(r.Kind) || !Eligible(r)) return;
            var combo=r.Combos.GetValueOrDefault(job);
            ushort start=combo?.Current ?? (r.Kind is >=1 and <=5 && r.Previous>=0 ? _rows[r.Previous].Target : (ushort)0);
            slots.Add(r.Kind,new(r.Id,start,combo?.Target ?? r.Target));
        }
        if(!daily) foreach(var row in _rows.Values.Where(r=>!r.Daily)) Add(row);
        else
        {
            foreach(var key in slots.Where(p=>_rows[p.Value.Id].Daily).Select(p=>p.Key).ToArray()) slots.Remove(key);
            foreach(int id in _frequent) Add(_rows[id]);
            var pool=_casual.ToList();
            for(int i=0;i<_draws;i++)
            {
                int roll=Random.Shared.Next(pool.Sum(row=>row.Weight));
                int at=0; while(roll>=pool[at].Weight) roll-=pool[at++].Weight;
                Add(_rows[pool[at].Id]); pool.RemoveAt(at);
            }
        }
        return slots;
    }

    internal WorldPvpMissions OnSelection(LoadedCharacter role,long dayStart)
    {
        var saved=role.State.PvpMissions ?? new(0,0,0,0,[]);
        bool fresh=saved.Active.Count==0 && saved.Cleared.Length==0;
        var selected=saved with {Active=Select(role,saved,false)};
        if(fresh || role.State.FatigueDayStartUtc<dayStart)
            return selected with {Active=Select(role,selected,true)};
        return selected.Active.Count==saved.Active.Count && selected.Active.All(p=>saved.Active.TryGetValue(p.Key,out var old) && old==p.Value)
            ? saved : selected;
    }

    internal (int Xp,(int ItemId,int Count)[] Items) Reward(int id,LocalCharacter role)
    {
        var row=_rows[id]; var items=row.Combos.Count==0?row.Rewards:row.Combos[((int)role.Job,role.FirstGrowType)].Rewards;
        // PvP_MissionSystem::get_BaseMissionExp_byRank gives unranked missions zero base experience.
        int experience=(uint)row.MinRank<_experience.Length ? _experience[row.MinRank] : 0;
        return (checked((int)(experience*(double)row.Ratio)),items);
    }
    internal bool IsDaily(int id) => _rows[id].Daily;
    internal bool HasClearedStealingMission(WorldPvpMissions saved) =>
        saved.Cleared.Any(id => _rows.TryGetValue(id,out var mission) && mission.Kind==6);

    internal byte[] Packet(WorldPvpMissions saved)
    {
        using var w=new PacketWriter(); w.Byte(checked((byte)saved.Active.Count));
        foreach(var (kind,slot) in saved.Active.OrderBy(x=>x.Key))
        {
            w.U16(checked((ushort)slot.Id));
            w.U16(kind==27 ? (ushort)BitOperations.PopCount((uint)slot.Current&31u) : slot.Current);
            w.U16(kind is 27 or 31 or 32 ? slot.Target : _rows[slot.Id].Target);
        }
        var flags=new byte[32];
        foreach(int id in saved.Cleared) if(id is >0 and <256) flags[id/8]|=(byte)(1<<(id%8));
        w.Bytes(flags); return w.ToArray();
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner, WorldPvpMissions Missions,int[] Slots,bool Cleared,byte Error) GmPvpMission(LocalCharacter role,
        NativePvfResources resources,NativeGmOperation op,int arg,int value)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var saved=owner.State.PvpMissions ?? new(0,0,0,0,[]);
        var book=resources.PvpMissions;
        if(op==NativeGmOperation.ResetMissionList) saved=new(0,0,0,0,[]);
        var active=book.Select(owner,saved,false);
        if(op==NativeGmOperation.DailyMissions) active=book.Select(owner,saved with {Active=active},true);
        bool cleared=false;
        int[] slots=[];
        if(op==NativeGmOperation.Mission && active.TryGetValue(arg,out var field))
            active[arg]=field with {Current=checked((ushort)value)};
        if(op is NativeGmOperation.ClearMission or NativeGmOperation.ClearMissionKind or NativeGmOperation.ClearCombo)
        {
            int kind=op switch {
                NativeGmOperation.ClearMission => active.FirstOrDefault(p=>p.Value.Id==arg).Key,
                NativeGmOperation.ClearCombo => role.FirstGrowType==0?31:32,
                _=>arg
            };
            if(active.TryGetValue(kind,out var completed))
            {
                var reward=book.Reward(completed.Id,role);
                var state=owner.State;
                if(!TryInsertNativeItems(state,reward.Items,NativeItemCatalog.For(resources.Archive),out var grants))
                    return (owner,saved with {Active=active},[],false,4);
                active.Remove(kind);
                state=grants.State; slots=grants.Changed.Select(x=>x.Slot).ToArray();
                using var cmd=db.CreateCommand(); cmd.Transaction=tx;
                cmd.Parameters.AddWithValue("$character",role.Id);
                cmd.CommandText="SELECT result FROM character_pvp_result WHERE character_id=$character";
                var data=(byte[]?)cmd.ExecuteScalar() ?? new byte[132];
                var record=NativePvpRecord.FromStorage(data);
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8),checked(record.Points+reward.Xp));
                cmd.CommandText="""
                    INSERT INTO character_pvp_result(character_id,result) VALUES($character,$result)
                    ON CONFLICT(character_id) DO UPDATE SET result=excluded.result
                    """;
                cmd.Parameters.AddWithValue("$result",data);cmd.ExecuteNonQuery();
                owner=owner with {State=state,Character=owner.Character with {PvpRecord=NativePvpRecord.FromStorage(data)}};
                saved=saved with {Cleared=saved.Cleared.Append(completed.Id).Distinct().ToArray(),Within=kind==27?0:saved.Within};
                if(!book.IsDaily(completed.Id)) active=book.Select(owner,saved with {Active=active},false);
                cleared=true;
            }
        }
        saved=saved with {Active=active};
        owner=owner with {State=owner.State with {PvpMissions=saved}};
        SaveWorldAndItems(db,tx,role.Id,owner.State); tx.Commit();
        return (owner,saved,slots,cleared,0);
    }
}
