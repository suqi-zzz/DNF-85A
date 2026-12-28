namespace Native85Server.Data;

internal sealed class NativeFairPvpEquipment
{
    private readonly Dictionary<(int Job,int Grade),List<(int Id,int Count)[]>> _packages=[];
    private readonly List<int> _thresholds=[];
    private readonly SortedDictionary<int,int> _seals=[];
    private readonly Dictionary<(int Grade,int Job,int Growth),(int Id,int Count)[]> _firstGifts=[];
    private readonly SortedSet<int> _giftGrades=[];
    internal byte BonusCount {get;}

    internal NativeFairPvpEquipment(NativePvfArchive archive)
    {
        const string parameters="etc/serverparameter.etc", path="etc/fairpvpequipment.etc";
        var config=archive.Tokens(parameters);
        int first=NativePvfSections.FindUnique(config,parameters,"[pvp item give]")+1;
        int end=NativePvfSections.FindUnique(config,parameters,"[/pvp item give]");
        for(int i=first;i<end;i++)
        {
            int grade=config[i].ScanInt(parameters);
            if(grade is <0 or >byte.MaxValue || _thresholds.Count>0 && grade<=_thresholds[^1])
                throw new InvalidDataException($"{parameters} [pvp item give] 段位未递增 {grade}");
            _thresholds.Add(grade);
        }
        if(_thresholds.Count==0) throw new InvalidDataException(parameters+" 缺少公平场装备领取段位");
        var tokens=archive.Tokens(path);
        var catalog=NativeItemCatalog.For(archive);
        int cursor=NativePvfSections.FindUnique(config,parameters,"[training seal bonus count]")+1;
        int Read()=>cursor<config.Count ? config[cursor++].ScanInt(parameters) :
            throw new InvalidDataException($"{parameters} 公平场参数在 {cursor} 截断");
        BonusCount=checked((byte)Read());
        cursor=NativePvfSections.FindUnique(config,parameters,"[training seal give]")+1;
        end=NativePvfSections.FindUnique(config,parameters,"[/training seal give]");
        while(cursor<end)
        {
            int grade=Read(),count=Read();
            if(grade<0 || count<0 || count>catalog.Get(3312).StackLimit || !_seals.TryAdd(grade,count))
                throw new InvalidDataException($"{parameters} 印章初始值错误 {grade}/{count}");
        }
        cursor=NativePvfSections.FindUnique(config,parameters,"[training first give]")+1;
        end=NativePvfSections.FindUnique(config,parameters,"[/training first give]");
        while(cursor<end)
        {
            int grade=Read(),job=Read(),growth=Read(),length=Read();
            if(grade is <0 or >255 || job is <0 or >=NativeJobIds.Count || growth is <0 or >15 ||
                length<0 || length>(end-cursor)/2)
                throw new InvalidDataException($"{parameters} 首登奖励行错误 {grade}/{job}/{growth}/{length}");
            var gifts=new (int Id,int Count)[length];
            for(int i=0;i<length;i++)
            {
                int id=Read(),count=Read();
                var item=catalog.Get(id);
                if(count<=0 || count>item.StackLimit || item.InventoryCategory is 5 or 6 or 7 or 8)
                    throw new InvalidDataException($"{parameters} 首登奖励错误 {id} x {count}");
                gifts[i]=(id,count);
            }
            if(!_firstGifts.TryAdd((grade,job,growth),gifts))
                throw new InvalidDataException($"{parameters} 首登奖励重复 {grade}/{job}/{growth}");
            _giftGrades.Add(grade);
        }
        int at=0;
        bool Tag(string name)=>at<tokens.Count && tokens[at].Type==5 && tokens[at].Text==name;
        void Take(string name)
        {
            if(!Tag(name)) throw new InvalidDataException($"{path} 第 {at} 项应为 {name}");
            at++;
        }
        int Number()=>at<tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path+" 缺少整数");
        Take("[fair pvp package]");
        while(Tag("[group]"))
        {
            at++;
            if(at>=tokens.Count || tokens[at++] is not {Type:7,Text:{ } tag}) throw new InvalidDataException(path+" 缺少职业");
            int job=NativeJobIds.FromTag(tag),grade=Number();
            var groups=new List<(int Id,int Count)[]>();
            if(job==NativeJobIds.AllTag || grade is <0 or >byte.MaxValue || !_packages.TryAdd((job,grade),groups))
                throw new InvalidDataException($"{path} 职业或段位无效或重复 {job}/{grade}");
            while(Tag("[package selection]"))
            {
                at++;
                var choices=new List<(int,int)>();
                while(!Tag("[/package selection]"))
                {
                    int id=Number(),count=Number();
                    var item=catalog.Get(id);
                    if(count<=0 || count>(item.Stackable ? item.StackLimit : 1) || item.InventoryCategory is 5 or 6 or 7 or 8)
                        throw new InvalidDataException($"{path} 无效的普通背包奖励 {id} x {count}");
                    choices.Add((id,count));
                }
                at++;
                if(choices.Count is 0 or >256) throw new InvalidDataException($"{path} 选项数 {choices.Count}");
                groups.Add(choices.ToArray());
            }
            if(groups.Count is 0 or >255) throw new InvalidDataException($"{path} 套餐组数 {groups.Count}");
            Take("[/group]");
        }
        Take("[/fair pvp package]");
        if(at!=tokens.Count || _packages.Count==0) throw new InvalidDataException($"{path} 套餐为空或存在多余数据，偏移 {at}");
    }

    internal bool Due(LoadedCharacter owner)=>_thresholds.Any(g=>g>=owner.State.FairEquipmentGiven && g<=owner.Character.PvpRecord.Grade);

    internal IEnumerable<(int Id,int Count)> FirstGifts(LocalCharacter role)
    {
        int grade=role.PvpRecord.Grade;
        // GetTraningSealGive uses an exact grade or the last row. GetTraningFirstGive uses the next ceiling.
        if(_seals.Count!=0)
        {
            int count=_seals.TryGetValue(grade,out var exact) ? exact : _seals.Last().Value;
            if(count>0) yield return (3312,count);
        }
        int bracket=_giftGrades.FirstOrDefault(g=>g>=grade,_giftGrades.Max);
        if(_firstGifts.TryGetValue((bracket,role.Job,role.FirstGrowType),out var gifts))
            foreach(var gift in gifts) yield return gift;
    }

    // Dispatcher_SelectItem walks down from the actual grade, independently of the claim thresholds.
    internal List<(int Id,int Count)[]>? Package(LocalCharacter role)
    {
        for(int grade=role.PvpRecord.Grade;grade>=0;grade--)
            if(_packages.TryGetValue((role.Job,grade),out var groups)) return groups;
        return null;
    }
}

