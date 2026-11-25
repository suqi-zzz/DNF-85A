using Native85Server.Runtime;

namespace Native85Server.Data;

internal static class NativeSoloDungeon
{
    // DGN sections consumed by the ordinary coordinate-maze runtime, or used only for presentation.
    // An unimplemented game mode must keep its own admission rules.
    private static readonly HashSet<string> SupportedSections = new(StringComparer.Ordinal)
    {
        "[background pos]", "[entering title]", "[cutscene image]", "[minimap image]", "[worldmap pattern info]",
        "[name]", "[explain]", "[minimum required level]", "[basis level]", "[experience increasing point]",
        "[champion]", "[pathgate object]", "[maze info]", "[size]", "[greed]", "[start map]", "[boss map]",
        "[map specification]", "[boss map specification]", "[designate dungeon difficulty]", "[difficulty]",
        "[special passive object item]", "[event monster random map]", "[no fatigue]", "[limit party count]",
        "[move map even enemy]", "[item]", "[dungeon drop]", "[object drop]", "[quest connection]", "[required item]"
    };

    internal static byte CheckEntry(NativePvfArchive archive, LoadedCharacter owner, NativeDungeonDefinition dungeon,
        byte difficulty)
    {
        var map = NativeWorldMapCatalog.For(archive).AtArea(NativeTownCatalog.For(archive), owner.State.Village, owner.State.Area);
        if (map == null || !map.HasDungeon(dungeon.Id)) return 8;
        if (!dungeon.NoFatigue && owner.State.Fatigue >= owner.State.MaximumFatigue) return 22;
        if (owner.Character.Level < dungeon.MinimumRequiredLevel) return 14;
        if (dungeon.FixedDifficulty is int fixedDifficulty && difficulty != fixedDifficulty
            || dungeon.FixedDifficulty == null && difficulty != 0) return 19;
        if (difficulty != 0 || dungeon.Champions[difficulty] != 0 || dungeon.EventMonsterRandomMap
            || !dungeon.DeclaredTags.IsSubsetOf(SupportedSections))
            throw new InvalidDataException($"普通地下城 {dungeon.Id} 使用尚未接通的模式或场景配置。");
        if (dungeon.RequiredItem is { Consume: true } ticket && FindTicket(owner.State, archive, ticket.Id, ticket.Count) == null)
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

    internal static TutorialScene Load(NativePvfResources resources, LoadedCharacter owner, NativeDungeonDefinition dungeon)
    {
        var candidates = dungeon.SoloMazeCandidates(owner, 0);
        if (candidates.Count == 0) throw new InvalidDataException($"地下城 {dungeon.Id} 没有可选单人迷宫。");
        var random = NativeLibcRandom.Shared;
        var maze = candidates.Count == 1 ? candidates[0] : candidates[random.NextInt31() % candidates.Count];
        maze.RequireCoordinateLayout();
        int startDraw = random.NextInt31();
        int bossDraw = random.NextInt31();
        return NativeDungeonSceneLoader.Load(resources.Archive, owner.Character.Job, dungeon, maze,
            maze.Starts[startDraw % maze.Starts.Count], maze.Bosses[bossDraw % maze.Bosses.Count],
            resources.Maps) with { OrdinaryDungeon = true };
    }
}
