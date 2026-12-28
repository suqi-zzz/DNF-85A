using Native85Server.Runtime;

namespace Native85Server.Data;

internal static class NativeSoloDungeon
{
    // DGN sections consumed by the ordinary coordinate-maze runtime, or used only for presentation.
    // An unimplemented game mode must keep its own admission rules.
    private static readonly HashSet<string> SupportedSections = new(StringComparer.Ordinal)
    {
        "[background pos]", "[entering title]", "[cutscene image]", "[minimap image]", "[worldmap pattern info]", "[worldmap info]",
        "[name]", "[explain]", "[minimum required level]", "[basis level]", "[experience increasing point]",
        "[champion]", "[pathgate object]", "[maze info]", "[size]", "[greed]", "[start map]", "[boss map]",
        "[map specification]", "[boss map specification]", "[designate dungeon difficulty]", "[difficulty]",
        "[special passive object item]", "[event monster random map]", "[no fatigue]", "[limit party count]",
        "[move map even enemy]", "[item]", "[dungeon drop]", "[object drop]", "[quest connection]", "[required item]",
        "[clear condition]", "[coin limit]", "[party member coin limit]", "[coin info]", "[event monster]",
        "[boss room entrance condition]", "[escape hell]", "[dungeon object drop]", "[recommended level]", "[prohibit practice]",
        "[quest npc dungeon]"
    };

    // SelectDungeon only rolls random Hell Party for multiple members. In ordinary
    // solo play get_candidator_map therefore never selects the seal-door room.
    private static readonly HashSet<string> OrdinarySections = new(SupportedSections, StringComparer.Ordinal)
    {
        "[hell dungeon]", "[hit count]", "[seal door appear rate]", "[seal door map index]", "[seal door pos]",
        "[randomized object creation]", "[named monster map pos]", "[realdungeon checkup]", "[dummy appear count]"
    };
    private static readonly HashSet<string> DimensionSections = new(SupportedSections,StringComparer.Ordinal)
    {
        "[dimension dungeon]", "[necessary party]", "[evil]", "[evil high level]", "[evil rate]",
        "[monster difficulty bonus]", "[monsterapc diff table]"
    };
    private static readonly HashSet<string> AncientSections = new(OrdinarySections,StringComparer.Ordinal)
    {
        "[ancient dungeon]", "[monsterapc diff table]", "[risk dungeon]", "[layered map specification]", "[schedule]"
    };
    private static readonly HashSet<string> TreeSections = new(OrdinarySections,StringComparer.Ordinal)
    {
        "[SAO dungeon]", "[gold card use]", "[rank type]", "[revision table]", "[layered map specification]"
    };
    private static readonly HashSet<string> EventSections = new(OrdinarySections,StringComparer.Ordinal)
    {
        "[event dungeon]", "[clear reward item]", "[schedule]"
    };

