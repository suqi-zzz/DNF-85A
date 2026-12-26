namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Owner, List<WorldItem> QuestItems, int Points) AwardDeathTowerKill(LocalCharacter role,
        NativePvfResources resources, int dungeon, byte difficulty, TutorialMonster monster, int gain, int points,
        ChannelDefinition channel, CharacterManageInfo manage, DeathTowerFinish? finish)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var template = resources.Templates[role.Job];
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,template,resources.Archive);
        long now=_clock.GetUtcNow().ToUnixTimeSeconds();
        var quest = NativeQuestMonsterRewards.Apply(owner,resources,dungeon,difficulty,monster,NativeItemFactory.Standalone,now);
        if(points!=0 && LoadEventParameter(db,tx,39,now) is >0 and int percent)
            points=checked((int)((long)points*percent/100));
        var after = NativeExperience.Add(owner with { State = quest.State with
            { WinPoints = checked(quest.State.WinPoints + points) } },gain,template,resources.Archive);
        if (finish != null) after = PrepareDeathTowerSettlement(db,tx,after,resources,channel,manage,finish);
        SaveDungeonCharacter(db,tx,after);
        bool mail = PostLevelQuestMail(db,tx,owner.Character.Level,after,resources.Archive,_clock.GetUtcNow());
        tx.Commit();
        if (mail) QuestMailDelivered?.Invoke(role.AccountId,role.Id);
        return (after,quest.Updates,points);
    }
    internal (LoadedCharacter Owner, byte Error, short? Slot) EnterTower(LocalCharacter role,
        NativePvfResources resources, NativeDungeonDefinition dungeon)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: false);
            var owner = LoadCharacter(db, tx, role.AccountId, role.Id, resources.Templates[role.Job], resources.Archive);
            if (!HasLeftIntroduction(owner.State) || resources.WorldMaps.AtArea(resources.Towns, owner.State.Village,
                owner.State.Area)?.HasDungeon(dungeon.Id) != true) return (owner, 8, null);
            if (owner.Character.Level < dungeon.MinimumRequiredLevel) return (owner, 14, null);
            var items = owner.State.Items.ToList();
            short? chargedSlot = null;
            if (dungeon.RequiredItem is { } requirement)
            {
                var ticket = NativeSoloDungeon.FindTicket(owner.State, resources.Archive, requirement.Id, requirement.Count);
                if (ticket == null) return (owner, 17, null);
                if (requirement.Consume)
                {
                    if (ticket.Count == requirement.Count) items.Remove(ticket);
                    else items[items.IndexOf(ticket)] = ticket with { Count = ticket.Count - requirement.Count };
                    chargedSlot = checked((short)ticket.Slot);
                }
            }
            var updated = owner.State with { Items = items.ToArray(), InDeathTower = !dungeon.IsBossTower };
            ValidateWorldState(owner.Character, updated);
            SaveWorldAndItems(db, tx, role.Id, updated);
            tx.Commit();
            return (owner with { State = updated }, 0, chargedSlot);
        }
    }
    internal LoadedCharacter LeaveDeathTower(LocalCharacter role, NativePvfResources resources)
    {
        using var db = Open();
        using var tx = db.BeginTransaction(deferred:false);
        var owner = LoadCharacter(db,tx,role.AccountId,role.Id,resources.Templates[role.Job],resources.Archive);
        var state = owner.State.LeaveDeathTower();
        if (state != owner.State) SaveWorldAndItems(db,tx,role.Id,state);
        tx.Commit();
        return owner with { State = state };
    }
}
