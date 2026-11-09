using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeRandomOptionSelfTest
{
    internal static void Run(NativePvfArchive archive)
    {
        var catalog = NativeRandomOptionCatalog.For(archive);
        Check(ReferenceEquals(catalog, NativeRandomOptionCatalog.For(archive)),
            "catalog identity is stable for one immutable PVF generation");
        Check(catalog.LoadedFiles.Count == 7
            && catalog.LoadedFiles.All(path => archive.Entries.ContainsKey(path))
            && catalog.ItemGroupNames.Count != 0 && catalog.Applications.Count != 0
            && catalog.BaseItems.Count != 0,
            "all seven native random-option ETC files, the item-group map and equipment base index load from the real PVF");

        Check(NativeRandomOptionCatalog.NormalizeUsableLevel(9) == 9
            && NativeRandomOptionCatalog.NormalizeUsableLevel(10) == 10
            && NativeRandomOptionCatalog.NormalizeUsableLevel(19) == 10
            && NativeRandomOptionCatalog.NormalizeUsableLevel(79) == 70
            && NativeRandomOptionCatalog.NormalizeUsableLevel(80) == 80
            && NativeRandomOptionCatalog.NormalizeUsableLevel(200) == 80,
            "choose_item level normalization preserves levels 0..9, decade floors 10..79 and cap 80");

        var downgraded = catalog.ChooseItem(2, 9, new NativeRandomOptionDraws());
        Check(downgraded.ItemId == null && downgraded.Rarity == 0
            && downgraded.Outcome == NativeRandomOptionOutcome.LowLevelRarityDowngrade
            && downgraded.ConsumedStreams.Count == 0,
            "low-level rarity-2 equipment downgrades rarity before consuming any random stream");

        Check(NativeRandomOptionCatalog.SelectLevelLimit(20, new NativeRandomOptionLevelLimit(7, 3), 7) == 20
            && NativeRandomOptionCatalog.SelectLevelLimit(20, new NativeRandomOptionLevelLimit(7, 3), 8) == 25,
            "native level-limit boundary assigns current to draw==current and next to draw==current+1");
        var realLevelLimit = catalog.LevelLimits.FirstOrDefault(pair => pair.Value.Next > 0);
        if (!realLevelLimit.Equals(default(KeyValuePair<NativeRandomOptionChanceKey, NativeRandomOptionLevelLimit>)))
        {
            var row = realLevelLimit.Value;
            Check(NativeRandomOptionCatalog.SelectLevelLimit(realLevelLimit.Key.Level, row, (uint)row.Current)
                    == realLevelLimit.Key.Level
                && NativeRandomOptionCatalog.SelectLevelLimit(realLevelLimit.Key.Level, row,
                    checked((uint)row.Current + 1)) == (realLevelLimit.Key.Level == 1 ? 5 : realLevelLimit.Key.Level + 5),
                "real PVF level-limit row keeps the native inclusive boundary");
        }
        else
        {
            throw new InvalidDataException("PVF has no positive-next random-option level-limit row for boundary verification.");
        }

        var emptyPool = NativeRandomOptionCatalog.ResolveBaseItemPool(Array.Empty<int>(), 0, 2);
        Check(emptyPool.ItemId == null && emptyPool.Rarity == 0,
            "an empty native grade-ordered base-item map returns -1 and lowers the caller rarity to zero");

        var noApplicationKey = FindMissingApplicationKey(catalog);
        var noApplication = catalog.ChooseItem(noApplicationKey.Rarity, noApplicationKey.Level,
            new NativeRandomOptionDraws());
        Check(noApplication.ItemId == null && noApplication.Rarity == noApplicationKey.Rarity
            && noApplication.Outcome == NativeRandomOptionOutcome.NoApplicationRule
            && noApplication.ConsumedStreams.Count == 0,
            "a missing application row returns before requiring or consuming any explicit random value");

        VerifyNativeRateTableFallback(archive, catalog);
        VerifyEnabledApplicationFixture(archive);

        Console.WriteLine($"PASS native random-option selector groups={catalog.ItemGroupNames.Count} "
            + $"applications={catalog.Applications.Count} levelLimits={catalog.LevelLimits.Count} "
            + $"partLevels={catalog.PartSelections.Count} baseSelections={catalog.BaseSelections.Count} "
            + $"basePools={catalog.BaseItems.Count}");
    }

    private static void VerifyMonsterRateTableOrder(NativePvfArchive archive,
        NativeRandomOptionCatalog randomOptions, HitCase hit)
    {
        var clearRules = NativeClearRewardRules.Load(archive);
        var rules = NativeMonsterDropRules.Load(archive, clearRules);
        var itemDrops = NativeItemDropCatalog.For(archive);

        var randomOption = itemDrops.SelectMonsterItem(rules.Normal, 2, hit.Key.Rarity, hit.Key.Level,
            hit.Draws, ordinaryPoolDraw: null);
        Check(randomOption.Source == NativeMonsterItemSelectionSource.RandomOption
            && randomOption.Item?.Id == hit.Selection.ItemId
            && randomOption.EffectiveRarity == hit.Key.Rarity
            && randomOption.PoolDraw == null,
            "native monster equipment selection returns the random-option base item before consulting its ordinary weighted table");

        foreach (var (key, application) in randomOptions.Applications.OrderBy(pair => pair.Key.Rarity)
                     .ThenBy(pair => pair.Key.Level))
        {
            var pool = itemDrops.MonsterPool(rules.Normal, 2, key.Rarity, key.Level);
            if (pool.Rows.Count == 0) continue;
            var fallback = itemDrops.SelectMonsterItem(rules.Normal, 2, key.Rarity, key.Level,
                new NativeRandomOptionDraws(Application: checked((uint)application.Remain)), ordinaryPoolDraw: 0);
            Check(fallback.Source == NativeMonsterItemSelectionSource.WeightedPool
                && fallback.EffectiveRarity == key.Rarity
                && fallback.Item == pool.Rows[0].Item
                && fallback.RandomOption?.Outcome == NativeRandomOptionOutcome.ApplicationRejected
                && fallback.RandomOption.ConsumedStreams.SequenceEqual([NativeRandomOptionStream.Application]),
                "a rejected random-option roll falls through to the ordinary monster equipment pool using the unchanged rarity");
            Console.WriteLine($"PASS native monster rate-table ordering fallback rarity={key.Rarity} level={key.Level} item={fallback.Item?.Id}");
            return;
        }
        throw new InvalidDataException("No populated real monster equipment pool shares a PVF random-option application row for fallback verification.");
    }

    private static void VerifyNativeRateTableFallback(NativePvfArchive archive,
        NativeRandomOptionCatalog catalog)
    {
        foreach (var (key, application) in catalog.Applications.OrderBy(pair => pair.Key.Rarity)
                     .ThenBy(pair => pair.Key.Level))
        {
            if (key.Rarity == 2 && key.Level <= 9)
            {
                var downgraded = catalog.ChooseItem(key.Rarity, key.Level, new NativeRandomOptionDraws());
                Check(downgraded.Outcome == NativeRandomOptionOutcome.LowLevelRarityDowngrade
                    && downgraded.Rarity == 0 && downgraded.ConsumedStreams.Count == 0,
                    "low-level rarity-2 PVF rows are bypassed before their application stream is consumed");
                continue;
            }
            uint rejectDraw = checked((uint)application.Remain);
            var rejected = catalog.ChooseItem(key.Rarity, key.Level,
                new NativeRandomOptionDraws(Application: rejectDraw));
            Check(rejected.Outcome == NativeRandomOptionOutcome.ApplicationRejected
                && rejected.Rarity == key.Rarity
                && rejected.ConsumedStreams.SequenceEqual([NativeRandomOptionStream.Application]),
                "a real PVF application row rejects draw==remain and does not demand downstream stream values");
        }

        var enabledApplications = catalog.Applications.Where(pair => pair.Value.Percent > 0).ToArray();
        if (enabledApplications.Length == 0)
            Check(catalog.Applications.Values.All(application => application.Percent == 0),
                "the installed 85A PVF explicitly disables random-option item selection in every application row");

        var rules = NativeMonsterDropRules.Load(archive, NativeClearRewardRules.Load(archive));
        var itemDrops = NativeItemDropCatalog.For(archive);
        foreach (var (key, application) in catalog.Applications.OrderBy(pair => pair.Key.Rarity)
                     .ThenBy(pair => pair.Key.Level))
        {
            var pool = itemDrops.MonsterPool(rules.Normal, 2, key.Rarity, key.Level);
            if (pool.Rows.Count == 0) continue;
            var fallback = itemDrops.SelectMonsterItem(rules.Normal, 2, key.Rarity, key.Level,
                new NativeRandomOptionDraws(Application: checked((uint)application.Remain)), ordinaryPoolDraw: 0);
            Check(fallback.Source == NativeMonsterItemSelectionSource.WeightedPool
                && fallback.EffectiveRarity == key.Rarity
                && fallback.Item == pool.Rows[0].Item
                && fallback.RandomOption?.Outcome == NativeRandomOptionOutcome.ApplicationRejected
                && fallback.RandomOption.ConsumedStreams.SequenceEqual([NativeRandomOptionStream.Application]),
                "a rejected random-option roll falls through to the ordinary monster equipment pool using the unchanged rarity");
            return;
        }
        throw new InvalidDataException("No populated real monster equipment pool shares a PVF random-option application row for fallback verification.");
    }

    private static void VerifyEnabledApplicationFixture(NativePvfArchive archive)
    {
        const string path = "etc/randomoption/randomizedoptionoverall1.etc";
        string fixture = Path.Combine(Path.GetTempPath(), "native-random-option-enabled-" + Guid.NewGuid().ToString("N") + ".pvf");
        var tokens = archive.Tokens(path);
        int section = tokens.Select((token, at) => (token, at))
            .Where(pair => pair.token.Type == 5 && pair.token.Text == "[random application]")
            .Select(pair => pair.at).Single();
        int editAt = -1;
        NativeRandomOptionChanceKey? editedKey = null;
        for (int at = section + 1; at < tokens.Count && tokens[at].Type != 5;)
        {
            if (tokens.Count - at < 4 || tokens.Skip(at).Take(4).Any(token => token.Type != 2))
                throw new InvalidDataException("Native random-option application table has a truncated row.");
            int rarity = tokens[at].Integer, level = tokens[at + 1].Integer;
            if (rarity is >= 0 and <= 5 && level is >= 10 and <= 79 && tokens[at + 2].Integer == 0)
            {
                editAt = at + 2;
                editedKey = new(checked((byte)rarity), checked((byte)level));
                break;
            }
            at += 4;
        }
        if (editAt < 0 || editedKey is null)
            throw new InvalidDataException("PVF has no disabled random-option row in a testable level band.");

        byte[] changed = NativePvfFixture.ChangeToken(archive, path, tokens[editAt], 10000);
        NativePvfFixture.Write(archive, fixture, new Dictionary<string, byte[]> { [path] = changed });
        try
        {
            using var enabledArchive = new NativePvfArchive(fixture);
            var catalog = NativeRandomOptionCatalog.For(enabledArchive);
            Check(catalog.Applications[editedKey.Value].Percent == 10000,
                "an encrypted PVF generation change reloads the selected random-option application row");
            var hit = FindRealHit(catalog, editedKey.Value);
            Check(hit.Selection.ItemId != null && hit.Selection.Rarity == hit.Key.Rarity
                && hit.Selection.Outcome == NativeRandomOptionOutcome.Selected
                && hit.Selection.ConsumedStreams.Contains(NativeRandomOptionStream.Application)
                && hit.Selection.ConsumedStreams.Contains(NativeRandomOptionStream.PartType)
                && hit.Selection.ConsumedStreams.Contains(NativeRandomOptionStream.BaseOrdinal),
                $"explicit independent draws select a real PVF random-option base item id={hit.Selection.ItemId}");

            var normalizedKey = hit.Key.Level switch
            {
                >= 10 and <= 70 => hit.Key with { Level = checked((byte)(hit.Key.Level + 1)) },
                _ => (NativeRandomOptionChanceKey?)null
            };
            if (normalizedKey is not { } alternate)
                throw new InvalidDataException("The enabled PVF application row has no adjacent normalized level for regression.");
            var normalized = catalog.ChooseItem(alternate.Rarity, alternate.Level, hit.Draws);
            Check(normalized.ItemId == hit.Selection.ItemId && normalized.NormalizedLevel == hit.Key.Level,
                "equivalent character levels use the same normalized application and base-item tables");
            VerifyMonsterRateTableOrder(enabledArchive, catalog, hit);
        }
        finally
        {
            if (File.Exists(fixture)) File.Delete(fixture);
        }
    }

    private static NativeRandomOptionChanceKey FindMissingApplicationKey(NativeRandomOptionCatalog catalog)
    {
        for (byte rarity = 0; rarity <= 5; rarity++)
        for (byte level = 0; level <= 85; level++)
        {
            if (level <= 9 && rarity == 2) continue;
            var key = new NativeRandomOptionChanceKey(rarity, level);
            if (!catalog.Applications.ContainsKey(key)) return key;
        }
        throw new InvalidDataException("Every tested rarity/level pair has an application row; missing-table behavior cannot be exercised.");
    }

    private static HitCase FindRealHit(NativeRandomOptionCatalog catalog,
        NativeRandomOptionChanceKey? requiredKey = null)
    {
        foreach (var (key, application) in catalog.Applications.OrderBy(pair => pair.Key.Rarity)
                     .ThenBy(pair => pair.Key.Level))
        {
            if (requiredKey is { } selectedKey && key != selectedKey) continue;
            if (application.Percent == 0 || key.Rarity == 2 && key.Level <= 9) continue;
            uint applicationDraw = checked((uint)checked(application.Remain + 1));
            var levelDraws = new List<(uint? Draw, int Level)>();
            if (catalog.LevelLimits.TryGetValue(key, out var levelLimit))
            {
                uint originalDraw = 0;
                levelDraws.Add((originalDraw, NativeRandomOptionCatalog.SelectLevelLimit(key.Level, levelLimit, originalDraw)));
                if (levelLimit.Next != 0)
                {
                    uint nextDraw = checked((uint)checked(levelLimit.Current + 1));
                    levelDraws.Add((nextDraw, NativeRandomOptionCatalog.SelectLevelLimit(key.Level, levelLimit, nextDraw)));
                }
            }
            else
            {
                levelDraws.Add((null, key.Level));
            }

            foreach (var (levelDraw, selectedLevel) in levelDraws.Distinct())
            {
                foreach (var (partDraw, itemGroup) in PartCandidates(catalog, selectedLevel))
                {
                    var baseKey = new NativeRandomOptionChanceKey(key.Rarity, unchecked((byte)selectedLevel));
                    foreach (var (baseDraw, ordinal) in BaseCandidates(catalog, baseKey))
                    {
                        var itemKey = new NativeRandomOptionItemKey(key.Rarity, unchecked((byte)selectedLevel),
                            unchecked((ushort)itemGroup));
                        if (!catalog.BaseItems.TryGetValue(itemKey, out var pool) || pool.Select(ordinal) == null) continue;

                        var draws = new NativeRandomOptionDraws(applicationDraw, levelDraw, partDraw, baseDraw);
                        var selection = catalog.ChooseItem(key.Rarity, key.Level, draws);
                        if (selection.ItemId is not null)
                            return new HitCase(key, application, draws, selection);
                    }
                }
            }
        }
        throw new InvalidDataException("No successful choose_item path could be formed from the real PVF random-option tables.");
    }

    private static IEnumerable<(uint? Draw, int ItemGroup)> PartCandidates(
        NativeRandomOptionCatalog catalog, int selectedLevel)
    {
        if (!catalog.PartSelections.TryGetValue(selectedLevel, out var table))
        {
            yield return (null, 0);
            yield break;
        }

        uint previous = 0;
        foreach (var field in table.Fields)
        {
            if (field.CumulativeWeight > previous)
                yield return (field.CumulativeWeight - 1, field.ItemGroup);
            previous = field.CumulativeWeight;
        }
        yield return (table.TotalWeight, 0); // native fallback when no cumulative bound exceeds the draw
    }

    private static IEnumerable<(uint? Draw, int Ordinal)> BaseCandidates(
        NativeRandomOptionCatalog catalog, NativeRandomOptionChanceKey key)
    {
        if (!catalog.BaseSelections.TryGetValue(key, out var table))
        {
            yield return (null, 0);
            yield break;
        }

        uint previous = 0;
        for (int index = 0; index < table.CumulativeWeights.Count; index++)
        {
            uint cumulative = table.CumulativeWeights[index];
            if (cumulative > previous) yield return (cumulative - 1, index);
            previous = cumulative;
        }
        yield return (table.TotalWeight, 0); // native fallback ordinal when no threshold matches
    }

    private sealed record HitCase(NativeRandomOptionChanceKey Key,
        NativeRandomOptionChance Application, NativeRandomOptionDraws Draws,
        NativeRandomOptionSelection Selection);

    private static void Check(bool value, string operation)
    {
        if (!value) throw new InvalidDataException("Native random-option selftest failed: " + operation);
    }
}
