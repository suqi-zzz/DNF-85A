namespace Native85Server.Data;

internal static class NativeQuestMonsterRewards
{
    internal static (WorldState State, List<WorldItem> Updates) Apply(LoadedCharacter owner, NativePvfResources resources,
        TutorialScene scene, TutorialMonster monster, NativeItemFactory factory, long now)
        => Apply(owner, resources, scene.DungeonId, scene.Difficulty, monster, factory,now);

    internal static (WorldState State, List<WorldItem> Updates) Apply(LoadedCharacter owner, NativePvfResources resources,
        int dungeonId, int difficulty, TutorialMonster monster, NativeItemFactory factory, long now)
    {
        var state = owner.State;
        var updates = new List<WorldItem>();
        var catalog = NativeItemCatalog.For(resources.Archive);
        int enemyType = monster.Kind is >= 5 and <= 8 ? 2 : 1;
        bool lightRealm = resources.LightServerGroups.Contains(ChannelCatalog.ActiveServerGroup);
        int potionBonus = state.EffectItems.Any(e=>e.ExpireUtcSecond>now && NativeExpertJobCatalog.IsQuestDropPotion(e.ItemId))
            ? resources.ExpertJobs.QuestPotionBonus : 0;
        int premiumMultiplier = (owner.Character.GrowthContract(resources.Archive,now)?.QuestDropPercent ?? 0)/100;
        foreach (var active in state.ActiveQuests.OrderBy(q => q.Slot))
        {
            var quest = resources.Quests.Find(active.QuestId);
            if (quest == null || quest.Grade is not (3 or 4) && active.Trigger == 0) continue;
            var rewards = lightRealm ? quest.LightMonsterRewards ?? quest.MonsterRewards : quest.MonsterRewards;
            if (rewards.Length == 0) continue;
            var matches = rewards.Where(row => row.MonsterId == monster.Id && row.EnemyType == enemyType
                && (row.DungeonId == -1 || row.DungeonId == dungeonId)
                && (row.Difficulty == -1 || row.Difficulty == difficulty)).ToList();
            while (matches.Count != 0)
            {
                int selected = factory.Random.GetRandInt(matches.Count);
                if (selected >= matches.Count) break;
                var row = matches[selected];
                int chance = checked((int)(row.Rate*(10000L+potionBonus)/10000) + premiumMultiplier*row.Rate);
                foreach (var equipped in state.Items.Where(item => item.Location == "equipment" && item.Slot is >= 0 and < 27))
                    chance = checked(chance + (int)((long)catalog.Get(equipped.ItemId).QuestItemDropRateBonus * row.Rate / 100));
                int count = 0;
                for (int i = 0; i < row.Attempts; i++)
                    if (factory.Random.GetRandInt(100) < chance) count++;
                if (count == 0) break;

                var definition = catalog.Get(row.ItemId);
                var slots = definition.StorageSlots(state.InventoryCapacity);
                var existing = state.Items.Where(item => item.Location == "main" && item.ItemId == row.ItemId && slots.Contains(item.Slot))
                    .MinBy(item => item.Slot);
                if (existing != null)
                {
                    if (row.Maximum != -1 && existing.Count >= row.Maximum)
                    {
                        matches.RemoveAt(selected);
                        continue;
                    }
                    int total = checked(existing.Count + count);
                    if (row.Maximum != -1) total = Math.Min(total, row.Maximum);
                    // CheckQuestMonster updates the existing quest slot in place;
                    // only a new inventory insertion uses the ordinary stack limit.
                    var merged = existing with { Count = total, StackLimit = definition.StackLimit };
                    state = state with { Items = state.Items.Select(item => item == existing ? merged : item).ToArray() };
                    updates.Add(merged);
                }
                else
                {
                    var item = factory.CreateDefaultForInventoryAttempt(definition, count);
                    if (LocalStore.TryInsertPreparedItems(state, [item], catalog, out var inserted))
                    {
                        state = inserted.State;
                        int slot = inserted.Changed.Single().Slot;
                        updates.Add(state.Items.Single(owned => owned.Location == "main" && owned.Slot == slot));
                    }
                }
                break;
            }
        }
        return (state, updates);
    }
}