internal sealed partial class LocalStore
{
    internal (byte Error,LoadedCharacter? Owner,int[] Slots) SelectFairEquipment(LocalCharacter role,
        NativePvfResources settings,byte[] choices)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        var rules=settings.PvpChannels.FairEquipment;
        if(owner.Character.PvpRecord.Grade!=role.PvpRecord.Grade || !rules.Due(owner)) return (7,null,[]);
        var groups=rules.Package(owner.Character);
        if(groups==null || choices.Length!=groups.Count || choices.Where((pick,i)=>pick>=groups[i].Length).Any())
            return (17,null,[]);
        var rewards=choices.Select((choice,i)=>groups[i][choice]);
        var (state,slots,mailed)=GrantFairItems(db,tx,owner,settings.Archive,rewards);
        state=state with {FairEquipmentGiven=owner.Character.PvpRecord.Grade+1};
        ValidateWorldState(owner.Character,state);SaveWorldAndItems(db,tx,role.Id,state);tx.Commit();
        if(mailed) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
        return (0,owner with {State=state},slots);
    }

    private (WorldState State,int[] Slots,bool Mailed) GrantFairItems(Microsoft.Data.Sqlite.SqliteConnection db,
        Microsoft.Data.Sqlite.SqliteTransaction tx,LoadedCharacter owner,NativePvfArchive archive,
        IEnumerable<(int Id,int Count)> rewards)
    {
        var state=owner.State;
        var catalog=NativeItemCatalog.For(archive);
        var slots=new HashSet<int>();
        bool mailed=false;
        foreach(var (id,count) in rewards)
        {
            var reward=NativeItemFactory.Standalone.CreateDefault(catalog.Get(id),count,0);
            if(TryInsertPreparedItems(state,[reward],catalog,out var result))
            {
                state=result.State;slots.Add(result.Changed.Single().Slot);
            }
            else
            {
                var now=_clock.GetUtcNow();
                var strings=NativeScriptStrings.For(archive);
                InsertMail(db,tx,owner.Character.Id,0,NativeScriptStrings.ClientText(strings.Lookup(4,"game_server_msg_171"u8,true).Span,20),
                    NativeScriptStrings.ClientText(strings.Lookup(4,"game_server_msg_172"u8,true).Span,255),
                    0,reward with {Location="mail",Slot=0},now.ToUnixTimeSeconds(),MailExpiration(now));
                mailed=true;
            }
        }
        return (state,slots.ToArray(),mailed);
    }
}
