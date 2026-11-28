using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record TournamentPrize(int Item,int Count);
internal sealed record TournamentSettlement(string Archive,int Rounds,int Experience,TournamentPrize[][] Cards,int[] Picks)
{
    public WorldItem[] QuestItems { get; init; } = [];
    internal byte[] Notice()
    {
        using var w=new PacketWriter();
        w.Byte(checked((byte)Rounds)); w.I32(Experience); w.Byte(checked((byte)QuestItems.Length));
        foreach(var item in QuestItems)
        {
            w.U16(checked((ushort)item.Slot)); w.I32(item.ItemId); w.I32(item.WireAddInfo);
            w.U16(checked((ushort)item.Durability)); w.Byte(item.DisplayAmplifyType); w.U16(item.DisplayAmplifyValue);
        }
        foreach(var group in Cards)
        {
            w.Byte(checked((byte)group.Length));
            foreach(var card in group) { w.I32(card.Item); w.I32(card.Count); w.U16(0); }
        }
        return w.ToArray();
    }
    internal byte[] Selection()
    {
        using var w=new PacketWriter(); w.Byte(1);
        for(int i=0;i<2;i++)
        {
            w.Byte(2);
            for(int k=0;k<2;k++) w.Byte(Picks[i]==k ? (byte)0 : byte.MaxValue);
        }
        return w.ToArray();
    }
}

internal sealed class NativeTournamentRules
{
    private readonly Dictionary<int,(int Gold,int Item,int Total)> _rates=[];
    private readonly Dictionary<int,int> _experience=[];
    private readonly List<(int Item,int Count,int Weight)> _items=[];
    private readonly float _goldScale;
    internal int RoundFatigue { get; }

    internal NativeTournamentRules(IReadOnlyList<ScriptToken> tokens,string path)
    {
        int at=0;
        int Number() => at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        void End(string tag) { if(at>=tokens.Count || tokens[at++].Text!=tag) throw new InvalidDataException(path); }
        _goldScale=1;
        while(at<tokens.Count)
        {
            if(tokens[at++] is not {Type:5,Text:{ } tag}) continue;
            switch(tag)
            {
                case "[tournament round fatigue]":
                    RoundFatigue=Number();
                    if(RoundFatigue is <0 or >ushort.MaxValue) throw new InvalidDataException(path);
                    break;
                case "[tournament clear reward gold rate]":
                    if(at==tokens.Count) throw new InvalidDataException(path);
                    float scale=tokens[at++].ScanFloat(path);
                    _goldScale=scale<0 ? 1 : scale;
                    break;
                case "[tournament clear reward exp]":
                    while(at<tokens.Count && tokens[at].Type!=5)
                    {
                        int round=Number(),exp=Number();
                        if(exp<0 || !_experience.TryAdd(round,exp)) throw new InvalidDataException(path);
                    }
                    End("[/tournament clear reward exp]"); break;
                case "[result card]":
                    End("[reward item rate]");
                    while(at<tokens.Count && tokens[at].Type!=5)
                    {
                        int id=Number(),weight=Number(),count=Number();
                        if(id<=0 || weight<0 || count<=0) throw new InvalidDataException(path);
                        _items.Add((id,count,weight));
                    }
                    End("[/reward item rate]");
                    while(at<tokens.Count && tokens[at].Type!=5)
                    {
                        int round=Number(),gold=Number(),item=Number(),none=Number();
                        if(gold<0 || item<0 || none<0 || !_rates.TryAdd(round,(gold,item,checked(gold+item+none))))
                            throw new InvalidDataException(path);
                    }
                    End("[/result card]"); break;
            }
        }
    }

    internal TournamentSettlement Rewards(NativePvfResources settings,NativeTournamentRun run,int wins,bool victory)
    {
        var random=NativeLibcRandom.Shared;
        var kills=new NativeDungeonKillStatistics();
        foreach(var monster in run.Matches.Take(wins)) kills.Record(monster.Role,0);
        int basis=settings.Economy.GenerateClearGold(settings.ClearRewards,
            kills.GoldContext(run.Dungeon.BasisLevel,1,run.Difficulty,1),random).Single();
        int gold=checked((int)(basis*(double)_goldScale));
        TournamentPrize Draw(int row)
        {
            if(!_rates.TryGetValue(row,out var rate)) return new(-1,0);
            int roll=random.GetRandInt(checked(rate.Total+1));
            if(roll<=rate.Gold) return new(0,gold);
            if(roll<=rate.Gold+rate.Item && _items.Count>0)
            {
                int pick=random.GetRandInt(_items.Sum(r=>r.Weight))+1;
                foreach(var item in _items)
                {
                    pick-=item.Weight;
                    if(pick<=0) return new(item.Item,item.Count);
                }
            }
            return new(-1,0);
        }
        return new(settings.Archive.ContentHash,wins,_experience.GetValueOrDefault(wins),
            [[Draw(wins),Draw(wins)],victory ? [Draw(5),Draw(5)] : []],[-1,-1]);
    }
}