    internal static byte CheckEntry(NativePvfArchive archive, LoadedCharacter owner, NativeDungeonDefinition dungeon,
        byte difficulty, int members=1,bool practice=false,bool checkHistory=true)
    {
        var map = NativeWorldMapCatalog.For(archive).AtArea(NativeTownCatalog.For(archive), owner.State.Village, owner.State.Area);
        if (map == null || !map.HasDungeon(dungeon.Id)) return 8;
        if(practice && (members!=1 || dungeon.ProhibitPractice || dungeon.EventDungeon ||
            dungeon.GoldenCommerce || dungeon.DeclaredTags.Contains("[dimension dungeon]"))) return 19;
        if (!practice && !dungeon.NoFatigue && owner.State.Fatigue >= owner.State.MaximumFatigue) return 22;
        bool dimension=dungeon.DeclaredTags.Contains("[dimension dungeon]");
        if (dimension && members<dungeon.MinimumDimensionMembers) return 171;
        if (owner.Character.Level < dungeon.MinimumRequiredLevel) return dimension ? (byte)172 : (byte)14;
        if (dimension && NativeDungeonEntryCounts.For(archive).Remaining(owner.State,dungeon.Id)==0) return 173;
        if (difficulty > 3 || (dungeon.FixedDifficulty is int fixedDifficulty
            ? difficulty != fixedDifficulty : checkHistory && difficulty > (owner.State.DungeonPermissions?.GetValueOrDefault(dungeon.Id) ?? 0))) return 19;
        if (dungeon.GoldenCommerce)
        {
            if (!NativeGoldenCommerce.For(archive).Routes.TryGetValue(dungeon.Id,out var route) || dungeon.EscortCart == null)
                throw new InvalidDataException($"护送副本 {dungeon.Id} 缺少路线或护送车。");
            if (owner.Character.Level < route.Minimum || owner.Character.Level > route.Maximum) return 14;
            if (NativeDungeonEntryCounts.For(archive).Remaining(owner.State,dungeon.Id)==0) return 245;
        }
        else if(dungeon.Id==NativeTimeSpiral.DungeonId && dungeon.DeclaredTags.Contains("[time spiral]"))
        {
            if(members!=1) return 243;
            if(dungeon.EventMonsterRandomMap || dungeon.DeclaredTags.Any(tag=>tag!="[time spiral]" && !OrdinarySections.Contains(tag)))
                throw new InvalidDataException($"螺旋地下城 {dungeon.Id} 包含未支持的模式。");
        }
        else if (dungeon.SouthernDale)
        {
            const string file="etc/power.etc";
            var power=archive.Tokens(file);
            int at=NativePvfSections.FindUnique(power,file,"[required user powerwar point 4 dungeon]")+1;
            int minimum=at<power.Count ? power[at].ScanInt(file) : -1;
            if(minimum is <0 or >9999) throw new InvalidDataException(file+" 南部溪谷入场点数无效。");
            if(owner.State.UserWarPoints<minimum) return 19;
            if(dungeon.DeclaredTags.Any(tag=>!EventSections.Contains(tag) && tag is not ("[dungeon type]" or "[powerwar dungeon]" or "[revision table]" or "[gold card use]")))
                throw new InvalidDataException("南部溪谷包含未接入的副本配置。");
        }
        else if(dungeon.EventDungeon)
        {
            if(dungeon.EventMonsterRandomMap || !dungeon.DeclaredTags.IsSubsetOf(EventSections))
                throw new InvalidDataException($"活动地下城 {dungeon.Id} 未支持配置 {string.Join(",",dungeon.DeclaredTags.Except(EventSections))}");
        }
        else if(dungeon.DeclaredTags.Contains("[SAO dungeon]"))
        {
            if(dungeon.EventMonsterRandomMap || !dungeon.DeclaredTags.IsSubsetOf(TreeSections))
                throw new InvalidDataException($"世界树地下城 {dungeon.Id} 未支持配置 {string.Join(",",dungeon.DeclaredTags.Except(TreeSections))}");
        }
        else if (dungeon.DeclaredTags.Contains("[ancient dungeon]"))
        {
            if (dungeon.EventMonsterRandomMap || !dungeon.DeclaredTags.IsSubsetOf(AncientSections))
                throw new InvalidDataException($"远古地下城 {dungeon.Id} 未支持配置 {string.Join(",",dungeon.DeclaredTags.Except(AncientSections))}");
        }
        else if (dungeon.EventMonsterRandomMap ||
            !dungeon.DeclaredTags.IsSubsetOf(dimension ? DimensionSections : OrdinarySections))
            throw new InvalidDataException($"普通地下城 {dungeon.Id} 使用尚未接通的模式或场景配置。");
        if (!practice && dungeon.RequiredItem is { Consume: true } ticket && FindTicket(owner.State, archive, ticket.Id, ticket.Count) == null)
            return 17;
        return 0;
    }

