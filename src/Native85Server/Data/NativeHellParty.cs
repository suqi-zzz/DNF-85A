using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record HellDifficulty(byte Specific,byte GroupValue,byte RandomWeight,byte ActiveWeight,byte Event);
internal sealed record HellGroup(byte Difficulty,(int Id,byte Kind)[] Monsters);
internal sealed class NativeHellParty
{
    private readonly Dictionary<int,HellGroup> _groups=[];
    private readonly List<HellDifficulty> _levels=[];
    internal int InitialGauge {get;}
    private readonly int _maximumGauge, _minimumGauge, _clearGain, _threshold;
    private readonly float _spendRate, _ancientRate;
    private readonly float[] _levelRates, _difficultyRates, _memberRates;
    internal NativeHellParty(NativePvfArchive archive)
    {
        const string path="etc/hellparty.etc";
        var tokens=archive.Tokens(path);
        int Scalar(string tag)=>tokens[NativePvfSections.FindUnique(tokens,path,tag)+1].ScanInt(path);
        float[] Rates(string tag,int count)
        {
            int first=NativePvfSections.FindUnique(tokens,path,tag)+1;
            var values=tokens.Skip(first).TakeWhile(t=>t.Type!=5).Select(t=>t.ScanFloat(path)/10000f).ToArray();
            if(values.Length!=count || values.Any(v=>!float.IsFinite(v))) throw new InvalidDataException(path+" "+tag);
            return values;
        }
        InitialGauge=Scalar("[base value]"); _maximumGauge=Scalar("[max base value]");
        _minimumGauge=Scalar("[min base value]"); _clearGain=Scalar("[base rising value]");
        _threshold=Scalar("[guide line value]");
        _spendRate=Rates("[sub base rates]",1)[0]; _ancientRate=Rates("[ancient dungeon add rate]",1)[0];
        _levelRates=Rates("[level difference rates]",3); _difficultyRates=Rates("[difficulty rates]",5);
        _memberRates=Rates("[party rates]",4);
        if(_maximumGauge<=0) throw new InvalidDataException(path+" [max base value]");
        int at=NativePvfSections.FindUnique(tokens,path,"[difficulty]")+1;
        int Number()=>at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        byte Byte()=>checked((byte)Number());
        int levels=Number();
        if(levels is <1 or >5) throw new InvalidDataException(path);
        for(int i=0;i<levels;i++)
        {
            if(tokens[at++].Text!=((char)('A'+i)).ToString()) throw new InvalidDataException(path);
            _levels.Add(new(Byte(),Byte(),Byte(),Byte(),Byte()));
        }
        at=NativePvfSections.FindUnique(tokens,path,"[hellparty monster group]")+1;
        int group=0;
        while(at<tokens.Count && tokens[at].Text!="[/hellparty monster group]")
        {
            string? tag=tokens[at++].Text;
            if(tag=="[group index]") {group=Number();continue;}
            if(tag!="[group]" || tokens[at++].Text is not {Length:1} name) throw new InvalidDataException(path);
            int diff=name[0]-'A'+1;
            var mobs=new List<(int,byte)>();
            while(at<tokens.Count && tokens[at].Type!=5) {int id=Number();mobs.Add((id,Number()==0 ? (byte)0 : (byte)5));}
            if(at==tokens.Count || tokens[at++].Text!="[/group]" || diff<1 || diff>_levels.Count ||
                mobs.Count is <1 or >16 || !_groups.TryAdd(group,new((byte)diff,mobs.ToArray()))) throw new InvalidDataException(path);
        }
    }

    internal int Percentage(float value)=>checked((int)(100.0*value/_maximumGauge));
    internal float AfterEntry(float value)=>Math.Max(_minimumGauge,value*_spendRate);
    internal float AfterClear(float value,int levelGap,int members,byte difficulty,bool ancient)
    {
        if(members==1) return InitialGauge;
        int band=levelGap<=10 ? 0 : levelGap<=19 ? 1 : 2;
        float next=value+_clearGain*_levelRates[band]*(_difficultyRates[difficulty]+1+(ancient?_ancientRate:0)+_memberRates[members-1]);
        return (int)next>_maximumGauge ? _maximumGauge : next;
    }
    internal bool RandomEncounter(float gauge, NativeDungeonDefinition dungeon,NativeWorldMapDefinition? world,IReadOnlyList<LoadedCharacter> members)
    {
        if(members.Count<2 || !dungeon.HellEnabled || world?.HellEnabled!=true || (int)gauge<_threshold) return false;
        int highest=Math.Max(1,members.Max(m=>(int)m.State.Fatigue)),lowest=Math.Min(200,members.Min(m=>(int)m.State.Fatigue));
        return highest-dungeon.BasisLevel<=5 && highest-lowest<=8 && (int)gauge>=NativeLibcRandom.Shared.GetRandInt(100);
    }

