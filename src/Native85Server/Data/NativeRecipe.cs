using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeRecipe((int Id,int Count)[] Materials, (int Id,int Count)[] Products,
    (int Id,int Count)[] Skills, (int Id,int Count)[] Failure, int Mode, int Chance, int MakingLevel)
{
    internal (int Id,int Count)[] EnchantMaterials { get; init; } = [];
    internal static NativeRecipe Read(NativePvfArchive archive, NativeItemDefinition item)
    {
        var tokens = archive.Tokens(item.Resource);
        var data = new List<int>(); var extras = new List<int>(); var failure = new List<int>();
        int chance = 0, making = 0;
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at].Type != 5) continue;
            var tag = tokens[at].Text;
            if (tag is "[int data]" or "[bead item]" or "[fail output]")
            {
                var target = tag == "[int data]" ? data : tag == "[bead item]" ? extras : failure;
                if (tag == "[fail output]") target.Clear();
                while (at + 1 < tokens.Count && tokens[at + 1].Type is 2 or 3 or 4)
                    target.Add(tokens[++at].ScanInt(item.Resource));
            }
            else if (tag == "[success rate]" || tag == "[minimum itemmaking level]")
            {
                int valueAt = at + (tag == "[success rate]" ? 1 : 2);
                if (valueAt >= tokens.Count) throw new InvalidDataException($"图纸设置截断：{item.Resource}");
                int value = tokens[valueAt].ScanInt(item.Resource);
                if (tag == "[success rate]") chance = value; else making = value;
            }
        }
        int cursor = 0;
        (int,int)[] ReadPairs()
        {
            if (cursor == data.Count) throw new InvalidDataException($"图纸缺少记录数：{item.Resource}");
            int count = data[cursor++];
            if (count < 0 || count > (data.Count - cursor) / 2) throw new InvalidDataException($"图纸记录截断：{item.Resource}");
            var rows = new (int,int)[count];
            for (int i = 0; i < count; i++) rows[i] = (data[cursor++], data[cursor++]);
            return rows;
        }
        var costs = ReadPairs(); var products = ReadPairs(); var skills = ReadPairs();
        return new([..costs, ..LocalStore.NativeItemPairs(extras.ToArray())], products, skills,
            LocalStore.NativeItemPairs(failure.ToArray()), cursor < data.Count ? data[cursor] : 0, chance, making)
            { EnchantMaterials = costs };
    }
}

internal sealed record NativeCraftResult(LoadedCharacter Owner, byte Error, IReadOnlyList<NativeItemRemoval> Costs,
    IReadOnlyList<ItemGrant> Outputs)
{
    internal (int Id,int Count)[]? ProfessionProducts { get; init; }
    internal int SuccessfulAttempts { get; init; }
    internal int FailedAttempts { get; init; }
    internal int ExtraSuccesses { get; init; }
    internal ExpertProgress Progress { get; init; }
}

