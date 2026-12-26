using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record WarFieldMonster(ushort Uid,int Item,byte Group,byte Level)
{
    internal int Health { get; set; }=100;
    internal float KillScale { get; init; }
    internal float ResultScale { get; init; }
}
internal sealed record WarFieldWave(byte[] Packet,WarFieldMonster[] Monsters,ushort NextUid);

internal sealed class NativeWarField
{
    private readonly int[][] _groups, _probability, _monsterWeights;
    private readonly int[] _costs, _budgets, _positions;
    private readonly float[] _rates;
    private readonly int _baseInterval, _randomInterval;
    private readonly byte _maximum;
    private readonly int[] _experience;
    private readonly float _killBonus,_resultBonus;
    internal float FinishFactor {get;}
    internal int MonsterExperience(byte group)=>_experience[group];
    internal int Fatigue {get;}
    internal int BattleMilliseconds {get;}
    internal ushort PlayerKillPoints {get;}
    internal int Steps => _budgets.Length;

    internal NativeWarField(NativePvfArchive archive,NativeDungeonDefinition dungeon)
    {
        var tokens=archive.Tokens(dungeon.Resource);
        ScriptToken[] Section(string name)=>tokens.Skip(NativePvfSections.FindUnique(tokens,dungeon.Resource,name)+1)
            .TakeWhile(t=>t.Type!=5).ToArray();
        int[] Numbers(string tag)=>Section(tag).Select(t=>t.ScanInt(dungeon.Resource)).ToArray();
        int Value(string tag)=>Numbers(tag).Single();
        _groups=new[]{"[spawn common monster index]","[spawn common champion index]","[spawn super champion index]","[spawn boss index]"}
            .Select(Numbers).ToArray();
        _probability=Numbers("[monster type spawn prob]").Chunk(4).ToArray();
        _costs=Numbers("[monster type spawn cost]");
        _rates=Section("[monster type spawn interval rate]").Select(t=>t.ScanFloat(dungeon.Resource)).ToArray();
        _budgets=Numbers("[spawn step resource pool]");
        _maximum=checked((byte)Value("[max monster]"));
        _baseInterval=Value("[monster spawn base interval]");
        _randomInterval=Value("[monster spawn random interval]");
        Fatigue=Value("[fatigue]"); BattleMilliseconds=Value("[battle spawn time]");
        PlayerKillPoints=checked((ushort)Value("[player kc]"));
        float Scalar(string tag)=>Section(tag).Single().ScanFloat(dungeon.Resource);
        _killBonus=Scalar("[monster exp bonus per user decrease]");
        _resultBonus=Scalar("[result exp bonus per user decrease]");
        FinishFactor=Scalar("[kill count const]");
        _experience=new[]{"[common monster exp const]","[common champion exp const]","[super champion exp const]","[boss exp const]"}
            .Select(Value).ToArray();
        if(_probability.Length!=_budgets.Length || Steps!=Value("[spawn step max]") || Steps==0 ||
            _probability.Any(row=>row.Length!=4 || row.Any(n=>n<0) || row.Sum()==0) ||
            _budgets.Any(b=>b<0) || _costs.Length!=4 || _costs.Any(c=>c<=0) || _rates.Length!=4 ||
            _rates.Any(v=>v<0) || _baseInterval<0 || _randomInterval<0 || Fatigue<0 || BattleMilliseconds<1000)
            throw new InvalidDataException(dungeon.Resource);

        var monsters=NativeCharacterInitialData.Index(archive,"monster/monster.lst");
        _monsterWeights=_groups.Select(group=>group.Select(id=>{
            string path="monster/"+monsters[id];
            var mob=archive.Tokens(path);
            int at=NativePvfSections.FindUnique(mob,path,"[spawn prob]",false);
            return at<0 ? 0 : mob[at+1].ScanInt(path);
        }).ToArray()).ToArray();
        string mapPath="map/"+NativeCharacterInitialData.Index(archive,"map/map.lst")[Value("[warroom map index]")];
        var map=archive.Tokens(mapPath);
        int start=NativePvfSections.FindUnique(map,mapPath,"[monster spawn pos]")+1;
        int count=map[start++].ScanInt(mapPath);
        if(count is <1 or >256 || count>(map.Count-start)/3) throw new InvalidDataException(mapPath);
        _positions=Enumerable.Range(0,count).Select(i=>map[start+3*i+2].ScanInt(mapPath)).ToArray();
        if(_positions.Any(w=>w<0) || _positions.Sum()==0 ||
            _monsterWeights.Any(group=>group.Length is <1 or >256 || group.Any(w=>w<0) || group.Sum()==0))
            throw new InvalidDataException(dungeon.Resource+" 战场出生权重无效。");
    }

