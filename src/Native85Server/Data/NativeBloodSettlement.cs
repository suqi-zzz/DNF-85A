using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record BloodBest(int Round,int Milliseconds);
internal sealed record BloodSettlement(Guid Run,string Archive,DeathTowerReward Reward,byte[] Ranking,byte[] Items);

internal sealed class NativeBloodRewardRules
{
    private readonly int[] _probability,_points;
    private readonly float[] _exp,_entries;
    private readonly float _gold;
    private readonly Dictionary<int,(int Normal,int Rare)> _special=[];

    internal NativeBloodRewardRules(NativePvfArchive archive)
    {
        const string file="etc/bloodclearreward.etc";
        var tokens=archive.Tokens(file);
        ScriptToken[] Section(string name)=>tokens.Skip(1+NativePvfSections.FindUnique(tokens,file,name)).TakeWhile(t=>t.Type!=5).ToArray();
        int[] Ints(string tag)=>Section(tag).Select(t=>t.ScanInt(file)).ToArray();
        float[] Floats(string tag)=>Section(tag).Select(t=>t.ScanFloat(file)).ToArray();
        _probability=Ints("[reward item prob]"); _gold=Floats("[reward gold weight]").Single();
        _points=Ints("[ultimate difficulty point]"); _exp=Floats("[reward exp weight]"); _entries=Floats("[reward exp inout count weight]");
        if(_probability.Length!=3 || _points.Length!=2 || _entries.Length==0 || _exp.Length==0 ||
            _gold<0 || _probability.Concat(_points).Any(v=>v<0) || _entries.Concat(_exp).Any(v=>v<0))
            throw new InvalidDataException(file);
        foreach(var row in Ints("[ultimate reward prob]").Chunk(3))
            if(row.Length!=3 || row[1]<0 || row[2]<0 || !_special.TryAdd(row[0],(row[1],row[2])))
                throw new InvalidDataException(file);
    }

    internal int Score(byte group) => _points[group-1];

    internal DeathTowerReward Roll(NativePvfResources resources,LoadedCharacter owner,NativeBloodRun run,
        uint baseExperience,NativeClearRewardEvents events,ChannelDefinition channel,CharacterManageInfo manage,long now)
    {
        int rounds=run.FinishedRounds, maximum=run.Dungeon.BloodMaxRound;
        if(maximum<=0 || rounds>maximum || (uint)rounds>=_exp.Length) throw new InvalidDataException("祭坛奖励轮数超出 PVF 表。");
        // VM CDungeon+0x89e selects the reward branch; +0x89f selects the battle mode.
        bool ultimate=run.Dungeon.CirculationClass==2;
        int entries=owner.State.UsedDungeonEntries.Where(p=>resources.Dungeons.Index.ContainsKey(p.Key) &&
            resources.Dungeons.Get(p.Key).BloodDungeonType==1).Sum(p=>p.Value);
        float multiplier=ultimate ? 10 : _entries[Math.Min(entries,_entries.Length-1)];
        uint basis=checked((uint)(checked(baseExperience*(uint)rounds)*_exp[rounds]*multiplier));
        int scale=Math.Min(10,rounds),count=Math.Max(1,10*rounds/maximum);
        var result=DeathTowerReward.GeneratePrizes(resources,owner,run.Dungeon,count,checked(scale*_probability[0]),
            checked(scale*(_probability[0]+_probability[1])),_gold,basis,1000000,events,channel,manage,now);
        if(ultimate && run.Victory && _special.TryGetValue(run.Score,out var reward))
        {
            int roll=NativeLibcRandom.Shared.GetRandInt(100);
            int id=roll<=reward.Rare ? 1252 : roll<=reward.Normal+reward.Rare ? 1251 : -1;
            var items=NativeItemCatalog.For(resources.Archive);
            if(id>0 && items.Contains(id))
            {
                var item=NativeItemFactory.Standalone.CreateDefault(items.Get(id),1,0);
                result.Prizes[^1]=new(id,item.WireAddInfo,item);
            }
        }
        return result;
    }
}