    internal static WorldItem? FindTicket(WorldState state, NativePvfArchive archive, int id, int count)
    {
        var definition = NativeItemCatalog.For(archive).Get(id);
        // The ordinary start hook deletes a single main-inventory stack.
        if (!definition.Stackable || definition.InventoryCategory is 5 or 6 or 7 or 8)
            throw new InvalidDataException($"普通副本门票 {id} 需要专用物品处理。");
        var slots = Enumerable.Range(3, 6).Concat(definition.StorageSlots(state.InventoryCapacity));
        foreach (int slot in slots)
        {
            var item = state.Items.SingleOrDefault(row => row.Location == "main" && row.Slot == slot && row.ItemId == id);
            if (item != null) return item.Stackable && item.Count >= count ? item : null;
        }
        return null;
    }

    internal static TutorialScene Load(NativePvfResources resources, LoadedCharacter owner, NativeDungeonDefinition dungeon,
        byte difficulty, bool eventMonstersEnabled = false, IReadOnlyList<LoadedCharacter>? members = null,bool hell=false,bool randomHell=false,
        bool quickMatched=false)
    {
        var candidates = dungeon.MazeCandidates(members ?? [owner], difficulty, resources.Quests,hell || randomHell);
        if (candidates.Count == 0) throw new InvalidDataException($"地下城 {dungeon.Id} 没有可选单人迷宫。");
        var random = NativeLibcRandom.Shared;
        var maze = candidates.Count == 1 ? candidates[0] : candidates[random.NextInt31() % candidates.Count];
        maze.RequireCoordinateLayout();
        int startDraw = random.NextInt31();
        int bossDraw = random.NextInt31();
        int? dimensionLevel=dungeon.DeclaredTags.Contains("[dimension dungeon]") ?
            members==null ? owner.Character.Level : members.Sum(m=>(int)m.Character.Level)/members.Count : null;
        var quickWeights = quickMatched && randomHell && members is { Count: >= 2 }
            ? resources.QuickParties.RandomHellWeights(dungeon.Id, members.Count, members.Sum(m => (int)m.Character.Level) / members.Count)
            : null;
        var scene=NativeDungeonSceneLoader.Load(resources.Archive, owner.Character.Job, dungeon, maze,
            maze.Starts[startDraw % maze.Starts.Count], maze.Bosses[bossDraw % maze.Bosses.Count],
            resources.Maps, eventMonstersEnabled,dimensionLevel,members?.Count??1,hell || randomHell ? resources.HellParty : null,randomHell,quickWeights,
            dungeon.Id==NativeTimeSpiral.DungeonId ? resources.TimeSpiral : null) with
            {
                OrdinaryDungeon=true,Difficulty=difficulty,
                ChampionBreak=resources.ChampionBreak.Enabled(dungeon.Id) ? resources.ChampionBreak : null
            };
        if(scene.ChampionBreak is {} rules)
            foreach(var member in members ?? [owner])
                if(member.State.PendingChampionBuff>0)
                    scene.ChampionBuffs.Add(member.Character.Id,rules.Buff(member.State.PendingChampionBuff));
        return scene;
    }

    internal static IReadOnlyDictionary<(int, int), NativeDungeonEventMonster> AssignEventMonsters(
        NativeDungeonDefinition dungeon, NativeDungeonMaze maze, NativeLibcRandom random)
    {
        var result = new Dictionary<(int, int), NativeDungeonEventMonster>();
        if (dungeon.EventMonsterAttempts == 0) return result;
        var cells = maze.Grids.Where(cell => cell.Value != 0).Select(cell => cell.Key)
            .OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray();
        int totalWeight = dungeon.EventMonsters.Sum(row => row.Weight);
        for (int attempt = 0; attempt < dungeon.EventMonsterAttempts; attempt++)
        {
            if (random.GetRandInt(10000) > dungeon.EventMonsterChance) continue;
            int draw = random.GetRandInt(totalWeight);
            foreach (var row in dungeon.EventMonsters)
            {
                if (draw < row.Weight)
                {
                    int position = random.GetRandInt(cells.Length);
                    if (position < cells.Length) result.TryAdd(cells[position], row);
                    break;
                }
                draw -= row.Weight;
            }
        }
        return result;
    }
}
