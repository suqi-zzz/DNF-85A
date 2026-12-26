using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record ChampionBuff(int Id,string Effect,int[] Values)
{
    internal NativePacket Notice()
    {
        using var w=new PacketWriter();w.Byte(1);w.I32(Id);w.I32(1);w.I32(0);
        return new(0,(ushort)NotificationType.ENUM_NOTIPACKET_CHARACTER_ADD_BUFF,w.ToArray());
    }
}

internal sealed class NativeChampionBreak
{
    private readonly HashSet<int> _dungeons;
    private readonly Dictionary<int,ChampionBuff> _buffs=[];
    private readonly int[] _rewards;
    private readonly int _chance,_increment;
    internal int Threshold {get;}
    internal NativeChampionBreak(NativePvfArchive archive)
    {
        const string path="etc/dungeonetc/championbreaksystem.etc", effects="etc/variousbufflist.etc";
        var t=archive.Tokens(path);
        int[] Numbers(string tag)=>t.Skip(NativePvfSections.FindUnique(t,path,tag)+1)
            .TakeWhile(v=>v.Type!=5).Select(v=>v.ScanInt(path)).ToArray();
        _rewards=Numbers("[rewards]");
        _dungeons=Numbers("[dungeon index]").ToHashSet();
        if(Numbers("[monster numbers]") is not [var count] || count<=0 ||
            Numbers("[booster card probability]") is not [var chance,var increment] || chance is <0 or >10000 ||
            increment<0 || _rewards.Length==0 || _rewards.Any(i=>i<=0))
            throw new InvalidDataException($"{path} 精英击杀门槛、概率或奖励无效");
        Threshold=count;_chance=chance;_increment=increment;
        var entries=archive.Tokens(effects);
        for(int i=0;i<entries.Count;i++)
        {
            if(entries[i].Text!="[index]") continue;
            if(++i==entries.Count) throw new InvalidDataException($"{effects} [index] 缺少编号");
            int id=entries[i].ScanInt(effects);
            if(!_rewards.Contains(id)) continue;
            int end=i+1;
            while(end<entries.Count && entries[end].Text!="[/index]") end++;
            if(end==entries.Count) throw new InvalidDataException($"{effects} 增益 {id} 未闭合");
            var row=entries.Skip(i+1).Take(end-i-1).ToArray();
            string ReadText(string tag,out int next)
            {
                int at=NativePvfSections.FindUnique(row,effects,tag)+1;
                if(at>=row.Length || row[at] is not {Type:7,Text:{} text})
                    throw new InvalidDataException($"{effects} 增益 {id} 的 {tag} 缺少字符串");
                next=at+1;
                return text;
            }
            int[] Params(int at)
            {
                if(at>=row.Length || row[at++].Text!="[param]")
                    throw new InvalidDataException($"{effects} 增益 {id} 缺少 [param]");
                var values=new List<int>();
                while(at<row.Length && row[at].Type!=5) values.Add(row[at++].ScanInt(effects));
                if(at==row.Length || row[at].Text!="[/param]")
                    throw new InvalidDataException($"{effects} 增益 {id} 参数未闭合");
                return values.ToArray();
            }
            string name=ReadText("[name]",out int effectAt);
            var values=Params(effectAt);
            if(ReadText("[system group]",out _)!="Champion_Break" || ReadText("[type]",out int typeAt)!="dungeon_one_match" ||
                Params(typeAt) is not [1,0] || values.Any(v=>v<0) ||
                (name,values) is not (("hunter_exp_rate" or "dungeon_clear_exp_rate",[_]) or
                    ("upgrade_weapon_item",[<=31]) or ("unique_rarity_item_drop_rate",[3,_]) or
                    ("upgrade_random_item_drop_rate",[_,_,<=100])))
                throw new InvalidDataException($"{effects} 精英奖励 {id} 的效果或生效范围无效");
            if(!_buffs.TryAdd(id,new(id,name,values))) throw new InvalidDataException($"{effects} 精英增益 {id} 重复");
            i=end;
        }
        if(_rewards.Any(i=>!_buffs.ContainsKey(i))) throw new InvalidDataException($"{effects} 缺少精英奖励定义");
    }
    internal bool Enabled(int id)=>_dungeons.Contains(id);
    internal ChampionBuff Buff(int id)=>_buffs.TryGetValue(id,out var value) ? value :
        throw new InvalidDataException($"精英奖励 {id} 已不在当前 PVF 中");
    internal int Roll(int kills,NativeLibcRandom random)
    {
        long threshold=Math.Min(10000,_chance+(long)(kills-Threshold)*_increment);
        return random.GetRandInt(10000)<threshold ? _rewards[random.GetRandInt(_rewards.Length)] : 0;
    }
}