    internal byte ActiveDifficulty(bool random=false, (int A, int B)? quickWeights=null)
    {
        int draw=NativeLibcRandom.Shared.GetRandInt(100);
        int total=0;
        for (int i = 0; i < _levels.Count; i++)
        {
            int weight = random ? _levels[i].RandomWeight : _levels[i].ActiveWeight;
            if (random && quickWeights is { } weights && i < 2)
                weight = i == 0 ? weights.A : weights.B;
            total += unchecked((sbyte)weight);
            if (total >= draw) return (byte)(i + 1);
        }
        throw new InvalidDataException("当前深渊难度表未覆盖本次抽取。");
    }
    internal byte Event(byte difficulty)=>_levels[difficulty-1].Event;

    internal TutorialScene? WithGmGroup(TutorialScene scene,int groupId,NativePvfArchive archive)
    {
        if(scene.SealCell is not { } seal || !_groups.TryGetValue(groupId,out var group)) return null;
        int map=scene.Maps[seal].Single();
        var rows=scene.Monsters[map];
        var first=Array.Find(rows,mob=>mob.HellGroupOrder!=0);
        if(first==null) return null;
        var actors=rows.Where(mob=>mob.HellGroupOrder==0).ToList();
        if(actors.Count+group.Monsters.Length>byte.MaxValue) return null;
        var resources=scene.MonsterResources.ToDictionary();
        var index=NativeCharacterInitialData.Index(archive,"monster/monster.lst");
        foreach(var (id,kind) in group.Monsters)
        {
            if(kind==5) _=NativeMapAiCharacters.For(archive).Level(id);
            else if(!resources.ContainsKey(id))
            {
                if(!index.TryGetValue(id,out string? path)) throw new InvalidDataException($"深渊组合 {groupId} 缺少怪物 {id}。");
                _=archive.Tokens("monster/"+path);
                resources.Add(id,"monster/"+path);
            }
            actors.Add(new(id,first.Level,kind,100,actors.Count,_levels[group.Difficulty-1].Specific,1)
                {HellGroupOrder=first.HellGroupOrder,HellGroupIndex=checked((ushort)groupId),HellDifficulty=group.Difficulty});
        }
        var maps=scene.Monsters.ToDictionary();
        maps[map]=actors.ToArray();
        return scene with {Monsters=maps,MonsterResources=resources,HellDifficulty=group.Difficulty,HellEvent=Event(group.Difficulty)};
    }

    internal List<TutorialMonster> LoadGroups(IReadOnlyList<ScriptToken> tokens,ref int at,string path,byte difficulty,int level,int firstOrder)
    {
        var groups=new SortedDictionary<int,List<(int Id,int Weight)>>();
        while(at<tokens.Count && tokens[at].Type is 2 or 3 or 4)
        {
            if(at+2>=tokens.Count) throw new InvalidDataException(path);
            int group=tokens[at++].ScanInt(path),weight=tokens[at++].ScanInt(path),order=tokens[at++].ScanInt(path);
            if(!_groups.TryGetValue(group,out var def) || weight<0 || order is <1 or >9) throw new InvalidDataException(path);
            if(def.Difficulty!=difficulty) continue;
            if(!groups.TryGetValue(order,out var list)) groups.Add(order,list=[]);
            list.Add((group,weight));
        }
        if(at>=tokens.Count || tokens[at++].Text!="[/hellparty]") throw new InvalidDataException(path);
        var result=new List<TutorialMonster>();
        foreach(var (order,candidates) in groups)
        {
            int total=candidates.Sum(c=>c.Weight);
            if(total<=0) throw new InvalidDataException(path);
            int draw=NativeLibcRandom.Shared.GetRandInt(total),sum=0;
            var chosen=candidates.First(c=>(sum+=c.Weight)>=draw);
            foreach(var monster in _groups[chosen.Id].Monsters)
                result.Add(new(monster.Id,checked((byte)level),monster.Kind,100,firstOrder+result.Count,_levels[difficulty-1].Specific,1)
                    {HellGroupOrder=(ushort)order,HellGroupIndex=checked((ushort)chosen.Id),HellDifficulty=difficulty});
        }
        return result;
    }

    internal static List<(WorldItem Item,int Count)>? EntryItems(NativePvfArchive archive,LoadedCharacter owner,NativeDungeonDefinition dungeon)
    {
        var world=NativeWorldMapCatalog.For(archive).AtArea(NativeTownCatalog.For(archive),owner.State.Village,owner.State.Area);
        if(world?.HellEnabled!=true || !dungeon.HellEnabled || world.HellQuests.Any(q=>(uint)q>=owner.State.ClearedQuests.Length ||
            owner.State.ClearedQuests[q]!=1)) return null;
        foreach(var (id,count) in world.FreePassItems)
        {
            var item=NativeSoloDungeon.FindTicket(owner.State,archive,id,count);
            if(item!=null) return [(item,count)];
        }
        if(dungeon.MinimumRequiredLevel<=44) return null;
        int need=(40*dungeon.MinimumRequiredLevel-1800)/100+10;
        var costs=new List<(WorldItem,int)>();
        foreach(int id in world.ItemConditions)
        {
            var item=NativeSoloDungeon.FindTicket(owner.State,archive,id,need);
            if(item==null) return null;
            costs.Add((item,need));
        }
        return costs;
    }
}
