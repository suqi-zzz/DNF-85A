using Microsoft.Data.Sqlite;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner,byte Error,short? Slot) EnterTournament(LocalCharacter role,NativePvfResources settings,
        NativeDungeonDefinition dungeon,byte difficulty,bool gmMode=false)
    {
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:false);
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,settings.Templates[role.Job],settings.Archive);
        if (!HasLeftIntroduction(owner.State) || owner.State.PendingTournament!=null ||
            settings.WorldMaps.AtArea(settings.Towns,owner.State.Village,owner.State.Area)?.HasDungeon(dungeon.Id)!=true)
            return (owner,8,null);
        if (owner.Character.Level<dungeon.MinimumRequiredLevel) return (owner,14,null);
        if (difficulty>3 || (dungeon.FixedDifficulty is int fixedMode ? difficulty!=fixedMode :
            difficulty>(owner.State.DungeonPermissions?.GetValueOrDefault(dungeon.Id) ?? 0))) return (owner,19,null);
        if (!dungeon.NoFatigue && owner.State.Fatigue>=owner.State.MaximumFatigue) return (owner,22,null);
        bool chargeEntry = false;
        if (dungeon.Id == 122)
        {
            chargeEntry = NativeDungeonEntryCounts.For(settings.Archive).Remaining(owner.State,dungeon.Id) > 0;
            if (!chargeEntry && !gmMode) return (owner,245,null);
        }
        short? charged=null;
        if (dungeon.RequiredItem is { } required)
        {
            var ticket=NativeSoloDungeon.FindTicket(owner.State,settings.Archive,required.Id,required.Count);
            if(ticket==null) return (owner,17,null);
            if(required.Consume)
            {
                var items=owner.State.Items.ToList();
                if(ticket.Count==required.Count) items.Remove(ticket);
                else items[items.IndexOf(ticket)]=ticket with { Count=ticket.Count-required.Count };
                owner=owner with {State=owner.State with {Items=items.ToArray()}};
                charged=checked((short)ticket.Slot);
                SaveWorldAndItems(db,tx,role.Id,owner.State);
            }
        }
        if(!dungeon.NoFatigue) owner=ChargeRoomFatigue(db,tx,owner,settings.Luck,settings.Fatigue).Owner;
        if (chargeEntry)
        {
            var used = new Dictionary<int,int>(owner.State.UsedDungeonEntries);
            used[dungeon.Id] = checked(used.GetValueOrDefault(dungeon.Id) + 1);
            owner = owner with { State = owner.State with { UsedDungeonEntries = used } };
            SaveWorldDocument(db,tx,role.Id,owner.State);
        }
        tx.Commit();
        return (owner,0,charged);
    }

    internal (LoadedCharacter Owner,NativeHuntingExperience Award) TournamentRound(LocalCharacter role,
        NativePvfResources settings,NativeTournamentRun run,bool defeated,NativeLootLuck luck)
    {
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:false);
        var template=settings.Templates[role.Job];
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,template,settings.Archive);
        var beforeLevel=owner.Character.Level;
        var rules=run.Dungeon.Tournament!;
        bool final=!defeated && run.Round==run.Matches.Length-1;
        if(owner.State.PendingTournament!=null) throw new InvalidDataException("武斗大会结算已开始。");
        NativeHuntingExperience award=default;
        if(!defeated)
        {
            var monster=run.Opponent;
            owner=owner with {State=luck.Apply(0,owner.State)};
            award=settings.Economy.SoloMonsterExperience(run.Dungeon,run.Difficulty,monster,role.Level,MonsterRewards,
                WeekendFatigueEvent,guildRate:NativeSkillCatalog.For(settings.Archive).GuildExperienceRate(owner.Character),
                premiumRate:owner.Character.GrowthContract(settings.Archive,_clock.GetUtcNow().ToUnixTimeSeconds())?.ExperiencePercent ?? 0,
                advantageRate:owner.Character.AdvantageExperience);
            var quest=NativeQuestMonsterRewards.Apply(owner,settings,run.Dungeon.Id,run.Difficulty,monster,NativeItemFactory.Standalone,_clock.GetUtcNow().ToUnixTimeSeconds());
            owner=NativeExperience.Add(owner with {State=quest.State},award.Total,template,settings.Archive);
            if(!final && rules.RoundFatigue>0)
                owner=ChargeRoomFatigue(db,tx,owner,settings.Luck,settings.Fatigue,baseCost:rules.RoundFatigue).Owner;
        }
        if(final || defeated)
        {
            int wins=defeated ? run.Round : run.Round+1;
            var settlement=rules.Rewards(settings,run,wins,final);
            if(final)
            {
                var plan=NativeQuestClearRewards.Generate(owner,run.Dungeon.Id,run.Difficulty,settings.Archive,NativeItemFactory.Standalone);
                var granted=NativeQuestClearRewards.Apply(plan,owner,run.Dungeon.Id,run.Difficulty,settings.Archive);
                owner=owner with {State=granted.State};
                settlement=settlement with {QuestItems=granted.Receipts.Select(r=>r.CreatedItem with { Slot=r.DestinationSlot }).ToArray()};
            }
            owner=NativeExperience.Add(owner,settlement.Experience,template,settings.Archive);
            owner=owner with {State=owner.State with {PendingTournament=settlement}};
            _pvfHistory.Preserve(settings.Archive);
        }
        SaveDungeonCharacter(db,tx,owner);
        bool mail=PostLevelQuestMail(db,tx,beforeLevel,owner,settings.Archive,_clock.GetUtcNow());
        tx.Commit();
        if(mail) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
        return (owner,award);
    }

    internal (LoadedCharacter? Owner, TournamentSettlement? Selection, bool Paid, int[] Slots) PickTournamentCard(LocalCharacter role,
        NativePvfResources current,int group,int option,bool auto)
    {
        using var db=Open();
        using var tx=db.BeginTransaction(deferred:false);
        using var find=db.CreateCommand();
        find.Transaction=tx;
        find.CommandText="SELECT json_extract(document,'$.PendingTournament.Archive') FROM character_world_state WHERE character_id=$role";
        find.Parameters.AddWithValue("$role",role.Id);
        if(find.ExecuteScalar() is not string hash) return (null,null,false,[]);
        using var historical=hash==current.Archive.ContentHash ? null : OpenDungeonArchive(hash);
        var archive=historical ?? current.Archive;
        var template=historical==null ? current.Templates[role.Job] : CharacterTemplates.Load(archive)[role.Job];
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,template,archive);
        var pending=owner.State.PendingTournament!;
        var picks=pending.Picks.ToArray();
        if(auto)
        {
            for(int i=0;i<picks.Length;i++)
                if(picks[i]<0 && pending.Cards[i].Length>0) picks[i]=NativeLibcRandom.Shared.NextInt31()%pending.Cards[i].Length;
        }
        else
        {
            if((uint)group>=pending.Cards.Length || (uint)option>=pending.Cards[group].Length || picks[group]>=0)
                return (null,null,false,[]);
            picks[group]=option;
        }
        var selected=pending with {Picks=picks};
        var state=owner.State with {PendingTournament=selected};
        bool pay=Enumerable.Range(0,picks.Length).All(i=>pending.Cards[i].Length==0 || picks[i]>=0);
        bool mailed=false;
        var slots=new HashSet<int>();
        if(pay)
        {
            int maximum=NativeGoldLimits.Load(archive).AtLevel(owner.Character.Level);
            var items=NativeItemCatalog.For(archive);
            for(int i=0;i<picks.Length;i++)
            {
                if(picks[i]<0) continue;
                var card=pending.Cards[i][picks[i]];
                if(card.Item==0)
                {
                    state=state with {Money=state.Money+Math.Min(card.Count,Math.Max(0,maximum-state.Money))};
                    slots.Add(0);
                }
                else if(card.Item>0)
                {
                    var reward=NativeItemFactory.Standalone.CreateDefault(items.Get(card.Item),card.Count,0);
                    if(TryInsertPreparedItems(state,[reward],items,out var inserted))
                    {
                        state=inserted.State;
                        foreach(var grant in inserted.Changed) slots.Add(grant.Slot);
                        continue;
                    }
                    var title=NativeScriptStrings.For(archive).Lookup(4,"game_server_msg_250"u8,true);
                    var now=_clock.GetUtcNow();
                    InsertMail(db,tx,role.Id,0,NativeScriptStrings.ClientText(title.Span,20),CashShopMailText(archive),
                        0,reward with {Location="mail"},now.ToUnixTimeSeconds(),MailExpiration(now));
                    mailed=true;
                }
            }
            state=state with {PendingTournament=null};
        }
        ValidateWorldState(role,state);
        SaveWorldAndItems(db,tx,role.Id,state);
        tx.Commit();
        if(mailed) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
        return (owner with {State=state},selected,pay,slots.ToArray());
    }
}