internal sealed partial class LocalStore
{
    internal NativeCraftResult Craft(int account, int character, CharacterTemplate template,
        NativePvfResources resources, NativeCraftRequest request, bool professional = false)
    {
        using var db = Open(); using var tx = db.BeginTransaction(deferred: false);
        var owner = LoadCharacter(db, tx, account, character, template, resources.Archive);
        NativeCraftResult Reject(byte error) => new(owner,error,[],[]);
        var catalog = NativeItemCatalog.For(resources.Archive);
        bool consumeBook=!professional && !request.DirectRecipe;
        int bookId=request.Slot;
        if(consumeBook)
        {
            var book=owner.State.Items.SingleOrDefault(i=>i.Location=="main" && i.Slot==request.Slot);
            if(book==null || !book.Stackable || book.Count<request.Count) return Reject(17);
            if(book.UnlockAtUtc.HasValue) return Reject(213);
            bookId=book.ItemId;
        }
        else if(request.DirectRecipe && !NativeNpcShopCatalog.For(resources.Archive).IsProductionRecipe(bookId)) return Reject(17);
        if (!catalog.Contains(bookId)) return Reject(17);
        var definition = catalog.Get(bookId);
        if (definition.StackableType != "[recipe]") return Reject(17);
        var recipe = NativeRecipe.Read(resources.Archive, definition);
        if (recipe.Mode == 1) return Reject(22);
        if ((recipe.Mode == 2) != professional || recipe.MakingLevel > 0 || recipe.Products.Length == 0) return Reject(17);
        ExpertCompoundRate? rate = null;
        int level = resources.ExpertJobs.Level(owner.Character.Level,owner.State.ExpertJobType,owner.State.ExpertJobExperience);
        var bonuses = NativeExpertEquipment.Equipped(owner,catalog,level);
        if (professional)
        {
            var state = owner.State;
            var learnedBook = resources.ExpertJobs.Recipe(state.ExpertJobType,bookId);
            if (learnedBook == null || !state.LearnedRecipeSlots.Contains(learnedBook.Index)) return Reject(22);
            rate = resources.ExpertJobs.Rate(state.ExpertJobType,learnedBook.Level-level);
            if (rate == null || rate.MinimumExp < 0 || rate.MaximumExp < rate.MinimumExp) return Reject(17);
        }
        var learned = owner.State.Skills.ToDictionary(skill => (int)skill.Slot);
        foreach (var skill in recipe.Skills)
            if (skill.Id is < 0 or > 255 || resources.Skills.Find(template.Job, (byte)skill.Id)
                ?.IsMastered(learned, Math.Max(1,skill.Count - 2), true) != true) return Reject(22);
        if (recipe.Materials.Any(m => m.Id is not (0 or 2) && !catalog.Get(m.Id).Stackable)) return Reject(17);
        var materials = ScaleQuestItemPairs(professional ? bonuses.AdjustMaterials(recipe.Materials) : recipe.Materials, request.Count);
        if (!HasNativeEventItems(owner.State, materials, catalog)) return Reject(21);
        var removed = RemoveNativeEventItems(owner.State, materials, catalog);
        if (!removed.Complete) return Reject(21);
        var beforeResults = removed.State;
        var costs = removed.Removed.ToList();
        if (consumeBook)
        {
            var items = removed.State.Items.ToList();
            int bookAt = items.FindIndex(i => i.Location == "main" && i.Slot == request.Slot && i.ItemId == bookId);
            if (bookAt < 0 || items[bookAt].Count < request.Count) return Reject(17);
            if (items[bookAt].Count == request.Count) items.RemoveAt(bookAt);
            else items[bookAt] = items[bookAt] with { Count = items[bookAt].Count - request.Count };
            beforeResults = beforeResults with { Items = items.ToArray() };
            costs.Insert(0,new(0,request.Slot,request.Count));
        }
        var outputs = ScaleQuestItemPairs(recipe.Products, request.Count);
        if (outputs.Any(p => p.ItemId <= 0 || catalog.Get(p.ItemId).InventoryCategory is 5 or 6 or 7 or 8)) return Reject(17);
        bool variableOutput = bonuses.ResultPercent > 0 &&
            outputs.All(p => catalog.Get(p.ItemId) is { Stackable: true, StackLimit: > 1 });
        int ExtraPerSuccess(int count) => checked((int)(count * (bonuses.ResultPercent / 100f) - count));
        var preview = outputs;
        if (variableOutput && bonuses.ResultChance > 0 && bonuses.ResultPercent > 100)
            preview = recipe.Products.Select(p => (p.Id,checked(request.Count * (p.Count + ExtraPerSuccess(p.Count))))).ToArray();
        if (!TryInsertNativeItems(beforeResults, preview, catalog, out var inserted))
            return Reject(variableOutput ? (byte)100 : (byte)4);
        int successes = 0, extraSuccesses = 0;
        var progress=ExpertProgress.None;
        if (rate != null)
        {
            long gainedExperience = 0;
            for (int i = 0; i < request.Count; i++)
            {
                var gained = bonuses.Draw(rate);
                if (!gained.HasValue) continue;
                successes++;
                if (bonuses.ResultChance > NativeLibcRandom.Shared.GetRandInt(100) && variableOutput) extraSuccesses++;
                gainedExperience += gained.Value;
            }
            if(successes>0) beforeResults=resources.ExpertJobs.AwardExperience(owner.Character,beforeResults,gainedExperience,out progress);
            var earned = successes == 0 ? [] : ScaleQuestItemPairs(recipe.Products,successes);
            if (extraSuccesses > 0)
                for (int i=0;i<earned.Length;i++)
                    earned[i].Count = checked(earned[i].Count + extraSuccesses * ExtraPerSuccess(recipe.Products[i].Count));
            if (!TryInsertNativeItems(beforeResults,earned,catalog,out inserted)) return Reject(4);
        }
        else if (recipe.Chance != 0 && NativeLibcRandom.Shared.GetRandInt(100) >= recipe.Chance)
        {
            if (!TryInsertNativeItems(beforeResults, recipe.Failure, catalog, out inserted)) return Reject(4);
        }
        else if (preview!=outputs && !TryInsertNativeItems(beforeResults,outputs,catalog,out inserted)) return Reject(4);
        if (costs.Count > byte.MaxValue || inserted.Changed.Count > byte.MaxValue) return Reject(17);
        ValidateWorldState(owner.Character, inserted.State);
        SaveWorldAndItems(db, tx, character, inserted.State); tx.Commit();
        return new(owner with { State = inserted.State }, 0, costs, inserted.Changed)
        { ProfessionProducts = professional ? recipe.Products : null, SuccessfulAttempts = successes, FailedAttempts = request.Count-successes, ExtraSuccesses=extraSuccesses, Progress=progress };
    }
}