internal sealed partial class LocalStore
{
    internal LoadedCharacter PrepareBloodResult(LocalCharacter role,NativePvfResources settings,ChannelDefinition channel,
        CharacterManageInfo manage,NativeBloodRun run)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        var loaded=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        if(loaded.State.PendingBlood is { } previous)
        {
            if(previous.Run==run.Id) return loaded;
            throw new InvalidDataException("上次祭坛奖励尚未入账。");
        }
        if(loaded.State.LastBloodPayout==run.Id)
            throw new InvalidOperationException("祭坛通关凭据已经兑付。");
        var rules=settings.BloodRewards;
        var reward=rules.Roll(settings,loaded,run,MonsterRewards.AtLevel(loaded.Character.Level),ClearRewardEvents,channel,manage,
            _clock.GetUtcNow().ToUnixTimeSeconds());
        var bests=new Dictionary<int,BloodBest>(loaded.State.BloodRecords);
        var attempt=new BloodBest(run.FinishedRounds,run.PlayTime);
        if(!bests.TryGetValue(run.Dungeon.Id,out var best) || best.Round<attempt.Round ||
            best.Round==attempt.Round && best.Milliseconds>attempt.Milliseconds)
            bests[run.Dungeon.Id]=best=attempt;
        using var ranking=new PacketWriter();ranking.I32(attempt.Milliseconds);ranking.I32(attempt.Round);
        ranking.I32(best.Milliseconds);ranking.I32(best.Round);ranking.I32(run.Dungeon.BloodMaxRound);ranking.I32(reward.Experience);
        using var items=new PacketWriter();items.Byte(checked((byte)attempt.Round));items.Byte(checked((byte)run.Dungeon.BloodMaxRound));
        items.Byte(checked((byte)reward.Prizes.Length));foreach(var item in reward.Prizes){items.I32(item.Id);items.I32(item.Amount);}
        items.Zeros(3);
        _pvfHistory.Preserve(settings.Archive);
        var receipt=new BloodSettlement(run.Id,settings.Archive.ContentHash,reward,ranking.ToArray(),items.ToArray());
        var state=loaded.State with {PendingBlood=receipt,BloodRecords=bests,LuckPoint=reward.LuckAfter};
        SaveWorldDocument(db,tx,role.Id,state);tx.Commit();
        return loaded with {State=state};
    }

    internal LoadedCharacter? PayBloodResult(LocalCharacter role,NativePvfResources current)
    {
        using var db=Open();using var tx=db.BeginTransaction(deferred:false);
        using var find=db.CreateCommand();find.Transaction=tx;
        find.CommandText="SELECT json_extract(document,'$.PendingBlood.Archive') FROM character_world_state WHERE character_id=$role";
        find.Parameters.AddWithValue("$role",role.Id);
        if(find.ExecuteScalar() is not string hash) return null;
        using var historical=hash==current.Archive.ContentHash ? null : OpenDungeonArchive(hash);
        var archive=historical??current.Archive;
        var template=historical==null ? current.Templates[role.Job] : CharacterTemplates.Load(archive)[role.Job];
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,template,archive);
        var pending=owner.State.PendingBlood ?? throw new InvalidDataException("祭坛结算凭据缺失。");
        var state=owner.State;
        var catalog=NativeItemCatalog.For(archive);
        int limit=NativeGoldLimits.Load(archive).AtLevel(owner.Character.Level);
        bool mail=false;
        foreach(var prize in pending.Reward.Prizes)
        {
            if(prize.Id==0) state=state with { Money=checked(state.Money+Math.Min(prize.Amount,Math.Max(0,limit-state.Money))) };
            else if(prize.Item!=null)
            {
                if(TryInsertPreparedItems(state,[prize.Item],catalog,out var inserted)) state=inserted.State;
                else if(prize.Id is 1251 or 1252)
                {
                    var strings=NativeScriptStrings.For(archive);
                    var sender=strings.Lookup(4,"game_server_msg_153"u8,true);
                    var message=strings.Lookup(4,"game_server_msg_154"u8,true);
                    var now=_clock.GetUtcNow();
                    InsertMail(db,tx,role.Id,0,sender[..Math.Min(20,sender.Length)].ToArray(),message[..Math.Min(255,message.Length)].ToArray(),
                        0,prize.Item with {Location="mail"},now.ToUnixTimeSeconds(),MailExpiration(now));
                    mail=true;
                }
            }
        }
        var after=NativeExperience.Add(owner with {State=state with {PendingBlood=null,LastBloodPayout=pending.Run}},pending.Reward.Experience,template,archive);
        SaveDungeonCharacter(db,tx,after);mail|=PostLevelQuestMail(db,tx,owner.Character.Level,after,archive,_clock.GetUtcNow());
        tx.Commit();if(mail) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
        return after;
    }
}
