using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record DeathTowerFinish(int Dungeon, int Stage, int Milliseconds, bool Cleared, Guid Run);
internal sealed record DeathTowerStanding(byte[] Name, byte Job, byte Growth, int Stage, int Milliseconds)
{
    internal bool Beats(DeathTowerStanding other) => Stage > other.Stage ||
        Stage == other.Stage && Milliseconds < other.Milliseconds;
    internal void Write(PacketWriter packet, int rank)
    {
        packet.Dstr(Name);
        packet.Byte(Job);
        packet.Byte(Growth);
        packet.Zeros(7 * 6); // The target ranking reader consumes eight name/job/growth tuples.
        packet.U16(checked((ushort)Stage));
        packet.I32(Milliseconds);
        packet.I32(rank);
    }
}
internal sealed record DeathTowerSettlement(Guid Run, string Archive, DeathTowerReward Reward, byte[] Ranking)
{
    public bool BossTower {get;init;}
}
internal sealed record TowerPayout(LoadedCharacter Owner,IReadOnlyList<(int Requested,int Credited)> CappedGold,bool CreatureInventoryChanged);

internal sealed partial class LocalStore
{
    private LoadedCharacter PrepareDeathTowerSettlement(SqliteConnection db, SqliteTransaction tx, LoadedCharacter owner,
        NativePvfResources settings, ChannelDefinition channel, CharacterManageInfo manage, DeathTowerFinish finish)
    {
        var dungeon = settings.Dungeons.Get(finish.Dungeon);
        if (owner.State.PendingDeathTower != null || !dungeon.IsBossTower && !owner.State.InDeathTower)
            throw new InvalidDataException("塔结算的角色状态无效。");
        var role = owner.Character;
        if(dungeon.IsBossTower)
        {
            var prizes=DeathTowerReward.Generate(settings,owner,dungeon,finish.Stage,0,MonsterRewards.AtLevel(role.Level),
                ClearRewardEvents,channel,manage,_clock.GetUtcNow().ToUnixTimeSeconds());
            _pvfHistory.Preserve(settings.Archive);
            return owner with {State=owner.State with {PendingDeathTower=new(finish.Run,settings.Archive.ContentHash,prizes,[]){BossTower=true},LuckPoint=prizes.LuckAfter}};
        }
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$dungeon",finish.Dungeon);
        cmd.Parameters.AddWithValue("$role",role.Id);
        cmd.CommandText = """
            SELECT character_id,name,job,growth,stage,elapsed FROM death_tower_best
            WHERE dungeon=$dungeon AND (character_id=$role OR character_id IN
                (SELECT character_id FROM death_tower_best WHERE dungeon=$dungeon ORDER BY stage DESC,elapsed,character_id LIMIT 5))
            ORDER BY stage DESC,elapsed,character_id
            """;
        var top = new List<DeathTowerStanding>();
        DeathTowerStanding? best = null;
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
            {
                var row = new DeathTowerStanding((byte[])reader[1],reader.GetByte(2),reader.GetByte(3),reader.GetInt32(4),reader.GetInt32(5));
                if (reader.GetInt32(0) == role.Id) best = row;
                if (top.Count < 5) top.Add(row);
            }
        }
        var attempt = new DeathTowerStanding(role.Name,role.Job,role.GrowType,finish.Stage,finish.Milliseconds);
        bool improved = best != null && attempt.Beats(best);
        int bonus = finish.Cleared && improved ? 1 : 0;
        if (finish.Cleared && top.Count != 0 && attempt.Beats(top[0])) bonus += 2;
        if (best == null || improved)
        {
            best = attempt;
            cmd.CommandText = """
                INSERT INTO death_tower_best(dungeon,character_id,name,job,growth,stage,elapsed) VALUES($dungeon,$role,$name,$job,$growth,$stage,$elapsed)
                ON CONFLICT(dungeon,character_id) DO UPDATE SET name=excluded.name,job=excluded.job,growth=excluded.growth,
                    stage=excluded.stage,elapsed=excluded.elapsed
                """;
            cmd.Parameters.AddWithValue("$name",role.Name); cmd.Parameters.AddWithValue("$job",role.Job);
            cmd.Parameters.AddWithValue("$growth",role.GrowType); cmd.Parameters.AddWithValue("$stage",finish.Stage);
            cmd.Parameters.AddWithValue("$elapsed",finish.Milliseconds); cmd.ExecuteNonQuery();
        }
        cmd.CommandText = "SELECT COUNT(*) FROM death_tower_best WHERE dungeon=$dungeon AND (stage>$s OR (stage=$s AND elapsed<$t))";
        var s = cmd.Parameters.AddWithValue("$s",attempt.Stage);
        var t = cmd.Parameters.AddWithValue("$t",attempt.Milliseconds);
        int rank = checked(1 + Convert.ToInt32(cmd.ExecuteScalar()));
        s.Value = best.Stage; t.Value = best.Milliseconds;
        int bestRank = checked(1 + Convert.ToInt32(cmd.ExecuteScalar()));
        using var w = new PacketWriter();
        w.I32(finish.Milliseconds); w.I32(finish.Stage); w.Byte((byte)(improved ? 1 : 0)); w.I32(rank); w.Byte(1);
        best.Write(w,bestRank);
        cmd.CommandText = "SELECT name,job,growth,stage,elapsed FROM death_tower_best WHERE dungeon=$dungeon ORDER BY stage DESC,elapsed,character_id LIMIT 5";
        using (var reader = cmd.ExecuteReader())
        {
            for (int i=1; i<=5; i++)
            {
                var entry = reader.Read()
                    ? new DeathTowerStanding((byte[])reader[0],reader.GetByte(1),reader.GetByte(2),reader.GetInt32(3),reader.GetInt32(4))
                    : new DeathTowerStanding([],0,0,0,0);
                entry.Write(w,i);
            }
        }
        var reward = DeathTowerReward.Generate(settings,owner,dungeon,finish.Stage,bonus,MonsterRewards.AtLevel(role.Level),
            ClearRewardEvents,channel,manage,_clock.GetUtcNow().ToUnixTimeSeconds());
        _pvfHistory.Preserve(settings.Archive);
        var pending = new DeathTowerSettlement(finish.Run,settings.Archive.ContentHash,reward,w.ToArray());
        return owner with { State = owner.State with { PendingDeathTower = pending, LuckPoint = reward.LuckAfter } };
    }

    internal LoadedCharacter RecordTowerDefeat(LocalCharacter role, NativePvfResources settings, ChannelDefinition channel,
        CharacterManageInfo manage, DeathTowerFinish finish)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        var after = PrepareDeathTowerSettlement(db,tx,owner,settings,channel,manage,finish);
        SaveWorldDocument(db,tx,role.Id,after.State);
        tx.Commit();
        return after;
    }

    internal TowerPayout? PayTower(LocalCharacter role, NativePvfResources current)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        // Read the bound version before normalizing the inventory against any updated resources.
        using var find = db.CreateCommand();
        find.Transaction = tx;
        find.CommandText = "SELECT json_extract(document,'$.PendingDeathTower.Archive') FROM character_world_state WHERE character_id=$role";
        find.Parameters.AddWithValue("$role",role.Id);
        if (find.ExecuteScalar() is not string hash) return null;
        using var historical = hash == current.Archive.ContentHash ? null : OpenDungeonArchive(hash);
        var archive = historical ?? current.Archive;
        var template = historical == null ? current.Templates[role.Job] : CharacterTemplates.Load(archive)[role.Job];
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,template,archive);
        var pending = owner.State.PendingDeathTower ?? throw new InvalidDataException("塔奖励凭据缺失。");
        // Boss tower inserts reward EXP before giving items, including gold at the new level's cap.
        var recipient=pending.BossTower ? NativeExperience.Add(owner,pending.Reward.Experience,template,archive) : owner;
        var state = recipient.State;
        var catalog = NativeItemCatalog.For(archive);
        var limit = NativeGoldLimits.Load(archive).AtLevel(recipient.Character.Level);
        var cappedGold=new List<(int,int)>();
        bool mailedPrize=false;
        bool creatureInventoryChanged=false;
        foreach (var prize in pending.Reward.Prizes)
        {
            if (prize.Id == 0)
            {
                int credited=Math.Min(prize.Amount,Math.Max(0,limit-state.Money));
                if(pending.BossTower && credited<prize.Amount) cappedGold.Add((prize.Amount,credited));
                state=state with { Money=state.Money+credited };
            }
            else if(prize.Item!=null && catalog.Get(prize.Id).IsCreatureArtifact)
            {
                if(InsertCreatureArtifact(state,prize.Item,out state)>=0)
                {
                    creatureInventoryChanged=true;
                    continue;
                }
            }
            else if (prize.Item != null && TryInsertPreparedItems(state,[prize.Item],catalog,out var inserted))
            {
                state = inserted.State;
                continue;
            }
            if(prize.Item!=null && (pending.BossTower || prize.Item.OverflowsStack(state,catalog)))
            {
                var strings=NativeScriptStrings.For(archive);
                var sender=strings.Lookup(4,"chn_game_server_msg_21"u8,false);
                var text=strings.Lookup(4,"chn_game_server_msg_22"u8,false);
                var now=_clock.GetUtcNow();
                InsertMail(db,tx,role.Id,0,NativeScriptStrings.ClientText(sender.Span,29),NativeScriptStrings.ClientText(text.Span,255),
                    0,prize.Item with {Location="mail",Slot=0},now.ToUnixTimeSeconds(),MailExpiration(now));
                mailedPrize=true;
            }
        }
        var after=recipient with {State=state with {PendingDeathTower=null}};
        if(!pending.BossTower) after=NativeExperience.Add(after,pending.Reward.Experience,template,archive);
        SaveDungeonCharacter(db,tx,after);
        bool mail = PostLevelQuestMail(db,tx,owner.Character.Level,after,archive,_clock.GetUtcNow());
        tx.Commit();
        if (mail || mailedPrize) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
        return new(after,cappedGold,creatureInventoryChanged);
    }
}