    internal WarFieldWave Spawn(int step,byte mode,int players,ushort firstUid)
    {
        var rng=NativeLibcRandom.Shared;
        int Pick(int[] weights)
        {
            int draw=rng.GetRandInt(weights.Sum());
            for(int i=0;i<weights.Length;i++) if((draw-=weights[i])<0) return i;
            throw new InvalidDataException("战场权重没有选中候选。");
        }
        int budget=Math.Max(10,checked(players*_budgets[step])/6);
        var monsters=new List<WarFieldMonster>(); using var body=new PacketWriter();
        while(budget>9)
        {
            byte group=checked((byte)Pick(_probability[step]));
            byte index=checked((byte)Pick(_monsterWeights[group]));
            ushort uid=checked((ushort)(firstUid+monsters.Count));
            byte level=checked((byte)(10*(mode+1)));
            byte position=checked((byte)Pick(_positions));
            int baseMs=checked(_baseInterval+rng.GetRandInt(_randomInterval));
            int scaled=checked((int)(baseMs*(double)_rates[group]));
            int interval=(int)(scaled/((players-1)*0.3+1));
            body.U16(uid);body.Byte(group);body.Byte(level);body.Byte(index);body.Byte(position);body.U16(unchecked((ushort)interval));
            monsters.Add(new(uid,_groups[group][index],group,level) {
                KillScale=1+_killBonus*(6-players), ResultScale=1+_resultBonus*(6-players)
            });
            budget-=_costs[group];
        }
        using var w=new PacketWriter();w.Byte(_maximum);w.U16(checked((ushort)monsters.Count));w.Bytes(body.ToArray());
        return new(w.ToArray(),monsters.ToArray(),checked((ushort)(firstUid+monsters.Count)));
    }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner,byte[]? Result,bool InventoryChanged)[] CreditWarExperience(NativePvfResources resources,ChannelDefinition channel,
        NativeDungeonDefinition dungeon,(LocalCharacter Role,int Basis,int Points)[] rows,bool settlement)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var results=new List<(LoadedCharacter,byte[]?,bool)>();
        var mail=new List<LocalCharacter>();
        foreach(var row in rows)
        {
            var role=row.Role;var template=resources.Templates[role.Job];
            var before=LoadCharacter(db,tx,role.AccountId,role.Id,template,resources.Archive);
            int avatar=0,creature=0,channelBonus=0,burning=0;
            if(settlement)
            {
                if(before.State.Items.Any(i=>i.Avatar!=null && i.Location=="equipment"))
                    avatar=Math.Max(1,(int)(row.Basis*0.02f));
                if(before.State.EquippedCreature!=null) creature=Math.Max(1,(int)(row.Basis*0.05f));
                channelBonus=(int)(row.Basis*channel.ClearExperienceRate(dungeon.Id));
                if(ClearRewardEvents.BurningFatigue) burning=checked((int)((long)row.Basis*resources.Fatigue.BurningBonus(before.State.UsedFatigue)/100));
            }
            int guildExperience = checked((int)((long)row.Basis * NativeSkillCatalog.For(resources.Archive).GuildExperienceRate(before.Character) / 100));
            var after=NativeExperience.Add(before,checked(row.Basis+avatar+creature+channelBonus+burning+guildExperience),template,resources.Archive);
            SaveDungeonCharacter(db,tx,after);
            if(PostLevelQuestMail(db,tx,before.Character.Level,after,resources.Archive,_clock.GetUtcNow())) mail.Add(role);
            byte[]? result=null;
            if(settlement)
            {
                using var w=new PacketWriter();w.Byte(unchecked((byte)(after.State.Sp-before.State.Sp)));
                w.Byte(unchecked((byte)(after.State.Sfp-before.State.Sfp)));w.I32(row.Points);w.I32(checked(row.Basis+burning));
                w.I32(avatar);w.I32(0);w.I32(channelBonus);w.I32(0);w.I32(creature); result=w.ToArray();
            }
            results.Add((after,result,after.State.Items!=before.State.Items));
        }
        tx.Commit(); foreach(var role in mail) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
        return results.ToArray();
    }
    internal void EnterWarBattle(NativePvfResources resources,IReadOnlyList<LocalCharacter> members,int fee,int fatigue)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        foreach(var member in members)
        {
            var role=LoadCharacter(db,tx,member.AccountId,member.Id,resources.Templates[member.Job],resources.Archive);
            role=role with {State=role.State with {Money=Math.Max(0,role.State.Money-fee)}};
            if(fatigue>0) ChargeRoomFatigue(db,tx,role,resources.Luck,resources.Fatigue,baseCost:fatigue);
            else SaveWorldDocument(db,tx,member.Id,role.State);
        }
        tx.Commit();
    }
}
