using System.Buffers.Binary;
using System.Text;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativePvfRuntimeSelfTest
{
    private static void VerifyAmplificationUpdate(NativePvfResources old, NativePvfResources current, string directory)
    {
        var item = NativeItemCatalog.For(current.Archive).Get(104000023);
        var factory = new NativeItemFactory(1, 42);
        var original = factory.CreateDefault(item, 1, 0, 1);
        var oldRules = NativeEquipmentUpgradeRules.For(old.Archive, true);
        var newRules = NativeEquipmentUpgradeRules.For(current.Archive, true);
        Check(old.Amplification.GenerateDropOption(item, original, oldRules, _ => 1234).AmplifyType == 0 &&
            current.Amplification.GenerateDropOption(item, original, newRules, _ => 1234) is { AmplifyType: 0x81, AmplifyValue: 10 },
            "assigned equipment uses its bound drop probability, attribute table and rarity multiplier");
        var dropped = factory.CreateObjectSpecificEquipment(item, 100, current.Archive);
        Check(!dropped.Identified && dropped.DisplayAmplifyType == 0x80 && dropped.DisplayAmplifyValue == 0 &&
            dropped.AmplifyValue == 10 && dropped.Durability == item.Durability,
            "the type1 factory retains the true attribute before the native durability draw and conceals it in the client");
        var run = new TutorialRun(current.Tutorial, 1_000,
            monsterDrops: NativeTutorialMonsterDropGenerator.For(current.Archive));
        var ground = run.Current.GroundItems.Register(dropped, 0, true, dropped.DisplayAmplifyType,
            dropped.DisplayAmplifyValue, 1);
        byte[] startMap = WorldPackets.TutorialMap(run.Scene, run.Current);
        int countOffset = 17 + run.Current.Monsters.Count * 16;
        int encodedCount = startMap[countOffset];
        bool publishedAmplification = false;
        for (int index = 0, at = countOffset + 1; index < encodedCount; index++, at += 16)
            if (BinaryPrimitives.ReadUInt16LittleEndian(startMap.AsSpan(at + 1, 2)) == ground.UniqueId)
                publishedAmplification = startMap[at + 13] == 0x80 &&
                    BinaryPrimitives.ReadUInt16LittleEndian(startMap.AsSpan(at + 14, 2)) == 0;
        Check(publishedAmplification, "START_MAP transmits the unidentified amplification flag and concealed value");
        string path = Path.Combine(directory, "amplification-reload.db");
        var store = new LocalStore(path);
        var template = current.Templates[0];
        var account = store.Login("amp-reload", 20, 1);
        Check(store.Create(account, "AmpReload"u8.ToArray(), template) == 0, "create amplification owner");
        int role = store.Characters(account.Id).Single().Id;
        var pickup = store.PickupMonsterEquipment(account.Id, role, template, current.Archive, dropped, objectDrop: true);
        Check(pickup.Error == 0, "pick up a real type1 assigned equipment instance with add_info 1");
        var packed = InventoryPackets.UpdatedSlot(pickup.Loaded.State, new(0, pickup.DestinationSlot, 1));
        Check(packed[21] == 0x80 && BinaryPrimitives.ReadUInt16LittleEndian(packed.AsSpan(22)) == 0,
            "the inventory update hides the ability while the stored item remains identifiable");
        var catalog = NativeItemCatalog.For(current.Archive);
        var injected = LocalStore.InsertNativeItems(pickup.Loaded.State, [(10000704, 1), (1186, 3), (3242, 1)], catalog);
        int slot(int id) => injected.Changed.Single(c => c.ItemId == id).Slot;
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={path}"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE character_world_state SET document=$state WHERE character_id=$role";
            cmd.Parameters.AddWithValue("$state", System.Text.Json.JsonSerializer.Serialize(injected.State with { Money = 1000000 }));
            cmd.Parameters.AddWithValue("$role", role);
            Check(cmd.ExecuteNonQuery() == 1, "stock the isolated material inventory");
        }
        var cleanse = new NativeAmplifyRequest(null, (ushort)pickup.DestinationSlot, (uint)item.Id, (ushort)slot(10000704), 10000704, 0);
        Check(store.ApplyAmplification(account.Id, role, template, current, cleanse).Error == 0, "remove the generated hidden attribute");
        var invest = cleanse with { InvestMode = 0, MaterialSlot = (ushort)slot(1186), MaterialId = 1186 };
        Check(old.Amplification.TryMaterial(0, 1186, out var prior) && prior.Count == 1 && old.Amplification.Value(1, 2) == 5 &&
            store.ApplyAmplification(account.Id, role, template, current, invest) is { Error: 0, Remaining: 1, Target.AmplifyValue: 10 },
            "the active archive changes material debit and assigned value while an older lease retains its recipe");
        var request = new NativeUpgradeRequest(1, pickup.DestinationSlot, (uint)item.Id, (short)slot(3242), ushort.MaxValue, []);
        var upgraded = store.UpgradeEquipment(account.Id, role, template, current.Archive, request, _ => 100000);
        Check(upgraded.Error == 0 && upgraded.NewUpgrade == 1 && upgraded.Cost == newRules.Cost(item, 1, 0)
            && upgraded.Cost != oldRules.Cost(item, 1, 0) && upgraded.Loaded.State.Money == 1000000 - upgraded.Cost,
            "the updated amplification cost table controls the committed currency debit");
    }

    internal static void Run(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        VerifyRepeatedMapSections(source, Path.Combine(directory, "map-section-replacement"));
        VerifySnapshotDirectoryOwnership(source, Path.Combine(directory, "snapshot-ownership"));
        string live = Path.Combine(directory, "Script.pvf");
        NativePvfFixture.Write(source, live, new Dictionary<string, byte[]>());
        bool holdCleanup = false;
        Action? changeSourceAfterParse = null;
        using var runtime = new NativePvfRuntime(live, closeResourcesForTest: resources =>
        {
            if (holdCleanup) throw new IOException("Isolated archive close failure.");
            resources.Dispose();
        }, candidateParsedForTest: () =>
        {
            var change = changeSourceAfterParse;
            changeSourceAfterParse = null;
            change?.Invoke();
        }, snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        using var old = runtime.Acquire(); string oldPath = old.Resources.Archive.Path;
        long readsBefore = runtime.ContentHashReadCount;
        using (var unchanged = runtime.Acquire())
            Check(unchanged.Resources.Generation == 1
                && runtime.ContentHashReadCount == readsBefore + (runtime.UsesLocalFileIdentityCache ? 0 : 1),
                "unchanged local identity reuses the digest and fallback verifies again");
        using var dungeonSession = new NativePvfSession(runtime);
        dungeonSession.SelectDungeon(old);
        Check(old.Resources.TutorialRewards.ForFlag(38).Single().Count == 1, "initial runtime generation reads actual reward table");
        var store = new LocalStore(Path.Combine(directory, "native85.db")); var account = store.Login("pvf-live", 20, 1);
        Check(store.Create(account, "LivePvf"u8.ToArray(), old.Resources.Templates[11]) == 0, "create actual baseline fixture before PVF replacement");
        var character = store.Characters(account.Id).Single();
        var original = store.LoadCharacter(account.Id, character.Id, old.Resources.Templates[11], old.Resources.Archive);
        var pendingAccount = store.Login("created-before-pvf", 20, 1);
        Check(store.Create(pendingAccount, "PendingSelect"u8.ToArray(), old.Resources.Templates[0]) == 0,
            "create a character and leave it unselected until after the PVF change");
        const string includeParent = "equipment/character/swordman/avatar/face/601570061.equ";
        const string includeChild = "equipment/character/swordman.lay";
        const string gloveDrop = "equipment/character/fighter/weapon/boxglove/bglove_aprrentice.equ";
        const string accountCoat = "equipment/character/common/jacket/cloth/coat_10194.equ";
        const string indexedItemQuest = "n_quest/shonan/timegate/bossunique_ex.qst";
        var originalParent = old.Resources.Archive.Tokens(includeParent); // warm the actual child cache
        var includedInteger = originalParent.First(token => token.SourcePath == includeChild && token.Type == 2);
        var oldDropPool = old.Resources.ItemDrops.ClearPool(2, 1, 20);
        var oldFarming = NativeItemFarmingRules.For(old.Resources.Archive);
        var oldDamagePrototype = NativeItemCatalog.For(old.Resources.Archive).Get(12400);
        var activeSkill = old.Resources.Templates[11].Skills.First(skill => skill.Active);
        var passiveSkill = old.Resources.Templates[11].Skills.First(skill => !skill.Active);
        var passiveTokens = source.Tokens(passiveSkill.Resource);
        int passiveTypeAt = passiveTokens.Select((token, at) => (token, at)).First(pair => pair.token.Type == 5 && pair.token.Text == "[type]").at;
        byte[] changedSkill = NativePvfFixture.ChangeAfter(source, activeSkill.Resource, "[type]", 1, passiveTokens[passiveTypeAt + 1].Raw);
        int costAt = source.Tokens(activeSkill.Resource).Select((token, at) => (token, at))
            .First(pair => pair.token.Type == 5 && pair.token.Text == "[purchase cost]").at;
        changedSkill = NativePvfFixture.ChangeTokenType(source, activeSkill.Resource,
            source.Tokens(activeSkill.Resource)[costAt + 1], 4, BitConverter.SingleToUInt32Bits(7.75f), changedSkill);
        const string keyIndexPath = "skill/rdarkeyindex.dat";
        var keyIndex = source.Tokens(keyIndexPath);
        int commandKey = keyIndex.ToList().FindIndex(token => token.Type == 6 && token.Text == "(SKILL)");
        byte[] newKeyIndex = NativePvfFixture.ChangeToken(source, keyIndexPath, keyIndex[commandKey - 1], 6);
        changedSkill = NativePvfFixture.AppendCopiedSection(source, activeSkill.Resource, "[command]",
            [keyIndex[commandKey]], changedSkill);
        changedSkill = NativePvfFixture.AppendNumericSetting(source, activeSkill.Resource, "[command customizing]",
            2, 1, changedSkill);
        const string server = "etc/serverparameter.etc", potion = "stackable/tutorial/tutorial_8474.stk";
        const string clearRewards = "etc/itemdropinfo_clearreward.etc";
        const string repairTable = "equipment/pricetable.tbl", repairTag = "[repair cost]";
        const string upgradeTable = "etc/upgrade.etc", upgradeRepairTag = "[repair cost rate by upgrade level]";
        const string goldLimits = "etc/goldlimitbylevel.etc", goldLimitSection = "[gold limit from level]";
        var limitTokens = source.Tokens(goldLimits);
        int limitStart = NativePvfSections.FindUnique(limitTokens, goldLimits, goldLimitSection);
        int levelOne = Enumerable.Range(0, 100).Select(row => limitStart + 1 + row * 2)
            .Single(at => limitTokens[at].Integer == 1);
        byte[] changedGoldLimits = NativePvfFixture.ChangeTokenType(source, goldLimits,
            limitTokens[levelOne + 1], 4, BitConverter.SingleToUInt32Bits(2001.75f));
        var closeGoldLimits = limitTokens[limitStart + 201];
        Check(closeGoldLimits.Type == 5 && closeGoldLimits.Text == "[/gold limit from level]",
            "the source has exactly 100 gold limit pairs before the closing tag");
        byte[] extraPair = new byte[10];
        extraPair[0] = extraPair[5] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(extraPair.AsSpan(1), 1);
        BinaryPrimitives.WriteInt32LittleEndian(extraPair.AsSpan(6), 990000);
        changedGoldLimits = [..changedGoldLimits.AsSpan(0, closeGoldLimits.SourceOffset),
            ..extraPair, ..changedGoldLimits.AsSpan(closeGoldLimits.SourceOffset)];
        var repairTokens = source.Tokens(repairTable);
        var upgradeTokens = source.Tokens(upgradeTable);
        int repairRate = NativePvfSections.FindUnique(repairTokens, repairTable, repairTag) + 1;
        int firstUpgradeRate = NativePvfSections.FindUnique(upgradeTokens, upgradeTable, upgradeRepairTag) + 1;
        byte[] changedClearRewards = NativePvfFixture.ChangeAfter(source, clearRewards, "[gold card cost table]", 2, 77);
        var clearRewardTokens = source.Tokens(clearRewards);
        int probabilityAt = clearRewardTokens.Select((token, at) => (token, at)).Single(pair => pair.token.Text == "[drop prob]").at + 4;
        BinaryPrimitives.WriteUInt32LittleEndian(changedClearRewards.AsSpan(3 + 5 * probabilityAt), 3333);
        int createAt = NativePvfSections.FindUnique(clearRewardTokens, clearRewards, "[gold card create rate]") + 1;
        NativePvfFixture.ChangeTokenType(source, clearRewards, clearRewardTokens[createAt], 4, 0, changedClearRewards);
        const string blankTag = "[gold card blank item]";
        var withoutBlankRows = changedClearRewards;
        foreach (int tagAt in new[] { blankTag, "[pcroom card blank item]" }
            .Select(tag => NativePvfSections.FindUnique(clearRewardTokens, clearRewards, tag)).OrderDescending())
        {
            int start = clearRewardTokens[tagAt].SourceOffset;
            int end = clearRewardTokens.Skip(tagAt + 1).First(token => token.Type == 5).SourceOffset;
            withoutBlankRows = withoutBlankRows.Take(start).Concat(withoutBlankRows.Skip(end)).ToArray();
        }
        changedClearRewards = NativePvfFixture.AppendCopiedSection(source, clearRewards, blankTag,
            new[] { 1, -1, 0, 0, 8474, 3 }.Select(value => new ScriptToken(2, unchecked((uint)value), null)).ToArray(),
            withoutBlankRows);
        string dungeon = "dungeon/tutorial/tutorial_atslayer.dgn";
        var serverTokens = source.Tokens(server);
        int tutorialRewardAt = NativePvfSections.FindUnique(serverTokens, server, "[escalade tutorial reward]") + 1;
        int tutorialCountAt = -1;
        for (int at = tutorialRewardAt; at + 2 < serverTokens.Count && serverTokens[at].Type is 2 or 4; at += 3)
        {
            if (serverTokens[at].Integer == 38 && serverTokens[at + 1].Integer == 8474)
            { tutorialCountAt = at + 2; break; }
        }
        if (tutorialCountAt < 0) throw new InvalidDataException("PVF fixture cannot locate the actual flag-38 reward row.");
        byte[] script = NativePvfFixture.ChangeTokenType(source, server, serverTokens[tutorialCountAt], 4,
            BitConverter.SingleToUInt32Bits(3.75f));
        script = NativePvfFixture.AppendCopiedSection(source, server, "[escalade tutorial reward]",
            [new(2, 77, null), new(3, 8474, null), new(4, BitConverter.SingleToUInt32Bits(2.75f), null)], script);
        script = NativePvfFixture.AppendCopiedSection(source, server, "[escalade tutorial reward]",
            [new(4, BitConverter.SingleToUInt32Bits(38.75f), null), new(2, 8474, null), new(2, 1, null)], script);
        script = NativePvfFixture.ChangeAfter(source, server, "[black list help parameter]", 1, 2, script);
        script = NativePvfFixture.ChangeAfter(source, server, "[black list help parameter]", 2, 45, script);
        int luckRateAt = serverTokens.Select((token, at) => (token, at)).Single(pair => pair.token.Text == "[luck point]").at + 3;
        BinaryPrimitives.WriteUInt32LittleEndian(script.AsSpan(serverTokens[luckRateAt].SourceOffset + 1), 2500);
        script = NativePvfFixture.ChangeAfter(source, server, "[dungeon difficulty exp bonusrate]", 2,
            BitConverter.SingleToUInt32Bits(2.5f), script);
        script = NativePvfFixture.ChangeAfter(source, server, "[clear rank exp bonusrate]", 5,
            BitConverter.SingleToUInt32Bits(0.4f), script);
        int damageRatioAt = serverTokens.Select((token, at) => (token, at))
            .Single(pair => pair.token.Type == 5 && pair.token.Text == "[damaged equipment ratio]").at + 1;
        script = NativePvfFixture.ChangeTokenType(source, server, serverTokens[damageRatioAt],
            4, BitConverter.SingleToUInt32Bits(25.9f), script);
        int dungeonMultiplierAt = serverTokens.Select((token, at) => (token, at))
            .Single(pair => pair.token.Type == 5 && pair.token.Text == "[drop bonus of dungeon level increase]").at + 2;
        script = NativePvfFixture.ChangeTokenType(source, server, serverTokens[dungeonMultiplierAt],
            4, BitConverter.SingleToUInt32Bits(0.7f), script);
        script = NativePvfFixture.ChangeAfter(source, server, "[weekend bonus fatigue]", 1, 47, script);
        const string auctionItems = "etc/iteminfo.dat";
        const int auctionTestItem = 100260012;
        var itemRows = source.Tokens(auctionItems);
        int auctionCategoryAt = Enumerable.Range(0, itemRows.Count / 6)
            .Select(row => row * 6).First(at => itemRows[at].Integer == auctionTestItem) + 5;
        const string mercenaryPath = "etc/mercenary.etc";
        var mercenaryTokens = source.Tokens(mercenaryPath);
        int mercenaryLevel = mercenaryTokens.ToList().FindIndex(t => t.Text == "[level base GoldItem Prob]") + 1;
        const string matchingPath = "etc/matchingmode.etc";
        var matchingTokens = source.Tokens(matchingPath).ToList();
        int duel = matchingTokens.FindIndex(t => t.Text == "personVsPerson");
        int rightSeat = matchingTokens.FindIndex(duel, t => t.Text == "right") + 1;
        int duelCapacity = matchingTokens.FindIndex(duel, t => t.Text == "[max user count]") + 1;
        var revisedSeats = NativePvfFixture.ChangeToken(source, matchingPath, matchingTokens[rightSeat], 2);
        const string arenaPath = "etc/pvpmapbasicdata.etc";
        var arenaTokens = source.Tokens(arenaPath);
        byte[] arenaMap = source.Read(arenaPath);
        for (int i = 0; i < arenaTokens.Count; i++)
        {
            if (arenaTokens[i].Text != "[pvp map basic data]") continue;
            bool keep = arenaTokens[i + 1].Integer == 50041;
            arenaMap = NativePvfFixture.ChangeToken(source, arenaPath, arenaTokens[i + 6], keep ? 1u : 0u, arenaMap);
            arenaMap = NativePvfFixture.ChangeToken(source, arenaPath, arenaTokens[i + 4], keep ? 1u : 0u, arenaMap);
        }
        byte[] RevisedGradeThreshold()
        {
            const string path = NativePvpGrades.Resource;
            var tokens = source.Tokens(path);
            int first = NativePvfSections.FindUnique(tokens, path, "[pvp experience]") + 1;
            while (tokens[first].Integer != 1) first += 2;
            return NativePvfFixture.ChangeToken(source, path, tokens[first + 1], tokens[first + 1].Raw + 1);
        }
        const string amplifyItem = "etc/amplifyitem.etc", amplifyUpgrade = "etc/amplifyupgrade.etc";
        var ampTokens = source.Tokens(amplifyItem);
        int investAt = NativePvfSections.FindUnique(ampTokens, amplifyItem, "[invest option]");
        int rarityAt = NativePvfSections.FindUnique(ampTokens, amplifyItem, "[rarity weight]");
        byte[] newAmplifier = NativePvfFixture.ChangeTokenType(source, amplifyItem, ampTokens[investAt + 3],
            4, BitConverter.SingleToUInt32Bits(2.75f));
        newAmplifier = NativePvfFixture.ChangeTokenType(source, amplifyItem, ampTokens[rarityAt + 6],
            4, BitConverter.SingleToUInt32Bits(2f), newAmplifier);
        newAmplifier = NativePvfFixture.ChangeAfter(source, amplifyItem, "[amplification rate by rarity]", 3, 10000, newAmplifier);
        const string spPath = "etc/sptable.etc", experiencePath = "character/exptable.tbl";
        var spRows = source.Tokens(spPath);
        int firstSpRow = NativePvfSections.FindUnique(spRows, spPath, "[sp table]") + 1;
        // Both labels say 2. The first two rewards still belong to levels 1 and 2.
        byte[] changedSp = NativePvfFixture.ChangeTokenType(source, spPath, spRows[firstSpRow], 3, 2);
        changedSp = NativePvfFixture.ChangeTokenType(source, spPath, spRows[firstSpRow + 1], 4,
            BitConverter.SingleToUInt32Bits(11.75f), changedSp);
        changedSp = NativePvfFixture.ChangeTokenType(source, spPath, spRows[firstSpRow + 3], 4,
            BitConverter.SingleToUInt32Bits(43.75f), changedSp);
        var experienceRows = source.Tokens(experiencePath);
        byte[] changedExp = NativePvfFixture.ChangeTokenType(source, experiencePath, experienceRows[0], 4,
            BitConverter.SingleToUInt32Bits(1234.75f));
        var replacements = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
        {
            [amplifyItem] = newAmplifier,
            [amplifyUpgrade] = NativePvfFixture.ChangeAfter(source, amplifyUpgrade, "[cost]", 73, 12345),
            [NativePvpGrades.Resource] = RevisedGradeThreshold(),
            [arenaPath] = arenaMap,
            [matchingPath] = NativePvfFixture.ChangeToken(source, matchingPath, matchingTokens[duelCapacity], 3, revisedSeats),
            [mercenaryPath] = NativePvfFixture.ChangeTokenType(source, mercenaryPath, mercenaryTokens[mercenaryLevel],
                4, BitConverter.SingleToUInt32Bits(65.9f)),
            [experiencePath] = NativePvfFixture.ChangeToken(source, experiencePath,
                experienceRows[68], experienceRows[68].Raw + 1, changedExp),
            [spPath] = changedSp,
            ["n_quest/questparameter.etc"] = NativePvfFixture.AppendNumericSetting(source, "n_quest/questparameter.etc",
                "[bal kun penalty]", 2, 20),
            [NativeCharacterManageRules.Resource] = NativePvfFixture.ChangeTokenType(source, NativeCharacterManageRules.Resource,
                source.Tokens(NativeCharacterManageRules.Resource)[NativePvfSections.FindUnique(source.Tokens(NativeCharacterManageRules.Resource),
                    NativeCharacterManageRules.Resource, "[point bonus]") + 3], 4, BitConverter.SingleToUInt32Bits(1400.5f)),
            ["etc/pvpchannellist.etc"] = NativePvfFixture.ChangeTokenType(source, "etc/pvpchannellist.etc",
                source.Tokens("etc/pvpchannellist.etc")[8], 4, BitConverter.SingleToUInt32Bits(0.75f)),
            [auctionItems] = NativePvfFixture.ChangeToken(source, auctionItems, itemRows[auctionCategoryAt], 13001),
            ["etc/restrictnameunicoderangetable.etc"] = NativePvfFixture.ChangeToken(source,
                "etc/restrictnameunicoderangetable.etc", source.Tokens("etc/restrictnameunicoderangetable.etc")
                    .First(t => t.Type == 2 && t.Integer == 19968), 20000),
            ["etc/invalidname.etc"] = NativePvfFixture.AppendNumericSetting(source, "etc/invalidname.etc", "[one byte]", 2, 'Q'),
            [server] = script,
            [includeParent] = NativePvfFixture.ChangeAfter(source, includeParent, "[equipment type]", 2, 1),
            [includeChild] = NativePvfFixture.ChangeToken(source, includeChild, includedInteger, includedInteger.Raw + 1),
            [gloveDrop] = NativePvfFixture.PrependIntegerTag(source, gloveDrop, "[creation rate]", 41),
            [accountCoat] = NativePvfFixture.ChangeAfter(source, accountCoat, "[maximum level]", 1, 50),
            [indexedItemQuest] = NativePvfFixture.ChangeAfter(source, indexedItemQuest, "[int data]", 1, 101040135),
            [clearRewards] = changedClearRewards,
            [repairTable] = NativePvfFixture.ChangeTokenType(source, repairTable, repairTokens[repairRate], 2, 1),
            [upgradeTable] = NativePvfFixture.ChangeTokenType(source, upgradeTable, upgradeTokens[firstUpgradeRate], 3, 2),
            [goldLimits] = changedGoldLimits,
            ["etc/itemdropinfo_common.etc"] = NativePvfFixture.ChangeAfter(source,
                "etc/itemdropinfo_common.etc", "[gold drop ref table]", 2, 39),
            [potion] = NativePvfFixture.ChangeAfter(source, potion, "[stack limit]", 1, 9),
            [dungeon] = NativePvfFixture.ChangeAfter(source, dungeon, "[basis level]", 1, 4),
            ["worldmap/Lorien.wdm"] = NativePvfFixture.ChangeAfter(source, "worldmap/Lorien.wdm", "[dungeon]", 1, 3),
            ["dungeon/Act1/Lorien.dgn"] = NativePvfFixture.ChangeAfter(source, "dungeon/Act1/Lorien.dgn", "[minimum required level]", 1, 4),
            ["character/expertjob/alchemist.exj"] = NativePvfFixture.ChangeAfter(source,
                "character/expertjob/alchemist.exj", "[expertness exp]", 1, 300),
            [activeSkill.Resource] = changedSkill,
            [keyIndexPath] = newKeyIndex,
            ["etc/ranksysteminfo.etc"] = NativePvfFixture.ChangeAfter(source, "etc/ranksysteminfo.etc", "[rank grade]", 1, 97),
            [old.Resources.Templates[11].Town.Resource] = NativePvfFixture.ChangeAfter(source,
                old.Resources.Templates[11].Town.Resource, "[exceptional character]", 3, 3),
            [old.Resources.Templates[11].Resource.ToLowerInvariant()] = NativePvfFixture.ChangeAfter(source,
                old.Resources.Templates[11].Resource, "[initial value]", 2, BitConverter.SingleToUInt32Bits(210))
        };
        var starterTemplate = old.Resources.Templates[0];
        var starterTokens = source.Tokens(starterTemplate.Resource);
        const string starterTag = "[create equipment list]";
        int equipmentAt = NativePvfSections.FindUnique(starterTokens, starterTemplate.Resource, starterTag);
        int weaponAt = Enumerable.Range(0, 3).Select(i => equipmentAt + 1 + i * 2)
            .Single(i => starterTokens[i].Text == "[weapon]");
        var starterBytes = NativePvfFixture.ChangeTokenType(source, starterTemplate.Resource,
            starterTokens[weaponAt + 1], 4, BitConverter.SingleToUInt32Bits(27601.75f));
        replacements[starterTemplate.Resource] = NativePvfFixture.AppendNumericSetting(source, starterTemplate.Resource,
            "[start town]", 4, BitConverter.SingleToUInt32Bits(2.75f), starterBytes);
        var spawnTown = old.Resources.Templates[11].Town;
        var townTokens = source.Tokens(spawnTown.Resource);
        int gateAt = townTokens.Select((token, index) => (token, index))
            .Single(pair => pair.token.Type == 7 && pair.token.Text == "[gate]").index;
        int newX = spawnTown.X + 12, newY = spawnTown.Y + 8;
        replacements[spawnTown.Resource] = NativePvfFixture.ChangeTokenType(source, spawnTown.Resource,
            townTokens[gateAt + 1], 4, BitConverter.SingleToUInt32Bits(newX + 0.75f), replacements[spawnTown.Resource]);
        replacements[spawnTown.Resource] = NativePvfFixture.ChangeTokenType(source, spawnTown.Resource,
            townTokens[gateAt + 2], 3, (uint)newY, replacements[spawnTown.Resource]);
        // Adjacent parents must differ so an off-by-one in the VM table index is observable.
        var tags = old.Resources.Templates.Values.SelectMany(t => source.Tokens(t.Resource))
            .Where(t => t.Type == 5 && t.Text != null).DistinctBy(t => t.Text).ToDictionary(t => t.Text!);
        var testRows = new List<ScriptToken>();
        for (int parent = 1; parent <= 6; parent++)
        {
            if (!tags.TryGetValue($"[growtype {parent}]", out var growthHeader)) continue;
            testRows.Add(growthHeader);
            testRows.Add(tags["[MP MAX]"]); testRows.Add(new(2, (uint)(100 + parent), null));
            for (int stage = 1; stage <= 2; stage++)
            {
                testRows.Add(tags[$"[awakening {stage}]"]);
                testRows.Add(tags["[MP MAX]"]); testRows.Add(new(2, (uint)(10 * parent + stage), null));
            }
        }
        foreach (var template in old.Resources.Templates.Values)
            replacements[template.Resource] = NativePvfFixture.AppendCopiedSection(source, template.Resource,
                "[growtype 1]", testRows.Skip(1).ToArray(), replacements.GetValueOrDefault(template.Resource) ?? source.Read(template.Resource));
        string actualBoots = NativeItemCatalog.For(source).Get(100260012).Resource;
        byte[] changedBoots = NativePvfFixture.ChangeStringAfter(source, actualBoots, "[attach type]", 1, "[sealing]");
        replacements[actualBoots] = NativePvfFixture.SetIntegerTags(source, actualBoots,
            new Dictionary<string, int> { ["[durability]"] = 31 }, changedBoots);
        replacements[actualBoots] = NativePvfFixture.AppendStringSections(source, actualBoots,
            "[impossible contents]", [["trade"], ["upgrade", "charac cargo"]], replacements[actualBoots]);
        byte[] changedPotion = NativePvfFixture.ChangeStringAfter(source, potion, "[attach type]", 1, "[trade limit]", replacements[potion]);
        replacements[potion] = NativePvfFixture.SetIntegerTags(source, potion,
            new Dictionary<string, int> { ["[usable period]"] = 3, ["[trade limit max]"] = 5 }, changedPotion);
        replacements[potion] = NativePvfFixture.AppendStringSections(source, potion,
            "[impossible contents]", [["charac cargo"]], replacements[potion]);
        const string ordinaryDungeon = "dungeon/Act1/Lorien.dgn";
        string quest201 = old.Resources.Quests.Find(201)!.Resource;
        replacements[quest201] = NativePvfFixture.PrependIntegerList(source, quest201, "[clear reward item]",
            [1, -1, 8474, 2, 100, 0], source.Read(quest201));
        replacements[quest201] = NativePvfFixture.AppendCopiedSection(source, quest201, "[depend give item]",
            [new(3, 3080, null), new(4, BitConverter.SingleToUInt32Bits(3.75f), null)], replacements[quest201]);
        string startMapResource = "map/" + NativeCharacterInitialData.Index(source, "map/map.lst")[61022];
        NativePvfFixture.AppendIntegerSetting(source, replacements, server, "[max monster drop per map]", 1);
        replacements[server] = NativePvfFixture.AppendNumericSetting(source, server,
            "[damaged equipment ratio]", 4, BitConverter.SingleToUInt32Bits(50.9f), replacements[server]);
        replacements[server] = NativePvfFixture.AppendNumericSetting(source, server, "[point per fatigue]", 2, 317,
            replacements[server]);
        const string channelList = "etc/pvpchannellist.etc";
        var pvpRows = source.Tokens(channelList);
        int novice = pvpRows.ToList().FindIndex(t => t.Text == "siroco - newbie");
        replacements[channelList] = NativePvfFixture.ChangeToken(source, channelList, pvpRows[novice + 4], 1, replacements[channelList]);
        var settingsTokens = source.Tokens(server);
        int penalty = NativePvfSections.FindUnique(settingsTokens, server, "[pvp exp penalty revision]");
        replacements[server] = NativePvfFixture.ChangeTokenType(source, server, settingsTokens[penalty + 2], 4,
            BitConverter.SingleToUInt32Bits(20.75f), replacements[server]);
        string promotion = "pvp_mission/" + NativeCharacterInitialData.Index(source, "pvp_mission/mission.lst")[128];
        var criteria = source.Tokens(promotion);
        int gradeRange = NativePvfSections.FindUnique(criteria, promotion, "[rank range]");
        int rateRange = NativePvfSections.FindUnique(criteria, promotion, "[rate range]");
        var promotionBytes = NativePvfFixture.ChangeToken(source, promotion, criteria[gradeRange + 1], 1);
        NativePvfFixture.ChangeToken(source, promotion, criteria[gradeRange + 2], 2, promotionBytes);
        replacements[promotion] = NativePvfFixture.ChangeToken(source, promotion, criteria[rateRange + 1], 40, promotionBytes);
        replacements[server] = NativePvfFixture.AppendCopiedSection(source, server, "[auction register item limit]",
            [new(3, auctionTestItem, null), new(4, BitConverter.SingleToUInt32Bits(100.75f), null),
                new(4, BitConverter.SingleToUInt32Bits(200.5f), null)], replacements[server]);
        foreach (var (tag, columns) in new (string, int[])[]
        {
            ("[luck point]", [901, 1000000, 27111]),
            ("[luck point deduction rare]", [902, 350, 12, 34, 56, 78]),
            ("[luck point deduction unique]", [903, 350, 13, 35, 57, 79]),
            ("[luck point deduction gap]", [1, 41, 2, 31, 3, 21, 4, 11])
        })
            replacements[server] = NativePvfFixture.AppendCopiedSection(source, server, tag,
                columns.Select(value => new ScriptToken(4, BitConverter.SingleToUInt32Bits(value + 0.25f), null)).ToArray(),
                replacements[server]);
        replacements[server] = NativePvfFixture.AppendCopiedSection(source, server, "[point per play time]",
            [new(2, 23, null), new(2, 4, null)], replacements[server]);
        script = replacements[server];
        NativePvfFixture.AppendIntegerSetting(source, replacements, startMapResource, "[max monster count exception]", 2);
        replacements[ordinaryDungeon] = NativePvfFixture.PrependIntegerList(source, ordinaryDungeon, "[item]",
            [1004, 25, 1055, 75, 0, 50], replacements[ordinaryDungeon]);
        replacements[ordinaryDungeon] = NativePvfFixture.PrependIntegerList(source, ordinaryDungeon, "[required item]",
            [-1, 0, 0], replacements[ordinaryDungeon]);
        int noFatigueAt = source.Tokens(dungeon).Select((token, at) => (token, at)).Single(pair => pair.token.Text == "[no fatigue]").at;
        byte[] dgnBytes = replacements[dungeon];
        replacements[dungeon] = dgnBytes.Take(2 + 5 * noFatigueAt).Concat(dgnBytes.Skip(2 + 5 * (noFatigueAt + 1))).ToArray();
        int mapSpecAt = source.Tokens(dungeon).Select((token, at) => (token, at))
            .First(pair => pair.token.Text == "[map specification]").at;
        byte[] mapVariant = replacements[dungeon];
        BinaryPrimitives.WriteUInt32LittleEndian(mapVariant.AsSpan(3 + 5 * (mapSpecAt + 3)), 61022);
        byte[] secondCandidate = new byte[5]; secondCandidate[0] = 2;
        BinaryPrimitives.WriteUInt32LittleEndian(secondCandidate.AsSpan(1), 61023);
        int mapInsertAt = 2 + 5 * (mapSpecAt + 4);
        replacements[dungeon] = mapVariant.Take(mapInsertAt).Concat(secondCandidate).Concat(mapVariant.Skip(mapInsertAt)).ToArray();
        NativePvfFixture.AppendIntegerSetting(source, replacements, dungeon, "[move map even enemy]", 1);
        int bonusAt = source.Tokens("etc/ranksysteminfo.etc").Select((token, at) => (token, at))
            .First(pair => pair.token.Type == 5 && pair.token.Text == "[dungeon clear time reduction bonus]").at;
        BinaryPrimitives.WriteUInt32LittleEndian(replacements["etc/ranksysteminfo.etc"].AsSpan(3 + 5 * (bonusAt + 4)), 4);
        var targetQuest = old.Resources.Quests.Find(7744)!;
        var adventure = old.Resources.Quests.Find(102)!;
        var opening = old.Resources.Quests.Find(4634)!;
        replacements[opening.Resource] = NativePvfFixture.AppendCopiedSection(source, opening.Resource, "[level]",
            [new(2, 2, null), new(2, 80, null)], source.Read(opening.Resource));
        string rewardQuest = old.Resources.Quests.Find(28)!.Resource;
        var rewardTokens = source.Tokens(rewardQuest);
        int rewardStart = NativePvfSections.FindUnique(rewardTokens, rewardQuest, "[reward selection int data]");
        replacements[rewardQuest] = NativePvfFixture.ChangeTokenType(source, rewardQuest, rewardTokens[rewardStart + 5],
            4, BitConverter.SingleToUInt32Bits(2.75f));
        var alternativePrerequisites = NativePvfFixture.AppendCopiedSection(source, adventure.Resource, "[pre required quest]",
            [new(4, BitConverter.SingleToUInt32Bits(103.75f), null), new(2, 104, null)], source.Read(adventure.Resource));
        var oldCollision = NativePvfFixture.AppendCopiedSection(source, adventure.Resource, "[collision quest]",
            [new(2, 101, null)], alternativePrerequisites);
        replacements[adventure.Resource] = NativePvfFixture.AppendCopiedSection(source, adventure.Resource, "[collision quest]",
            [new(4, BitConverter.SingleToUInt32Bits(105.5f), null)], oldCollision);
        replacements[adventure.Resource] = NativePvfFixture.AppendCopiedSection(source, adventure.Resource, "[level]",
            [new(4, BitConverter.SingleToUInt32Bits(1.75f), null), new(3, 78, null)], replacements[adventure.Resource]);
        replacements[adventure.Resource] = NativePvfFixture.AppendNumericSetting(source, adventure.Resource, "[npc index]",
            4, BitConverter.SingleToUInt32Bits(1.75f), replacements[adventure.Resource]);
        byte[] moreJobs = NativePvfFixture.AppendStringSections(source, targetQuest.Resource, "[job]", [["[fighter]"]]);
        var gunner = source.Tokens(old.Resources.Quests.Find(7)!.Resource).First(token => token.Type == 7 && token.Text == "[gunner]");
        replacements[targetQuest.Resource] = NativePvfFixture.AppendCopiedSection(source, targetQuest.Resource, "[target character]",
            [gunner, new(4, BitConverter.SingleToUInt32Bits(-1.75f), null), new(3, uint.MaxValue, null)], moreJobs);
        replacements[targetQuest.Resource] = NativePvfFixture.AppendCopiedSection(source, targetQuest.Resource, "[expertjob level]",
            [new(4, BitConverter.SingleToUInt32Bits(1.75f), null), new(3, 7, null)], replacements[targetQuest.Resource]);
        string update = Path.Combine(directory, "update.pvf"); NativePvfFixture.Write(source, update, replacements);
        File.Move(update, live, true);
        File.Copy(live, update);
        changeSourceAfterParse = () => File.Move(update, live, true);
        long parsesBeforeReplacement = runtime.ParseAttemptCount;
        var syntheticExperience = NativeDungeonEconomySelfTest.CreateSyntheticReference(Path.Combine(directory, "economy"));
        using (var changed = runtime.Acquire())
        {
            Check(changeSourceAfterParse == null && changed.Resources.Generation == 2
                && runtime.ParseAttemptCount == parsesBeforeReplacement + 1,
                "a byte-identical source replacement after parsing still publishes the candidate once");
            long readsAfterReplacement = runtime.ContentHashReadCount;
            using (var same = runtime.Acquire())
                Check(ReferenceEquals(same.Resources, changed.Resources)
                    && runtime.ContentHashReadCount == readsAfterReplacement + (runtime.UsesLocalFileIdentityCache ? 0 : 1),
                    "the published snapshot uses the final stable source identity");
            VerifyAmplificationUpdate(old.Resources, changed.Resources, directory);
            foreach (var (job, template) in changed.Resources.Templates)
            {
                for (int first = 0; first <= 5; first++)
                for (int second = 0; second <= 2; second++)
                {
                    int Mp(int level) => BinaryPrimitives.ReadInt32LittleEndian(
                        NativeCharacterInitialData.CharacterStatBytes(template, level, first, second).AsSpan(4));
                    int ordinary = tags.ContainsKey($"[growtype {first + 1}]") ? 10 * (101 + first) : 0;
                    int awakened = second == 0 ? ordinary : first == 0 ? 0 : 10 * (first * 10 + second);
                    Check(Mp(15) - Mp(14) == 1010 && Mp(16) - Mp(15) == ordinary
                        && Mp(50) - Mp(49) == ordinary && Mp(51) - Mp(50) == awakened,
                        $"profession {job} reads the published ordinary and awakened MP for {first}/{second}");
                }
                var role = original with { Character = original.Character with { Job = job, GrowType = 0x21 } };
                int exp = NativeCharacterInitialData.LevelExperience(source, 51);
                var updatedRole = NativeExperience.Add(role, exp, template, changed.Resources.Archive);
                var retainedRole = NativeExperience.Add(role, exp, old.Resources.Templates[job], old.Resources.Archive);
                int initialMp = BinaryPrimitives.ReadInt32LittleEndian(template.StatBytes.AsSpan(4));
                Check(updatedRole.Character.Level == 51 && BinaryPrimitives.ReadInt32LittleEndian(updatedRole.State.Stats.AsSpan(4))
                    == initialMp + 14 * 1010 + 35 * 1020 + 120 && !updatedRole.State.Stats.SequenceEqual(retainedRole.State.Stats),
                    $"profession {job} experience award uses growth from its own PVF generation");
            }
            const int repairItemId = 102000001;
            var repairDefinition = NativeItemCatalog.For(old.Resources.Archive).Get(repairItemId);
            var damaged = NativeItemFactory.Standalone.CreateDefault(repairDefinition, 1, 9) with { Attributes = 0, Durability = 0 };
            using var repairLease = dungeonSession.Acquire();
            var oldRepairRules = NativeTownEconomyRules.For(repairLease.Resources.Archive);
            int beforeRepair = oldRepairRules.RepairPrice(damaged, repairDefinition, original.Character.Level);
            var changedRepairDefinition = NativeItemCatalog.For(changed.Resources.Archive).Get(repairItemId);
            var newRepairRules = NativeTownEconomyRules.For(changed.Resources.Archive);
            long fullRepair = (long)changedRepairDefinition.RepairPrice * ((long)changedRepairDefinition.Grade + 5) / 10;
            int expectedRepair = (int)((double)fullRepair / changedRepairDefinition.Durability * changedRepairDefinition.Durability * 2);
            Check(repairLease.Resources.Generation == 1 && fullRepair > 0
                && newRepairRules.RepairPrice(damaged, changedRepairDefinition, original.Character.Level) == expectedRepair
                && beforeRepair < fullRepair && oldRepairRules.RepairPrice(damaged, repairDefinition,
                    original.Character.Level) == beforeRepair,
                "published repair tables apply the new integer rates while the pinned generation retains its original price");
            var isolatedQuestOwner = original with { State = original.State with { ActiveQuests = [new(0, 201, 1)] } };
            var beforeQuestClear = NativeQuestClearRewards.Generate(isolatedQuestOwner, 1, 0, old.Resources.Archive, new(17, 1));
            var afterQuestClear = NativeQuestClearRewards.Generate(isolatedQuestOwner, 1, 0, changed.Resources.Archive, new(17, 1));
            Check(beforeQuestClear.Items.Length == 0 && afterQuestClear.Items.Single().Item is { ItemId: 8474, Count: 2 }
                && old.Resources.Quests.Find(201)!.ClearRewards.Length == 0 && changed.Resources.Quests.Find(201)!.ClearRewards.Single().Attempts == 2,
                "a real live PVF generation update reaches native quest clear-item generation while old cached quest rules remain unchanged");
            Check(ReferenceEquals(old.Resources.Maps, NativeMapCatalog.For(old.Resources.Archive))
                && ReferenceEquals(changed.Resources.Maps, NativeMapCatalog.For(changed.Resources.Archive))
                && !ReferenceEquals(old.Resources.Maps, changed.Resources.Maps),
                "map readers share one catalog per archive and a published update has a separate catalog");
            Check(changed.Resources.Tutorial.KillRules.MaximumOrdinaryDropsPerMap == 1
                && changed.Resources.Tutorial.KillRules.MaximumForMap(61022) == 2
                && changed.Resources.Tutorial.KillRules.MaximumForMap(61023) == 1,
                "real PVF map exceptions override the updated global ordinary-kill limit while other tutorial maps use that generation's global limit");
            var oldKills = new TutorialRun(old.Resources.Tutorial, 4000,
                monsterDrops: NativeTutorialMonsterDropGenerator.For(old.Resources.Archive));
            var newKills = new TutorialRun(changed.Resources.Tutorial, 4000,
                monsterDrops: NativeTutorialMonsterDropGenerator.For(changed.Resources.Archive));
            oldKills.FinishLoading(); newKills.FinishLoading();
            var unclearedMove = new Native85Server.Protocol.TutorialMoveMapRequest(1, 0, 0);
            Check(oldKills.Current.EnemiesRemaining > 0 && oldKills.ValidateMove(unclearedMove) == 20
                && newKills.Current.EnemiesRemaining > 0 && newKills.ValidateMove(unclearedMove) == 0,
                "an updated dungeon's move-map-even-enemy flag permits an occupied room exit while the pinned scene still requires a clear");
            foreach (var killRun in new[] { oldKills, newKills })
                foreach (ushort uid in killRun.Current.Monsters.Where(pair => pair.Value.Team == 100).Select(pair => pair.Key).ToArray())
                    Check(killRun.TryKill(new(uid, 0, 0, 0, 0, 0, 0, 0), out _), "record actual start-room enemies using pinned kill rules");
            Check(oldKills.Kills.TotalKills == 2 && newKills.Kills.TotalKills == 2 && newKills.Kills.AcceptedOrdinaryKills == 2
                && old.Resources.Tutorial.KillRules.MaximumOrdinaryDropsPerMap != 1,
                "actual room kills retain old-generation limits and consume the new map-specific override without issuing an inventory reward");
            var expContext = new NativeClearExpContext(10, 1, 1, 1, 1, 0, false);
            Check(old.Resources.Economy.BaseClearExperience(old.Resources.Dungeons.Get(1), syntheticExperience, expContext) == 1020
                && changed.Resources.Economy.BaseClearExperience(changed.Resources.Dungeons.Get(1), syntheticExperience, expContext) == 1500
                && old.Resources.Economy.RankBonus(4) == 0.2f && changed.Resources.Economy.RankBonus(4) == 0.4f,
                "actual encrypted server-parameter edits refresh the EXP calculator and rank rate while a retained run keeps its old weights");
            var goldContext = new NativeClearGoldContext(1, 1, 0, -1, 10, 2, 1);
            Check(old.Resources.ClearRewards.GoldRanges[1].Base == 19 && changed.Resources.ClearRewards.GoldRanges[1].Base == 39
                && old.Resources.Economy.GenerateClearGold(old.Resources.ClearRewards, goldContext with { RankBonusIndex = 4 }, new(1)).Single() == 26
                && changed.Resources.Economy.GenerateClearGold(changed.Resources.ClearRewards, goldContext, new(1)).Single() == 38
                && old.Resources.Economy.GenerateClearGold(changed.Resources.ClearRewards, goldContext with { RankBonusIndex = 4 }, new(1)).Single() == 55,
                "actual common gold-table edits reach both native multiplier stages independently of changed rank weights and preserve the old generation");
            Check(changed.Resources.Generation == 2 && changed.Resources.TutorialRewards.ForFlag(38).Select(item => item.Count).SequenceEqual(new[] { 3, 1 })
                && changed.Resources.TutorialRewards.ForFlag(77).Single().Count == 2
                && changed.Resources.Tutorial.Monsters.Values.SelectMany(monsters => monsters).All(monster => monster.Level == 4)
                && NativeItemCatalog.For(changed.Resources.Archive).Get(8474).StackLimit == 9,
                "one live archive update applies ScanInt reward types, repeated sections, item stack limits and monster basis level");
            var oldFactory = new NativeItemFactory(17, 1); var newFactory = new NativeItemFactory(17, 1);
            var oldBoots = oldFactory.CreateDefault(NativeItemCatalog.For(old.Resources.Archive).Get(100260012), 1, 9);
            var newBoots = newFactory.CreateDefault(NativeItemCatalog.For(changed.Resources.Archive).Get(100260012), 1, 9);
            var oldPotion = oldFactory.CreateDefault(NativeItemCatalog.For(old.Resources.Archive).Get(8474), 1, 3);
            var newPotion = newFactory.CreateDefault(NativeItemCatalog.For(changed.Resources.Archive).Get(8474), 1, 3);
            Check(oldBoots.AdditionalInfo == newBoots.AdditionalInfo && oldBoots.Durability == 20 && newBoots.Durability == 31
                && oldBoots.SealState == 0 && newBoots.SealState == 1
                && oldPotion.Durability == 0 && newPotion.Durability != 0 && newPotion.Attributes == 160,
                "real PVF endurance/sealing/period/trade-limit edits reach default item creation while equal isolated random inputs retain the same gear seed");
            var changedCatalog = NativeItemCatalog.For(changed.Resources.Archive);
            Check(!NativeItemCatalog.For(old.Resources.Archive).Get(100260012).ImpossibleUpgrade
                && NativeItemCatalog.For(old.Resources.Archive).Get(100260012).CanNormalUpgrade
                && changedCatalog.Get(100260012).ImpossibleUpgrade && !changedCatalog.Get(100260012).CanNormalUpgrade,
                "repeated actual EQU impossible-contents blocks accumulate a later upgrade prohibition without changing the retained catalog");
            var changedFarming = NativeItemFarmingRules.For(changed.Resources.Archive);
            var oldMonsterFactory = new NativeItemFactory(17, 1);
            var newMonsterFactory = new NativeItemFactory(17, 1);
            var oldMonsterGear = oldMonsterFactory.CreateMonsterEquipment(oldDamagePrototype, 0, 23207, 0,
                oldFarming.DamagedEquipmentRatio);
            var newMonsterGear = newMonsterFactory.CreateMonsterEquipment(changedCatalog.Get(12400), 0, 23207, 0,
                changedFarming.DamagedEquipmentRatio);
            // This actual free leather prototype has endurance27. Seed1 consumes
            // make_item's first libc value, then the inclusive damage draw is77.
            var changedServerTokens = changed.Resources.Archive.Tokens(server);
            var changedRatioRows = changedServerTokens.Select((token, at) => (token, at))
                .Where(pair => pair.token.Type == 5 && pair.token.Text == "[damaged equipment ratio]")
                .Select(pair => changedServerTokens[pair.at + 1]).ToArray();
            Check(oldFarming.DamagedEquipmentRatio == 100 && changedFarming.DamagedEquipmentRatio == 50
                && changedRatioRows.Length == 2 && changedRatioRows[0].EncodedType == 4 && changedRatioRows[0].Float == 25.9f
                && changedRatioRows[1].EncodedType == 4 && changedRatioRows[1].Float == 50.9f
                && oldMonsterGear.Durability == 27 && newMonsterGear.Durability == 16
                && oldMonsterGear.AdditionalInfo == newMonsterGear.AdditionalInfo
                && oldMonsterFactory.Random.NextInt31() == 1714636915
                && newMonsterFactory.Random.NextInt31() == 1714636915,
                "encrypted repeated float ratio sections use the last value with native ScanInt truncation for type1 creation while old rules retain full endurance");
            uint gradeDrawLimit = 0; int gradeDrawCalls = 0;
            int updatedGrade = changedFarming.GenerateEquipmentGrade(20, limit =>
            { gradeDrawCalls++; gradeDrawLimit = limit; return 700; });
            Check(oldFarming.DungeonMultiplier(20) == 0.4f && changedFarming.DungeonMultiplier(20) == 0.7f
                && oldFarming.GenerateEquipmentGrade(20, 400) == 23207
                && oldFarming.GenerateEquipmentGrade(20, 401) == 4006
                && changedFarming.GenerateEquipmentGrade(20, 699) == 23207
                && updatedGrade == 4006 && gradeDrawCalls == 1 && gradeDrawLimit == 4699,
                "a real multiplier update uses the native double-promoted 699 weight and inclusive 700 boundary through the RNG owner while old weights stay cached");
            var isolatedLuckContext = new NativeLuckContext([0], 0, 0);
            Check(changed.Resources.Luck.PointRate(1000000) == 27111 && old.Resources.Luck.PointRate(1000000) == 0
                && changed.Resources.Luck.RareDeduction(350, 11) == 12
                && changed.Resources.Luck.UniqueDeductions.Last().Rates.SequenceEqual(new[] { 13, 35, 57, 79 })
                && changed.Resources.Luck.DeductionGaps.Skip(3).SequenceEqual(new[] { 41, 31, 21 })
                && changed.Resources.Luck.PointPerPlayTime == 23 && changed.Resources.Luck.PlayTimeForPoint == 4,
                "repeated luck tables append complete rows while earlier matching thresholds retain precedence");
            Check(old.Resources.Luck.PointRate(0) == 3000 && changed.Resources.Luck.PointRate(0) == 2500
                && old.Resources.Luck.SelectRarity(old.Resources.ClearRewards.RarityThresholds, 987000, 2, isolatedLuckContext) == 2
                && changed.Resources.Luck.SelectRarity(changed.Resources.ClearRewards.RarityThresholds, 987000, 2, isolatedLuckContext) == 1,
                "the same isolated participant/draw follows edited PVF luck thresholds while the retained generation keeps its old rarity result");
            var oldRarePool = old.Resources.ItemDrops.ClearPool(2, 2, 20);
            var newMagicPool = changed.Resources.ItemDrops.ClearPool(2, 1, 20);
            var oldItemDraws = new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 0), (0, 10000, 0),
                (2, 10000, 100), (3, 1000000, 987000), (-1, oldRarePool.TotalWeight, 0));
            var newItemDraws = new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 0), (0, 10000, 0),
                (2, 10000, 100), (3, 1000000, 987000), (-1, newMagicPool.TotalWeight, 0));
            var isolatedItemContext = new NativeClearItemContext(20, 0, "default", 100, 1, 0, isolatedLuckContext);
            var oldGenerated = old.Resources.CreateClearRewardGenerator(oldItemDraws).GenerateItem(old.Resources.Dungeons.Get(1), isolatedItemContext);
            var newGenerated = changed.Resources.CreateClearRewardGenerator(newItemDraws).GenerateItem(changed.Resources.Dungeons.Get(1), isolatedItemContext);
            Check(oldGenerated is { Rarity: 2 } && newGenerated is { Rarity: 1 }
                && oldGenerated.ItemId != newGenerated.ItemId && oldItemDraws.Completed && newItemDraws.Completed,
                "complete native item selection changes the requested prototype after a real PVF luck edit under the same isolated random inputs");
            NativeItemGenerationRequest? GoldCard(bool free, bool blankEvent)
            {
                var draws = free
                    ? new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 0), (0, 10000, 0),
                        (2, 10000, 100), (3, 1000000, 987000), (-1, newMagicPool.TotalWeight, 0))
                    : new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 0), (0, 10000, 0));
                var selection = changed.Resources.CreateClearRewardGenerator(draws).GenerateGoldCard(
                    changed.Resources.Dungeons.Get(1), isolatedItemContext, free, blankEvent, new NativeLibcRandom(1));
                Check(draws.Completed, "gold card consumes the expected item selection draws");
                return selection;
            }
            Check(changed.Resources.ClearRewards.PcRoomCardBlankItems.Count == 0
                && changed.Resources.Dungeons.Get(1).RequiredItem == null
                && old.Resources.ClearRewards.GoldCardCreateRate > 0 && GoldCard(false, false) == null
                && GoldCard(true, false)?.ItemId == newGenerated!.ItemId
                && GoldCard(false, true) is { ItemId: 8474, CreationParameter: 3 }
                && GoldCard(true, true)?.ItemId == newGenerated.ItemId,
                "same draw uses map completion for free cards, the updated creation rate for paid cards, and the edited blank table only on a miss");
            Check(old.Resources.Dungeons.Get(1).SpecifiedClearItem(24) == -2
                && changed.Resources.Dungeons.Get(1).SpecifiedClearItem(24) == 1004
                && changed.Resources.Dungeons.Get(1).SpecifiedClearItem(25) == 1055
                && changed.Resources.Dungeons.Get(1).SpecifiedClearItem(100) == -2,
                "an actual encrypted DGN item-list addition updates the native specified-item selector without fabricating an inventory grant");
            var oldSpecifiedDraws = new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 10000), (4, 100, 24));
            var newSpecifiedDraws = new NativeClearRewardSelfTest.ScriptedDraws((1, 10000, 10000), (4, 100, 24));
            Check(old.Resources.CreateClearRewardGenerator(oldSpecifiedDraws).GenerateItem(old.Resources.Dungeons.Get(1), isolatedItemContext) == null
                && changed.Resources.CreateClearRewardGenerator(newSpecifiedDraws).GenerateItem(changed.Resources.Dungeons.Get(1), isolatedItemContext)
                    is { ItemId: 1004, Specified: true }
                && oldSpecifiedDraws.Completed && newSpecifiedDraws.Completed,
                "new DGN specified-item settings reach the actual generation-request owner while the pinned old owner remains empty");
            var updatedParent = changed.Resources.Archive.Tokens(includeParent);
            var updatedInteger = updatedParent.Single(token => token.SourcePath == includeChild && token.SourceOffset == includedInteger.SourceOffset);
            Check(updatedInteger.Raw == includedInteger.Raw + 1
                && old.Resources.Archive.Tokens(includeParent).Single(token => token.SourcePath == includeChild
                    && token.SourceOffset == includedInteger.SourceOffset).Raw == includedInteger.Raw
                && updatedParent.Last(token => token.SourcePath == includeParent).Integer == 1
                && originalParent.Last(token => token.SourcePath == includeParent).Integer == 0,
                "an edited include changes new-generation expansion while old cached children and parent tail values remain isolated");
            var updatedDropPool = changed.Resources.ItemDrops.ClearPool(2, 1, 20);
            int gloveRow = updatedDropPool.Rows.Select((row, at) => (row, at)).Single(pair => pair.row.Item.Id == 30201).at;
            uint preceding = gloveRow == 0 ? 0 : updatedDropPool.Rows[gloveRow - 1].CumulativeWeight;
            Check(updatedDropPool.TotalWeight == oldDropPool.TotalWeight + 41
                && updatedDropPool.Rows.Count == oldDropPool.Rows.Count + 1
                && updatedDropPool.AtInclusiveDraw(preceding + 1)?.Id == 30201
                && !oldDropPool.Rows.Any(row => row.Item.Id == 30201),
                "a real encrypted PVF creation-rate edit rebuilds the weighted item pool and selection without changing the retained old pool");
            var higherLevelContext = original.Character with { Level = 60 }; // isolated eligibility calculation only
            Check(NativeItemCatalog.For(old.Resources.Archive).Get(10194).CanEquip(higherLevelContext, 13, original.State)
                && !NativeItemCatalog.For(changed.Resources.Archive).Get(10194).CanEquip(higherLevelContext, 13, original.State)
                && NativeItemCatalog.For(changed.Resources.Archive).Get(10194).MaximumLevel == 50,
                "an explicit PVF maximum-level edit overrides the EXE default and governs equipment without changing the retained reader");
            Check(old.Resources.WorldMaps.Maps[1].HasDungeon(1) && !old.Resources.WorldMaps.Maps[1].HasDungeon(3)
                && !changed.Resources.WorldMaps.Maps[1].HasDungeon(1) && changed.Resources.WorldMaps.Maps[1].HasDungeon(3)
                && old.Resources.Dungeons.Get(1).MinimumRequiredLevel == 1 && changed.Resources.Dungeons.Get(1).MinimumRequiredLevel == 4,
                "real world-map membership and dungeon admission edits refresh together without overwriting a retained generation");
            Check(old.Resources.ClearRewards.GoldCardCommission(1) == 100 && changed.Resources.ClearRewards.GoldCardCommission(1) == 77
                && old.Resources.ClearRewards.DropProbabilities["default"][0].Probability == 9000
                && changed.Resources.ClearRewards.DropProbabilities["default"][0].Probability == 3333,
                "card costs and level-specific reward probabilities follow real archive edits without resetting the selected generation");
            Check(changed.Resources.Tutorial.Maps[(1, 0)].SequenceEqual(new[] { 61022, 61023 }),
                "PVF map specifications retain every candidate instead of assuming three-integer rows");
            var currentSpawn = changed.Resources.Templates[11].Town;
            Check(currentSpawn.X == newX && currentSpawn.Y == newY && currentSpawn.GateArea == spawnTown.GateArea
                && old.Resources.Templates[11].Town == spawnTown,
                "new characters use the published float and hexadecimal gate coordinates");
            Check(old.Resources.Towns.Towns[17].CheckEntry(original) == 0
                && changed.Resources.Towns.Towns[17].CheckEntry(original) == 8,
                "edited job-specific town permission rules apply to current readers without leaking into a selected dungeon generation");
            Check(old.Resources.ExpertJobs.Level(40, 2, 250) == 2 && changed.Resources.ExpertJobs.Level(40, 2, 250) == 1,
                "professional levels follow updated PVF experience thresholds without a persisted derived level");
            var alchemist = original with { Character = original.Character with { Level = 40 },
                State = original.State with { ExpertJobType = 2, ExpertJobExperience = 250 } };
            var alchemyQuest = old.Resources.Quests.Find(173)!;
            using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={Path.Combine(directory, "native85.db")}"))
            {
                db.Open();
                using var seed = db.CreateCommand();
                seed.CommandText = "INSERT INTO charac_black_info VALUES($id,100,0,1000000)";
                seed.Parameters.AddWithValue("$id", character.Id);
                seed.ExecuteNonQuery();
                LoadedCharacter SelectBlacklist(NativePvfResources resources, long now) => store.EnterTownOnSelection(
                    account.Id, character.Id, resources.Templates[character.Job], resources.Archive,
                    resources.Towns, 86400, 156, resources.Blacklist, now);
                var relocated = SelectBlacklist(changed.Resources, 1_000_000);
                Check(relocated.State.Area == currentSpawn.GateArea && relocated.State.X == newX && relocated.State.Y == newY
                    && store.LoadCharacter(account.Id, character.Id, changed.Resources.Templates[11],
                        changed.Resources.Archive).State.X == newX,
                    "a saved character re-enters through the same published gate and persists its new position");
                const int period = 2 * 86400;
                Check(SelectBlacklist(old.Resources, 1000000 + period + 1).Character.BlacklistPoints == 100
                    && SelectBlacklist(changed.Resources, 1000000 + period).Character.BlacklistPoints == 100
                    && SelectBlacklist(changed.Resources, 1000000 + period + 1).Character is
                        { BlacklistPoints: 55, BlacklistSince: 1000000 + period }
                    && SelectBlacklist(changed.Resources, 1000000 + 3 * period + 1).Character is
                        { BlacklistPoints: 0, BlacklistSince: 0 },
                    "selection uses the published blacklist period and recovery rate, including the strict boundary and full recovery");
            }
            var expandedTargets = changed.Resources.Quests.Find(7744)!.Targets;
            var changedAdventure = changed.Resources.Quests.Find(102)!;
            var secondLevel = original with { Character = original.Character with { Level = 2 } };
            Check(old.Resources.Quests.Available(original).Any(q => q.Id == opening.Id)
                && !changed.Resources.Quests.Available(original).Any(q => q.Id == opening.Id)
                && changed.Resources.Quests.Available(secondLevel).Any(q => q.Id == opening.Id),
                "editing the opening quest level publishes the PVF and changes actual NPC offers only for the new generation");
            Check(changedAdventure is { NpcIndex: 1, MinimumLevel: 1, MaximumLevel: 78 }
                && adventure.MaximumLevel == 99,
                "the active NPC and quest level range use native ScanInt encodings in the published generation");
            foreach (byte job in old.Resources.Templates.Keys)
            {
                LoadedCharacter WithCleared(params int[] ids)
                {
                    byte[] completed = new byte[30000];
                    foreach (int id in ids) completed[id] = 1;
                    return original with { Character = original.Character with { Job = job }, State = original.State with { ClearedQuests = completed } };
                }
                var afterLinus = WithCleared(101);
                var partial = WithCleared(104);
                var alternate = WithCleared(103, 104);
                var excluded = WithCleared(101, 105);
                // The target archive lists eleven jobs for 102. Female Slayer has a separate opening chain.
                bool eligibleJob = job != 11;
                Check(adventure.BelongToWinningPower == byte.MaxValue && adventure.CanAccept(afterLinus) == eligibleJob
                    && !adventure.CanAccept(alternate) && adventure.CanAccept(excluded) == eligibleJob
                    && changedAdventure.CanAccept(afterLinus) == eligibleJob && !changedAdventure.CanAccept(partial)
                    && changedAdventure.CanAccept(alternate) == eligibleJob && !changedAdventure.CanAccept(excluded)
                    && changed.Resources.Quests.Available(alternate).Contains(changedAdventure) == eligibleJob
                    && !changed.Resources.Quests.Available(excluded).Contains(changedAdventure)
                    && !(changedAdventure with { ExcludedQuests = [30000] }).CanAccept(afterLinus),
                    $"profession {job}: Adventure Begins honors alternative prerequisite groups and the final collision list in its own PVF");
            }
            Check(targetQuest.Targets.SequenceEqual([new QuestTarget(0, 1, -1)])
                && expandedTargets.SequenceEqual([new QuestTarget(0, 1, -1), new QuestTarget(2, -1, -1), new QuestTarget(1, -1, -1)]),
                "published quest retains every target-character section and the separately specified job");
            Check(changed.Resources.Quests.Find(7744) is { RequiredExpertType: 1, RequiredExpertLevel: 7 },
                "expert-job quest thresholds use native ScanInt float truncation and hexadecimal integers");
            Check(old.Resources.Quests.Find(4805)!.Conditions[0] == 101030189
                && changed.Resources.Quests.Find(4805)!.Conditions[0] == 101040135,
                "item-index quest conditions reload with each validated PVF generation");
            Check(alchemyQuest.CanAccept(alchemist) && old.Resources.Quests.Available(alchemist).Contains(alchemyQuest)
                && !alchemyQuest.CanAccept(alchemist with {State = alchemist.State with {ExpertJobType = 1}})
                && !changed.Resources.Quests.Find(173)!.CanAccept(alchemist)
                && !changed.Resources.Quests.Available(alchemist).Any(q => q.Id == 173),
                "professional quest eligibility uses the profession and level from its own resource generation");
            Check(old.Resources.Ranks.GradeScore(98) == 90 && changed.Resources.Ranks.GradeScore(98) == 97
                && old.Resources.Ranks.TimeBonus(139000, 124000) == 0 && changed.Resources.Ranks.TimeBonus(139000, 124000) == 4,
                "rank thresholds and time bonuses reload from real PVF edits while selected old-generation rules remain intact");
            Check(old.Resources.Fatigue.WeekendBonus != 47 && changed.Resources.Fatigue.WeekendBonus == 47
                && changed.Resources.Fatigue.Maximum(100, true) == 203 && changed.Resources.Fatigue.Maximum(100, false) == 156,
                "the active PVF changes the cap only while event 87 is active");
            Check(old.Resources.CharacterNames.AllowsCreation("一一"u8.ToArray())
                && !changed.Resources.CharacterNames.AllowsCreation("一一"u8.ToArray())
                && !old.Resources.CharacterNames.HasInvalidByte("Qiao"u8.ToArray())
                && changed.Resources.CharacterNames.HasInvalidByte("Qiao"u8.ToArray())
                && !changed.Resources.CharacterNames.AllowsCreation("Qiao"u8.ToArray()),
                "new PVF generations independently change Unicode name admission and the byte filter used by the roster");
            var auction = changed.Resources.Auction;
            Check(!NativeAuctionCatalog.StackableCategory(old.Resources.Auction.Items[auctionTestItem].Category)
                && NativeAuctionCatalog.StackableCategory(auction.Items[auctionTestItem].Category)
                && old.Resources.Auction.Blocked(auctionTestItem, 101) == null
                && auction.Blocked(auctionTestItem, 100) == null
                && auction.Blocked(auctionTestItem, 101) == new NativeAuctionLimit(auctionTestItem, 100, 200)
                && auction.Blocked(auctionTestItem, 199) != null && auction.Blocked(auctionTestItem, 200) == null,
                "auction category and open-interval listing restrictions follow the acquired PVF generation");
            var asking = new Native85Server.Protocol.NativeGoldListingRequest(0, 3, auctionTestItem, 1, -1, 10, 10, new byte[9]);
            var pvpChannel = old.Resources.Channels.Single(c => c.ChannelId == 52);
            var oldManage = old.Resources.CharacterManage.Calculate([39,40,41]);
            var linusQuest = old.Resources.Quests.Find(101)!;
            var baseReward = old.Resources.QuestRewards.Calculate(linusQuest, 1);
            Check(baseReward.Experience > 0 && baseReward.Gold > 0
                && old.Resources.QuestRewards.Calculate(linusQuest, 1, 59999) == baseReward
                && old.Resources.QuestRewards.Calculate(linusQuest, 1, 200000) ==
                    (baseReward.Experience * 80 / 100, baseReward.Gold * 80 / 100)
                && changed.Resources.QuestRewards.Calculate(linusQuest, 1, 209999) == baseReward
                && changed.Resources.QuestRewards.Calculate(linusQuest, 1, 210000) ==
                    (baseReward.Experience * 79 / 100, baseReward.Gold * 79 / 100)
                && changed.Resources.QuestRewards.Calculate(linusQuest, 1, 1200000) == (0, 0),
                "quest EXP and gold use native integer thresholds, cap, and the active PVF generation");
            var newManage = changed.Resources.CharacterManage.Calculate([39,40,41]);
            Check(oldManage == new CharacterManageInfo(0,305,41) && newManage == new CharacterManageInfo(1,2905,41)
                && changed.Resources.CharacterManage.Calculate(Enumerable.Repeat((byte)85, 48)).Points == 133725
                && changed.Resources.CharacterManage.ClearExperienceRate(newManage, 40) == 0.1f
                && changed.Resources.CharacterManage.ClearExperienceRate(newManage, 41) == 0,
                "account manage points accumulate across levels, cap at the maximum rank and use the bound PVF");
            Check(old.Resources.PvpChannels.MinimumMercenaryLevel == 70 && changed.Resources.PvpChannels.MinimumMercenaryLevel == 65,
                "a fractional PVF mercenary level updates channel admission in the new generation");
            VerifyMatchingGeneration(old.Resources, changed.Resources);
            Check(old.Resources.PvpChannels.UpgradeRevision(pvpChannel) == 1 &&
                changed.Resources.PvpChannels.UpgradeRevision(pvpChannel) == 0,
                "PvP login uses the active channel-specific upgrade revision after PVF publication");
            var integratedChannel = pvpChannel with { Environment = 14 };
            int baseExp = NativeCharacterInitialData.LevelExperience(source, 70);
            Check(old.Resources.PvpChannels.CharacterDisplay(integratedChannel).RevisedExperience == baseExp
                && changed.Resources.PvpChannels.CharacterDisplay(integratedChannel).RevisedExperience == baseExp + 1
                && changed.Resources.PvpChannels.CharacterDisplay(pvpChannel with { Environment = 13 }).RevisedExperience == null,
                "level revision reads the level 70 experience in its own resource generation");
            Check(!old.Resources.PvpChannels.SuppressEquipmentUpgrades(integratedChannel)
                && changed.Resources.PvpChannels.SuppressEquipmentUpgrades(integratedChannel)
                && !changed.Resources.PvpChannels.SuppressEquipmentUpgrades(pvpChannel with { Environment = 4 }),
                "only integrated PvP channels suppress equipment upgrades when the active revision is disabled");
            var auctionLetters = new NativeAuctionLetters(directory);
            NativeGoldListingResult TryRegister(NativePvfResources resources, long second) =>
                store.RegisterGoldAuction(account.Id, character.Id, asking, resources.Templates[11], resources,
                    auctionLetters, second, "pvf-auction-limit");
            var rejected = TryRegister(changed.Resources, 101);
            Check(rejected.Restricted == new NativeAuctionLimit(auctionTestItem, 100, 200)
                && TryRegister(old.Resources, 101).Restricted == null && TryRegister(changed.Resources, 200).Restricted == null
                && store.GoldAuctionListings(account.Id, character.Id).Count == 0,
                "registration checks the PVF generation before taking any deposit or inventory");
            var updatedQuest = changed.Resources.Quests.Find(201)!;
            Check(old.Resources.Quests.Find(201)!.GivenItems[1] == 1 && updatedQuest.GivenItems[1] == 3
                && LocalStore.MissingQuestDependItems(original.State, updatedQuest.GivenItems,
                    NativeItemCatalog.For(changed.Resources.Archive)).Single() == (3080, 3),
                "a saved PVF dependency quantity changes the actual inventory grant plan without editing server code");
            var sword = original.Character with { Job = 0 };
            Check(old.Resources.Quests.Find(28)!.SelectableRewards.First(item => item.Matches(sword)).Count == 1
                && changed.Resources.Quests.Find(28)!.SelectableRewards.First(item => item.Matches(sword)).Count == 2,
                "typed job-specific selectable rewards also refresh as one immutable PVF generation");
            var run = new TutorialRun(changed.Resources.Tutorial, 1000,
                monsterDrops: NativeTutorialMonsterDropGenerator.For(changed.Resources.Archive));
            run.FinishLoading();
            var occupied = run.Current;
            Check(run.Move(new Native85Server.Protocol.TutorialMoveMapRequest(1, 0, 0)) == 0 && run.Current.MapId == 61023,
                "the production map selector skips a candidate whose PVF entrance does not accept the native invade direction");
            run.FinishLoading();
            Check(run.Move(new((byte)occupied.X, (byte)occupied.Y, 0)) == 0 && ReferenceEquals(run.Current, occupied)
                && run.Current.EnemiesRemaining > 0 && run.Kills.TotalKills == 0,
                "returning to a PVF-enabled occupied room preserves its enemies and does not credit kills");
            using var pinned = dungeonSession.Acquire();
            Check(pinned.Resources.Generation == 1 && pinned.Resources.Tutorial.BasisLevel == 1
                && pinned.Resources.TutorialRewards.ForFlag(38).Single().Count == 1,
                "a selected dungeon keeps its maps, monster rules and rewards on one generation while the world refreshes");
            Check(old.Resources.TutorialRewards.ForFlag(38).Single().Count == 1
                && NativeItemCatalog.For(old.Resources.Archive).Get(8474).StackLimit == 1000 && File.Exists(oldPath),
                "an in-flight lease remains a complete immutable old generation");
            var reloaded = store.LoadCharacter(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive);
            var updatedStarter = changed.Resources.Templates[0];
            int pendingId = store.Characters(pendingAccount.Id).Single().Id;
            var firstSelection = new LocalStore(Path.Combine(directory, "native85.db"))
                .LoadCharacter(pendingAccount.Id, pendingId, updatedStarter, changed.Resources.Archive);
            Check(firstSelection.State.Sp == 0 && firstSelection.State.Village == starterTemplate.StartTown
                && firstSelection.State.Items.Single(i => i.Location == "equipment" && i.Slot == 11).ItemId == 27600,
                "a first selection under a new PVF retains the town, equipped weapon and points granted by creation");
            var newAccount = store.Login("starter-pvf-change", 20, 1);
            Check(store.Create(newAccount, "PvfStarter"u8.ToArray(), updatedStarter) == 0,
                "create a character under the replacement starter equipment and town definition");
            var newRole = store.LoadCharacter(newAccount.Id, store.Characters(newAccount.Id).Single().Id,
                updatedStarter, changed.Resources.Archive);
            Check(newRole.State.Sp == 11 && original.State.Sp == 0
                && NativeCharacterInitialData.LevelExperience(old.Resources.Archive, 2) == 1000
                && NativeCharacterInitialData.SpAtLevelUp(old.Resources.Archive, 2) == 30,
                "creation uses the first reward by position and the old generation keeps its own level tables");
            var leveledStarter = store.TutorialLevelUp(newAccount.Id, newRole.Character.Id, updatedStarter,
                changed.Resources.Archive, NativeTutorial.LevelUpMapIdFor(updatedStarter.Job));
            var savedStarter = new LocalStore(Path.Combine(directory, "native85.db")).LoadCharacter(newAccount.Id,
                newRole.Character.Id, updatedStarter, changed.Resources.Archive);
            Check(leveledStarter.Character.Level == 2 && savedStarter.Character.Level == 2
                && savedStarter.State.Sp == 54 && savedStarter.State.Experience == 1234,
                "the tutorial commits the new second-row SP and experience threshold to the character");
            Check(starterTemplate.StartTown == 1 && updatedStarter.StartTown == 2
                && starterTemplate.StartingItems.Single(item => item.Slot == 11).ItemId == 27600
                && newRole.State.Items.Single(item => item.Location == "equipment" && item.Slot == 11).ItemId == 27601,
                "newly created characters equip the current PVF weapon and resolve the revised starting town");
            Check(BinaryPrimitives.ReadUInt32LittleEndian(original.State.Stats) == 1700
                && BinaryPrimitives.ReadUInt32LittleEndian(reloaded.State.Stats) == 2100
                && reloaded.State.Items.SequenceEqual(original.State.Items) && reloaded.Character.Id == original.Character.Id,
                "existing character derives updated PVF stats while retaining its real identity and owned inventory");
            byte activeSlot = original.State.Skills.Single(skill => skill.Id == activeSkill.Id).Slot;
            var updatedCommand = changed.Resources.Skills.Get(11, activeSkill.Id);
            Check(updatedCommand.DefaultCommand.AsSpan().SequenceEqual(new byte[] { 6 })
                && updatedCommand.CanCustomizeCommand && !old.Resources.Skills.Get(11, activeSkill.Id).CanCustomizeCommand,
                "published skill command reads the new key index and customization setting from the same generation");
            SkillCommandChange[] change = [new(activeSkill.Id, [3, 8])];
            Check(store.SetSkillCommands(account.Id, character.Id, old.Resources.Templates[11], old.Resources.Archive, change).Error == 249
                && store.SetSkillCommands(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive, change).Error == 0
                && store.LoadCharacter(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive)
                    .State.SkillCommands[activeSkill.Id].SequenceEqual(new byte[] { 3, 7 }),
                "the new PVF enables a previously restricted skill command and commits its normalized keys");
            Check(store.SetSkillCommands(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive,
                [new(activeSkill.Id, [2])]).Error == 250
                && store.LoadCharacter(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive).State.SkillCommands.Count == 0,
                "an invalid command restores defaults before later transactions");
            byte emptyQuick = checked((byte)Enumerable.Range(0, 6).Concat(Enumerable.Range(198, 6))
                .First(slot => !original.State.Skills.Any(skill => skill.Slot == slot)));
            Check(old.Resources.Skills.Get(11, activeSkill.Id).Active && !changed.Resources.Skills.Get(11, activeSkill.Id).Active
                && store.MoveSkillSlots(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive,
                    new Native85Server.Protocol.SkillMoveRequest(0, activeSlot, emptyQuick)).Error == 19,
                "a changed PVF skill type immediately governs the real slot-move owner while the retained old reader stays unchanged");
            Check(old.Resources.Skills.Get(11, activeSkill.Id).Learning.Cost(1, 2, 0, 0) == 15
                && changed.Resources.Skills.Get(11, activeSkill.Id).Learning.Cost(1, 2, 0, 0) == 7
                && changed.Resources.Skills.Get(11, activeSkill.Id).Learning.Cost(1, 3, 0, 0) == 14,
                "a real PVF cost edit refreshes the native padded point table without leaking into the retained old generation");
            var charged = store.TryEnterDungeon(account.Id, character.Id, changed.Resources.Templates[11],
                changed.Resources.Archive, changed.Resources.Tutorial, changed.Resources.Luck);
            Check(!changed.Resources.Tutorial.NoFatigue && charged?.State.Fatigue == 1 && charged.State.UsedFatigue == 1,
                "removing the PVF no-fatigue marker changes the actual persistent dungeon-entry charge");
            Check(changed.Resources.Luck.PointPerFatigue == 317 && old.Resources.Luck.PointPerFatigue != 317
                && charged!.State.LuckPoint == original.State.LuckPoint + 317,
                "each PVF-authorized fatigue charge applies the current normal-luck-point rate");
            var awarded = store.SetTutorialFlag(account.Id, character.Id, 38, changed.Resources.TutorialRewards, 1);
            Check(awarded.State.Items.Single(item => item.ItemId == 8474).Count == 4
                && awarded.State.Items.Single(item => item.ItemId == 8474).StackLimit == 9
                && awarded.RewardItems!.Single().Count == 4, "production reward persistence uses the updated PVF values");
            var duplicateFlag38 = store.SetTutorialFlag(account.Id, character.Id, 38, changed.Resources.TutorialRewards, 1);
            Check(duplicateFlag38.State.Items.Single(item => item.ItemId == 8474).Count == 4
                && duplicateFlag38.RewardItems == null,
                "a persisted tutorial completion does not grant the updated reward twice");
            var potionStack = awarded.State.Items.Single(item => item.ItemId == 8474);
            var cargoRequest = new InventoryMoveRequest(0, checked((short)potionStack.Slot), 8474, 1, 2, -1, 0, 0, 0, 0);
            Check(NativeItemCatalog.For(changed.Resources.Archive).Get(100260012).CannotStoreInCharacterCargo
                && store.MoveInventory(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive, cargoRequest).Error == 23
                && store.MoveInventory(account.Id, character.Id, old.Resources.Templates[11], old.Resources.Archive, cargoRequest)
                    is { Error: 0, DestinationSlot: 0 },
                "an updated charac cargo restriction applies to new deposits while the previous archive retains its policy");
            var takeBack = new InventoryMoveRequest(2, 0, 8474, 1, 0, -1, 0, 0, 0, 0);
            var returnedPotion = store.MoveInventory(account.Id, character.Id, changed.Resources.Templates[11], changed.Resources.Archive, takeBack);
            Check(returnedPotion.Error == 0 && returnedPotion.Loaded.State.Items.Single(item => item.ItemId == 8474)
                is { Location: "main", Count: 4, StackLimit: 9 },
                "a newly restricted item already in cargo can be withdrawn under the current stack policy");
            var goldPickup = store.PickupMonsterGold(account.Id, character.Id, changed.Resources.Templates[11],
                changed.Resources.Archive, 3000);
            Check(goldPickup.Error == 0 && goldPickup.Gained == 2001 && goldPickup.Loaded.State.Money == 2001
                && NativeGoldLimits.Load(pinned.Resources.Archive).AtLevel(1) == 100000,
                "gold pickup uses the truncated PVF amount within the native 100-pair block while pinned readers retain the old limit");
        }
        old.Dispose();
        Check(File.Exists(oldPath), "a dungeon lease retains its generation after the original request ends");
        Parallel.For(0, 16, _ =>
        {
            using var request = dungeonSession.Acquire();
            Check(request.Resources.Generation == 1 && request.Resources.Archive.Tokens(dungeon).Count > 0,
                "concurrent requests read the retained dungeon archive");
        });
        holdCleanup = true;
        try
        {
            dungeonSession.LeaveDungeon();
            using var refreshed = dungeonSession.Acquire();
            Check(refreshed.Resources.Generation == 2 && File.Exists(refreshed.Resources.Archive.Path)
                && File.Exists(oldPath) && runtime.DeferredSnapshotCleanupCount == 1,
                "archive close failure after release leaves the active snapshot intact");
        }
        finally { holdCleanup = false; }
        using (var refreshed = dungeonSession.Acquire())
            Check(refreshed.Resources.Generation == 2 && !File.Exists(oldPath),
                "the next acquisition reclaims the retired snapshot");
        long length = new FileInfo(live).Length;
        DateTime modified = File.GetLastWriteTimeUtc(live);
        DateTime created = File.GetCreationTimeUtc(live);
        // Preserve size and timestamp to ensure the directory/header revision
        // detects real edits instead of relying only on file metadata.
        BinaryPrimitives.WriteUInt32LittleEndian(script.AsSpan(serverTokens[tutorialCountAt].SourceOffset + 1),
            BitConverter.SingleToUInt32Bits(5.75f));
        NativePvfFixture.Write(source, update, replacements);
        File.SetCreationTimeUtc(update, created);
        File.SetLastWriteTimeUtc(update, modified);
        File.Move(update, live, true);
        Check(new FileInfo(live).Length == length && File.GetCreationTimeUtc(live) == created
            && File.GetLastWriteTimeUtc(live) == modified, "replacement preserves size, creation and write timestamps");
        string racingUpdate = Path.Combine(directory, "racing-update.pvf");
        File.WriteAllBytes(racingUpdate, [0]);
        changeSourceAfterParse = () =>
        {
            File.Move(live, update);
            File.Move(racingUpdate, live);
        };
        bool rejectedRacingUpdate = false;
        try { using var unexpected = runtime.Acquire(); }
        catch (InvalidDataException error)
        { rejectedRacingUpdate = error.Message.Contains("解析期间再次改变", StringComparison.Ordinal); }
        Check(changeSourceAfterParse == null && rejectedRacingUpdate,
            "a different source digest after parsing prevents candidate publication");
        File.Move(update, live, true);
        using (var third = runtime.Acquire())
        {
            Check(third.Resources.Generation == 3 && third.Resources.TutorialRewards.ForFlag(38).Select(item => item.Count).SequenceEqual(new[] { 5, 1 }),
                "an edited archive with preserved length and timestamp invalidates all related cached readers");
            Check(third.Resources.Tutorial.StartMaps.SequenceEqual(new[] { 61022 }), "start map is discovered from PVF dungeon/greed/start-area ownership");
        }
        using var fallback = new NativePvfRuntime(live, forceContentHashForTest: true,
            snapshotTempRootForTest: Path.Combine(directory, "pvf-snapshots"));
        using (var first = fallback.Acquire())
            Check(first.Resources.TutorialRewards.ForFlag(38).Select(item => item.Count).SequenceEqual(new[] { 5, 1 }),
                "fallback independently reads the latest resources");
        long fallbackReads = fallback.ContentHashReadCount;
        using (var same = fallback.Acquire())
            Check(!fallback.UsesLocalFileIdentityCache && fallback.ContentHashReadCount == fallbackReads + 1,
                "fallback proves freshness by hashing every acquisition");
        // Alter a referenced .mob past the directory, preserving both metadata
        // and the entire first 4096 bytes. Header-only revision detection misses
        // this actual in-place edit and incorrectly serves stale game rules.
        byte[] header = new byte[4096];
        using (var read = File.OpenRead(live)) read.ReadExactly(header);
        string monster = old.Resources.Tutorial.MonsterResources.Values.First();
        long corruptAt;
        byte originalByte;
        using (var write = new FileStream(live, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new BinaryReader(write))
        {
            uint guidLength = reader.ReadUInt32();
            write.Position += guidLength + 4;
            uint treeLength = reader.ReadUInt32();
            corruptAt = write.Position + 8 + treeLength + source.Entries[monster].Offset;
            write.Position = corruptAt;
            originalByte = reader.ReadByte();
            write.Position = corruptAt;
            write.WriteByte((byte)(originalByte ^ 1));
        }
        File.SetLastWriteTimeUtc(live, modified);
        using (var read = File.OpenRead(live))
        {
            byte[] unchangedHeader = new byte[4096]; read.ReadExactly(unchangedHeader);
            Check(header.SequenceEqual(unchangedHeader) && new FileInfo(live).Length == length,
                "body-only corruption preserves the complete old header and size");
        }
        bool rejectedBody = false;
        try { using var stale = runtime.Acquire(); }
        catch (InvalidDataException) { rejectedBody = true; }
        Check(rejectedBody, "the next acquisition rejects a corrupted referenced entry with unchanged size and timestamps");
        using (var write = new FileStream(live, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        { write.Position = corruptAt; write.WriteByte(originalByte); }
        File.SetLastWriteTimeUtc(live, modified);
        using (var repairedBody = runtime.Acquire())
            Check(repairedBody.Resources.Generation == 3, "repairing an in-place body edit restores the valid current generation");
        File.WriteAllBytes(update, [0]); File.Move(update, live, true);
        RejectCandidate("原生 PVF 数据被截断");
        NativePvfFixture.Write(source, update, replacements); File.Move(update, live, true);
        using (var repaired = runtime.Acquire())
            Check(repaired.Resources.Generation == 3, "byte-identical restoration recovers without a duplicate generation");
        using var beforeShopChanges = runtime.Acquire();
        const string shopRestrictions = "etc/newcashshop_restrict.etc";
        // All tokens and CRCs are valid. Reject the business date before publication.
        var restrictionTokens = source.Tokens(shopRestrictions);
        int restrictionStart = Enumerable.Range(0, restrictionTokens.Count)
            .First(index => restrictionTokens[index].Text is "[account restrict]" or "[character restrict]"
                && index + 5 < restrictionTokens.Count && restrictionTokens[index + 5].Type == 2);
        var invalidDate = NativePvfFixture.ChangeToken(source, shopRestrictions,
            restrictionTokens[restrictionStart + 5], 13);
        NativePvfFixture.Write(source, update, new Dictionary<string, byte[]>
        {
            [shopRestrictions] = invalidDate
        });
        File.Move(update, live, true);
        bool refusedShop = false;
        try { using var rejected = runtime.Acquire(); }
        catch (InvalidDataException error) { refusedShop = error.InnerException is ArgumentOutOfRangeException; }
        Check(refusedShop, "malformed checkout configuration prevents candidate publication");
        long parsesBeforeRetry = runtime.ParseAttemptCount;
        bool refusedAgain = false;
        try { using var rejected = runtime.Acquire(); }
        catch (InvalidDataException) { refusedAgain = true; }
        Check(refusedAgain && runtime.ParseAttemptCount == parsesBeforeRetry,
            "repeated requests reject identical malformed content without parsing it again");
        byte[]? utcUnderflow = null;
        uint[] underflowDate = [1, 1, 1, 0];
        for (int part = 0; part < underflowDate.Length; part++)
            utcUnderflow = NativePvfFixture.ChangeToken(source, shopRestrictions,
                restrictionTokens[restrictionStart + 4 + part], underflowDate[part], utcUnderflow);
        RejectConfiguration(shopRestrictions, utcUnderflow!, "商城商品");
        const string questParameters = "n_quest/questparameter.etc";
        const string characterList = "character/character.lst";
        const string emoticonList = "chatemoticon/chatemoticon.lst";
        string characterScript = CharacterTemplates.Load(source)[11].Resource;
        var characterTokens = source.Tokens(characterScript);
        int initialAt = NativePvfSections.FindUnique(characterTokens, characterScript, "[initial value]");
        const string missingCharacterScript = "character/[initial value]";
        Check(!source.Entries.ContainsKey(missingCharacterScript), "missing script fixture has no matching archive entry");
        NativePvfFixture.Write(source, update, new Dictionary<string, byte[]>
        {
            [characterList] = NativePvfFixture.ChangeToken(source, characterList,
                source.Tokens(characterList)[1], characterTokens[initialAt].Raw)
        });
        File.Move(update, live, true);
        RejectCandidate(missingCharacterScript);
        var initialStats = characterTokens.Skip(initialAt + 1)
            .TakeWhile(token => token.Type != 5 || token.Text?.StartsWith("[growtype ", StringComparison.Ordinal) != true)
            .ToArray();
        int hpAt = NativePvfSections.FindUnique(initialStats, characterScript, "[HP MAX]") + 1;
        int awakeningGrant = Enumerable.Range(initialAt + initialStats.Length + 1,
                characterTokens.Count - initialAt - initialStats.Length - 2)
            .First(index => characterTokens[index].Type == 5 && characterTokens[index].Text == "[awakening skill]"
                && characterTokens[index + 1].Type == 2);
        var weightTokens = source.Tokens(server);
        int rarityStart = NativePvfSections.FindUnique(weightTokens, server, "[drop upgrade rarity]");
        int weightStart = Enumerable.Range(rarityStart + 1, weightTokens.Count - rarityStart - 1)
            .First(index => index + 4 < weightTokens.Count && weightTokens[index].Type is 6 or 7
                && Enumerable.Range(index + 1, 4).All(field => weightTokens[field].Type == 2));
        byte[] oversizedWeights = NativePvfFixture.ChangeToken(source, server, weightTokens[weightStart + 2], int.MaxValue);
        oversizedWeights = NativePvfFixture.ChangeToken(source, server, weightTokens[weightStart + 4], 1, oversizedWeights);
        RejectConfiguration(characterList,
            NativePvfFixture.ChangeToken(source, characterList, source.Tokens(characterList)[0], 256), "256");
        RejectConfiguration(characterScript,
            NativePvfFixture.ChangeTokenType(source, characterScript, initialStats[hpAt], 2, 300000000), "[HP MAX]");
        RejectConfiguration(characterScript,
            NativePvfFixture.ChangeToken(source, characterScript, characterTokens[awakeningGrant + 1], 256), "[awakening skill]");
        RejectConfiguration(starterTemplate.Resource, NativePvfFixture.AppendCopiedSection(source, starterTemplate.Resource,
            starterTag, [], source.Read(starterTemplate.Resource)), starterTag);
        RejectConfiguration(starterTemplate.Resource, NativePvfFixture.AppendNumericSetting(source, starterTemplate.Resource,
            "[start town]", 2, 0), "[start town]");
        RejectConfiguration(spPath, source.Read(spPath)[..spRows[firstSpRow + 4].SourceOffset], spPath);
        RejectConfiguration(experiencePath, source.Read(experiencePath)[..experienceRows[70].SourceOffset], experiencePath);
        const byte enhancedSkillId = 210;
        Check(!old.Resources.Templates[11].Skills.Any(skill => skill.Id == enhancedSkillId),
            "prerequisite fixture uses a non-starter skill");
        var enhancedSkill = old.Resources.Skills.Get(11, enhancedSkillId);
        var jobSkillLists = NativeCharacterInitialData.Index(source, "skill/skilllist.lst");
        var jobSkills = NativeCharacterInitialData.Index(source, "skill/" + jobSkillLists[11]);
        int unknownPrerequisite = Enumerable.Range(1, byte.MaxValue).First(id => !jobSkills.ContainsKey(id));
        RejectConfiguration(enhancedSkill.Resource,
            NativePvfFixture.ChangeAfter(source, enhancedSkill.Resource, "[pre required skill]", 1, (uint)unknownPrerequisite),
            $"前置技能 {unknownPrerequisite}");
        RejectConfiguration(questParameters,
            NativePvfFixture.AppendNumericSetting(source, questParameters, "[difficulty]", 2, 0), "[difficulty]");
        const string premium = "etc/premiumlist_new.etc";
        int registered = NativeCeraCatalog.For(beforeShopChanges.Resources.Archive).PremiumItems.First();
        byte[] duplicate = source.Read(premium);
        for (int i = 0; i < 2; i++)
        {
            duplicate = NativePvfFixture.AppendNumericSetting(source, premium, "[item]", 2, (uint)registered, duplicate);
            duplicate = NativePvfFixture.AppendCopiedSection(source, premium, "[/item]", [], duplicate);
        }
        RejectConfiguration(premium, duplicate, "重复注册");
        Check(NativeCeraCatalog.For(beforeShopChanges.Resources.Archive).PremiumItems.Contains(registered),
            "a rejected premium table leaves a bound resource generation usable");
        beforeShopChanges.Dispose();
        RejectConfiguration(amplifyItem, NativePvfFixture.ChangeToken(source, amplifyItem, ampTokens[investAt + 3], 0), "赋予材料");
        RejectConfiguration(auctionItems, NativePvfFixture.ChangeToken(source, auctionItems, itemRows[auctionCategoryAt], 65536),
            "字段宽度");
        RejectConfiguration(goldLimits, NativePvfFixture.ChangeTokenType(source, goldLimits,
            limitTokens[limitStart + 1], 4, BitConverter.SingleToUInt32Bits(float.NaN)), goldLimitSection);
        RejectConfiguration(upgradeTable, NativePvfFixture.ChangeTokenType(source, upgradeTable,
            upgradeTokens[firstUpgradeRate], 4, BitConverter.SingleToUInt32Bits(float.NaN)), upgradeRepairTag);
        RejectConfiguration(server, oversizedWeights, "权重总和");
        RejectConfiguration(server, NativePvfFixture.AppendCopiedSection(source, server, "[luck point deduction rare]",
            [new(2, 902, null), new(2, 350, null)], source.Read(server)), "[luck point deduction rare]");
        RejectConfiguration(emoticonList,
            NativePvfFixture.ChangeToken(source, emoticonList, source.Tokens(emoticonList)[0], 65536), "65536");
        int versionValue = Enumerable.Range(0, serverTokens.Count)
            .Last(i => serverTokens[i].Type == 5 && serverTokens[i].Text == "[script version]") + 1;
        RejectConfiguration(server, NativePvfFixture.ChangeTokenType(source, server, serverTokens[versionValue],
            4, BitConverter.SingleToUInt32Bits(float.NaN)), "[script version]");
        var startMapTokens = source.Tokens(startMapResource);
        int monsterAt = NativePvfSections.FindUnique(startMapTokens, startMapResource, "[monster]") + 1;
        var firstMonster = startMapTokens[monsterAt];
        var nextMonster = startMapTokens[monsterAt + 10];
        Check(firstMonster.SourcePath == startMapResource && nextMonster.SourcePath == startMapResource
            && nextMonster.SourceOffset - firstMonster.SourceOffset == 50,
            "monster count fixture uses one complete inline record");
        byte[] originalMap = source.Read(startMapResource);
        byte[] monsterRow = originalMap[firstMonster.SourceOffset..nextMonster.SourceOffset];
        byte[] oversizedMap = [..originalMap.AsSpan(0, firstMonster.SourceOffset),
            ..Enumerable.Repeat(monsterRow, byte.MaxValue + 1).SelectMany(row => row),
            ..originalMap.AsSpan(nextMonster.SourceOffset)];
        RejectConfiguration(startMapResource, oversizedMap, "START_MAP monster count limit");

        void RejectConfiguration(string resource, byte[] content, string diagnostic)
        {
            NativePvfFixture.Write(source, update, new Dictionary<string, byte[]> { [resource] = content });
            File.Move(update, live, true);
            RejectCandidate(resource, diagnostic);
        }

        void RejectCandidate(string context, string? diagnostic = null)
        {
            long before = runtime.ParseAttemptCount;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string? reason = null;
                try { using var unexpected = runtime.Acquire(); }
                catch (InvalidDataException error) { reason = error.Message; }
                Check(reason != null && reason.Contains(context, StringComparison.OrdinalIgnoreCase)
                    && (diagnostic == null || reason.Contains(diagnostic, StringComparison.Ordinal))
                    && runtime.ParseAttemptCount == before + 1,
                    $"reject and remember the invalid configuration for {context}, reason: {reason ?? "candidate accepted"}");
            }
        }
        NativePvfFixture.Write(source, update, replacements);
        File.Move(update, live, true);
        string activeSnapshot;
        using (var recoveredShop = runtime.Acquire())
        {
            Check(recoveredShop.Resources.Generation == 3, "repairing checkout configuration restores the last valid content");
            activeSnapshot = recoveredShop.Resources.Archive.Path;
        }
        holdCleanup = true;
        try
        {
            runtime.Dispose();
            Check(runtime.DeferredSnapshotCleanupCount == 1 && File.Exists(activeSnapshot),
                "shutdown retains ownership when its archive has not closed");
        }
        finally { holdCleanup = false; }
        runtime.Dispose();
        Check(runtime.DeferredSnapshotCleanupCount == 0 && !File.Exists(activeSnapshot),
            "shutdown retries the archive close and then deletes the snapshot");
        File.Delete(live);
        Console.WriteLine("PASS live PVF generations, real encrypted archive mutation, cache invalidation, old-reader isolation and invalid-update rejection");
        VerifyNestedIncludes(source, Path.Combine(directory, "nested-includes.pvf"));
        NativeChannelReadinessSelfTest.Run(source, Path.Combine(directory, "channel-readiness")).GetAwaiter().GetResult();
    }

    private static void VerifyRepeatedMapSections(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        var originalScene = NativeTutorial.Load(source, 11);
        var originalMaps = NativeMapCatalog.For(source);
        int mapId = originalScene.Monsters.First(pair => pair.Value.Length > 1
            && !originalScene.StartMaps.Contains(pair.Key) && originalMaps.Entrances[pair.Key].Length > 0).Key;
        string resource = "map/" + NativeCharacterInitialData.Index(source, "map/map.lst")[mapId];
        var tokens = source.Tokens(resource);
        int monsterAt = NativePvfSections.FindUnique(tokens, resource, "[monster]");
        int dungeonAt = NativePvfSections.FindUnique(tokens, resource, "[dungeon]");
        int greedAt = NativePvfSections.FindUnique(tokens, resource, "[greed]");
        var dungeonRows = tokens.Skip(dungeonAt + 1).TakeWhile(token => token.Type == 2).ToArray();
        var greedRows = tokens.Skip(greedAt + 1).TakeWhile(token => token.Type != 5).ToArray();
        var row = tokens.Skip(monsterAt + 1).Take(10).ToArray();
        if (dungeonRows.Length == 0 || greedRows.Length == 0 || row.Length != 10 || row.Any(token => token.EncodedType == 0))
            throw new InvalidDataException($"PVF fixture cannot copy a complete monster row from {resource}.");

        byte[] changedMap = NativePvfFixture.AppendCopiedSection(source, resource, "[dungeon]",
            dungeonRows, source.Read(resource));
        changedMap = NativePvfFixture.AppendCopiedSection(source, resource, "[monster]", row, changedMap);
        changedMap = NativePvfFixture.AppendCopiedSection(source, resource, "[greed]", greedRows, changedMap);
        string path = Path.Combine(directory, "Script.pvf");
        NativePvfFixture.Write(source, path, new Dictionary<string, byte[]> { [resource] = changedMap });
        using var changed = new NativePvfArchive(path);
        var maps = NativeMapCatalog.For(changed);
        Check(maps.DungeonIds(mapId).SequenceEqual(dungeonRows.Select(token => token.Integer)),
            "a later PVF [dungeon] section replaces the earlier map membership");
        Check(maps.Entrances[mapId].SequenceEqual(originalMaps.Entrances[mapId]),
            "a later PVF [greed] section replaces the earlier movement directions");

        var dungeon = NativeDungeonCatalog.For(changed).Get(originalScene.DungeonId);
        var maze = dungeon.Mazes.Single(value => value.Index == originalScene.MazeIndex);
        var parsed = NativeDungeonSceneLoader.Load(changed, originalScene.Job, dungeon, maze,
            (originalScene.StartX, originalScene.StartY), (originalScene.BossX, originalScene.BossY), maps);
        var replacement = parsed.Monsters[mapId];
        Check(replacement is [{ SpawnOrder: 0, Team: 100 }]
            && replacement[0].Id == row[0].Integer && originalScene.Monsters[mapId].Length > 1,
            $"a later PVF [monster] section replaces the actual scene map's earlier spawn table (map={mapId}, old={originalScene.Monsters[mapId].Length}, new={replacement.Length}, expectedId={row[0].Integer}, actualId={replacement.FirstOrDefault()?.Id})");
        Console.WriteLine("PASS native repeated dungeon/map monster sections replace prior PVF values");
    }

    private static void VerifySnapshotDirectoryOwnership(NativePvfArchive source, string directory)
    {
        Directory.CreateDirectory(directory);
        string root = Path.Combine(directory, "native85-pvf-runtime");
        Directory.CreateDirectory(root);
        string live = Path.Combine(directory, "Script.pvf");
        NativePvfFixture.Write(source, live, new Dictionary<string, byte[]>());

        string abandonedDirectory = MakeOwnedDirectory(root);
        string abandonedSnapshot = Path.Combine(abandonedDirectory, "snapshot-" + Guid.NewGuid().ToString("N") + ".pvf");
        File.WriteAllBytes(abandonedSnapshot, [1, 2, 3]);

        string preservedDirectory = MakeOwnedDirectory(root);
        string preservedSnapshot = Path.Combine(preservedDirectory, "snapshot-" + Guid.NewGuid().ToString("N") + ".pvf");
        string unknownFile = Path.Combine(preservedDirectory, "operator-note.txt");
        File.WriteAllBytes(preservedSnapshot, [4, 5, 6]);
        File.WriteAllText(unknownFile, "keep");
        string unownedDirectory = Path.Combine(root, "instance-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(unownedDirectory);
        string unownedFile = Path.Combine(unownedDirectory, "operator-data.pvf");
        File.WriteAllBytes(unownedFile, [7, 8, 9]);
        string legacyFlatSnapshot = Path.Combine(root, "native85-pvf-" + Guid.NewGuid().ToString("N") + ".pvf");
        File.WriteAllBytes(legacyFlatSnapshot, [10, 11, 12]);

        using var first = new NativePvfRuntime(live, snapshotTempRootForTest: root);
        using var firstReader = first.Acquire();
        string firstDirectory = Directory.GetParent(firstReader.Resources.Archive.Path)!.FullName;
        Check(File.Exists(firstReader.Resources.Archive.Path), "the first runtime owns its active snapshot");
        if (OperatingSystem.IsWindows())
        {
            Check(!File.Exists(abandonedSnapshot) && !Directory.Exists(abandonedDirectory),
                "a later runtime reclaims only a stale instance with a valid released owner lock");
            Check(!File.Exists(preservedSnapshot) && File.Exists(unknownFile) && Directory.Exists(preservedDirectory),
                "an abandoned owner loses only its named snapshot while unknown data remains");
            Check(File.Exists(unownedFile), "a directory without a valid ownership record is untouched");
        }
        Check(File.Exists(legacyFlatSnapshot), "legacy flat temporary snapshots are never swept");

        using var second = new NativePvfRuntime(live, snapshotTempRootForTest: root);
        using var secondReader = second.Acquire();
        string secondSnapshot = secondReader.Resources.Archive.Path;
        string secondDirectory = Directory.GetParent(secondSnapshot)!.FullName;
        if (OperatingSystem.IsWindows())
            Check(File.Exists(firstReader.Resources.Archive.Path), "a concurrent runtime does not reclaim a live owner's snapshot");

        second.Dispose();
        Check(File.Exists(secondSnapshot), "disposing a runtime keeps its snapshot until the last reader releases it");
        secondReader.Dispose();
        if (OperatingSystem.IsWindows())
            Check(!Directory.Exists(secondDirectory), "the last reader releases the owned temporary directory");

        first.Dispose();
        Check(File.Exists(firstReader.Resources.Archive.Path), "the first live reader pins its snapshot beyond runtime disposal");
        firstReader.Dispose();
        if (OperatingSystem.IsWindows())
            Check(!Directory.Exists(firstDirectory), "the final reader releases the remaining owned directory");
        Check(File.Exists(unknownFile) && File.Exists(unownedFile) && File.Exists(legacyFlatSnapshot),
            "owned cleanup preserves unknown, unowned and legacy flat files");

        if (OperatingSystem.IsWindows())
        {
            string contendedRoot = Path.Combine(directory, "contended-root");
            Directory.CreateDirectory(contendedRoot);
            string pendingDirectory = MakeOwnedDirectory(contendedRoot);
            string pendingSnapshot = Path.Combine(pendingDirectory, "snapshot-" + Guid.NewGuid().ToString("N") + ".pvf");
            File.WriteAllBytes(pendingSnapshot, [13, 14, 15]);
            string firstInstanceDirectory;
            using (var sweepLock = new FileStream(Path.Combine(contendedRoot, ".sweep.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None))
            using (var busy = new NativePvfRuntime(live, snapshotTempRootForTest: contendedRoot))
            {
                using var lease = busy.Acquire();
                firstInstanceDirectory = Directory.GetParent(lease.Resources.Archive.Path)!.FullName;
                Check(File.Exists(pendingSnapshot), "a concurrent startup skips orphan sweeping without failing acquisition");
                busy.Dispose(); lease.Dispose();
            }
            using (var retry = new NativePvfRuntime(live, snapshotTempRootForTest: contendedRoot))
            using (var lease = retry.Acquire())
                Check(!File.Exists(pendingSnapshot) && !Directory.Exists(pendingDirectory)
                    && !Directory.Exists(firstInstanceDirectory),
                    "the next exclusive sweeper reclaims the abandoned instance and deferred cleanup");

            int archiveCloseCount = 0;
            using var blocked = new NativePvfRuntime(live, closeResourcesForTest: resources =>
            {
                archiveCloseCount++;
                resources.Dispose();
            }, snapshotTempRootForTest: contendedRoot);
            string blockedSnapshot;
            using (var lease = blocked.Acquire()) blockedSnapshot = lease.Resources.Archive.Path;
            string blockedDirectory = Directory.GetParent(blockedSnapshot)!.FullName;
            using (var blocker = new FileStream(blockedSnapshot, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                blocked.Dispose();
                Check(archiveCloseCount == 1 && File.Exists(blockedSnapshot)
                    && blocked.DeferredSnapshotCleanupCount == 1,
                    "a deletion failure queues only the file after closing its archive");
                using var releasedOwner = new FileStream(Path.Combine(blockedDirectory, "owner.lock"), FileMode.Open,
                    FileAccess.ReadWrite, FileShare.None);
            }
            using (var retry = new NativePvfRuntime(live, snapshotTempRootForTest: contendedRoot))
            using (var lease = retry.Acquire())
                Check(!Directory.Exists(blockedDirectory) && archiveCloseCount == 1,
                    "the next sweep removes a deferred file after shutdown released its ownership lock");
            blocked.Dispose();
            Check(blocked.DeferredSnapshotCleanupCount == 0 && archiveCloseCount == 1,
                "retrying cleanup recognizes the removed directory without closing the archive again");
            Console.WriteLine("PASS PVF archive closure and blocked snapshot deletion are cleaned independently");
        }
        Console.WriteLine("PASS owned PVF snapshot directories reclaim stale files without deleting active, unknown or legacy files");

        static string MakeOwnedDirectory(string root)
        {
            Guid owner = Guid.NewGuid();
            string owned = Path.Combine(root, "instance-" + owner.ToString("N"));
            Directory.CreateDirectory(owned);
            byte[] marker = [.. "Native85PVFSnapshot/1\n"u8,
                .. Encoding.ASCII.GetBytes(owner.ToString("N"))];
            File.WriteAllBytes(Path.Combine(owned, "owner.lock"), marker);
            return owned;
        }
    }

    private static void VerifyNestedIncludes(NativePvfArchive source, string path)
    {
        const string root = "equipment/character/swordman/avatar/face/601570061.equ";
        const string middle = "equipment/character/swordman.lay";
        const string leaf = "equipment/character/fighter/weapon/boxglove/bglove_aprrentice.equ";
        byte[] middlePath = Encoding.ASCII.GetBytes(middle.Replace('/', '\\'));
        byte[] leafPath = Encoding.ASCII.GetBytes(leaf + "\0unused suffix");
        string maximumText = new string('a', 1021) + "\u53F0";
        byte[] longText = Encoding.GetEncoding(950).GetBytes(maximumText + "suffix");
        using var table = new MemoryStream();
        using (var writer = new BinaryWriter(table, Encoding.ASCII, leaveOpen: true))
        {
            const int shiftedOrigin = 4 * sizeof(int) + 7;
            writer.Write(3);
            writer.Write(shiftedOrigin);
            writer.Write(shiftedOrigin + middlePath.Length);
            writer.Write(shiftedOrigin + middlePath.Length + leafPath.Length);
            writer.Write(shiftedOrigin + middlePath.Length + leafPath.Length + longText.Length);
            writer.Write(middlePath);
            writer.Write(leafPath);
            writer.Write(longText);
            writer.Write("PAD"u8);
        }
        byte[] stringTable = table.ToArray();
        NativePvfFixture.Write(source, path, new Dictionary<string, byte[]>
        {
            ["stringtable.bin"] = stringTable,
            [root] = Script(hasHeader: true, writer =>
            {
                Number(writer, 11);
                Include(writer, 0);
                Number(writer, 12);
                Include(writer, 0);
                Number(writer, 13);
            }),
            [middle] = Script(hasHeader: false, writer =>
            {
                Number(writer, 21);
                Include(writer, 1);
                Number(writer, 22);
            }),
            [leaf] = Script(hasHeader: true, writer => Number(writer, 31))
        });

        using var archive = new NativePvfArchive(path);
        Check(archive.String(0) == middle.Replace('/', '\\') && archive.String(1) == leaf
            && archive.StringBytes(0).SequenceEqual(middlePath) && archive.StringBytes(1).SequenceEqual(leafPath),
            "text reads stop at the first NUL while raw reads preserve the full record after it");
        Check(archive.String(2) == maximumText && archive.StringBytes(2).SequenceEqual(longText),
            "compiled text limits source bytes before CP950 decoding and raw reads keep the complete entry");
        Console.WriteLine("PASS compiled string text uses the native byte limit and first NUL without truncating raw reads");
        (int Value, string? Resource, int Offset)[] expected =
        [
            (11, root, 2), (21, middle, 0), (31, leaf, 2), (22, middle, 11),
            (12, root, 13), (21, middle, 0), (31, leaf, 2), (22, middle, 11), (13, root, 24)
        ];
        foreach (string resource in new[] { root.Replace('/', '\\'), root })
            Check(archive.Tokens(resource).Select(token => (token.Integer, token.SourcePath, token.SourceOffset)).SequenceEqual(expected),
                "nested and repeated includes keep token order and source offsets when read cold or from cache");
        Console.WriteLine("PASS nested compiled includes preserve order, source offsets and cache reuse");

        string incomplete = Path.ChangeExtension(path, ".truncated.pvf");
        NativePvfFixture.Write(source, incomplete, new Dictionary<string, byte[]>
        {
            ["stringtable.bin"] = stringTable[..^5]
        });
        using (var truncated = new NativePvfArchive(incomplete))
        {
            bool rejected = false;
            try { _ = truncated.String(0); }
            catch (InvalidDataException error)
            {
                rejected = error.Message.Contains("stringtable.bin", StringComparison.Ordinal)
                    && error.Message.Contains("索引 2", StringComparison.Ordinal);
            }
            Check(rejected, "the first read rejects a truncated later string and identifies its entry");
        }
        Console.WriteLine("PASS compiled string table handles a shifted offset origin and rejects truncated data");

        static byte[] Script(bool hasHeader, Action<BinaryWriter> write)
        {
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            if (hasHeader) { writer.Write((byte)0xB0); writer.Write((byte)0xD0); }
            write(writer);
            writer.Write((byte)0);
            return bytes.ToArray();
        }

        static void Number(BinaryWriter writer, int value)
        {
            writer.Write((byte)2);
            writer.Write(value);
        }

        static void Include(BinaryWriter writer, uint index)
        {
            writer.Write((byte)11);
            writer.Write((byte)7);
            writer.Write(index);
        }
    }

    private static void VerifyMatchingGeneration(NativePvfResources original, NativePvfResources updated)
    {
        var oldBattle = NativePvpBattleRules.For(original, original.Channels.Single(c => c.ChannelId == 53));
        var newBattle = NativePvpBattleRules.For(updated, updated.Channels.Single(c => c.ChannelId == 53));
        int threshold = newBattle.Grades.Range(1).Next;
        Check(newBattle.Grades.PromotionFor(1, threshold, 40, []) == 128 &&
            newBattle.Grades.PromotionFor(1, threshold - 1, 40, []) == 0 &&
            newBattle.Grades.PromotionFor(1, threshold, 30, []) == 0 &&
            newBattle.Grades.PromotionFor(1, threshold, 40, [128]) == 0 &&
            oldBattle.Grades.PromotionFor(1, threshold, 40, []) == 0,
            "promotion requires the active PVF grade, experience and win rate, with cleared missions excluded");
        Check(oldBattle.RevisedRating(1000, 10, false) == 700 && newBattle.RevisedRating(1000, 10, false) == 1000 &&
            oldBattle.RevisedRating(-1000, 10, false) == -314 && newBattle.RevisedRating(-1000, 10, false) == -179 &&
            newBattle.RevisedRating(-1000, 10, true) == -89 && newBattle.RevisedRating(-1000, 9, true) == 0,
            "existing matches retain their channel and loss rules while new matches use both replacement PVF tables");
        var savedRecord = new NativePvpRecord(8, 3, 20, 1, 0);
        var priorRecord = savedRecord.Packet(original.PvpGrades);
        var newRecord = savedRecord.Packet(updated.PvpGrades);
        Check(BitConverter.ToInt32(priorRecord, 16) + 1 == BitConverter.ToInt32(newRecord, 16) &&
            BitConverter.ToInt32(newRecord, 16) == updated.PvpGrades.Range(2).Current &&
            priorRecord.SequenceEqual(savedRecord.Packet(original.PvpGrades)),
            "replacing the first PVF grade threshold updates the world-entry record and next grade's lower bound");
        var oldMode = original.PvpMatching.Find(0)!;
        var newMode = updated.PvpMatching.Find(0)!;
        Check(oldMode == new NativePvpMode(2, 1) && newMode == new NativePvpMode(3, 1),
            "only the published archive has the larger duel roster");
        var queue = new NativeMatchingQueue();
        var rosters = new Dictionary<ushort, byte[]>();
        var selections = new Dictionary<ushort, Guid>();
        var starts = new Dictionary<ushort, (byte Map, byte Battle)>();
        void Join(ushort uid, NativePvpMode rules)
        {
            var member = new NativeMatchingQueue.Member(Guid.NewGuid(), uid, (type, body) =>
            {
                if (type == NotificationType.ENUM_NOTIPACKET_INTEGRATE_MATCHING_PLAYER_UID_LIST) rosters.Add(uid, body);
            }) { SendRoomPacket = (_, packet) =>
            {
                if (packet.Id == (ushort)NotificationType.ENUM_NOTIPACKET_START_PVP)
                    starts.Add(uid, (packet.Body[0], packet.Body[1]));
            }};
            selections.Add(uid, member.Selection);
            var resources = rules == oldMode ? original : updated;
            Check(queue.Request(member, 0, rules, NativePvpBattleRules.For(resources, resources.Channels.First(c => c.Environment == 8))) == 0,
                "accept a real member with the applicable configuration");
        }
        Join(1, oldMode); Join(2, newMode); Join(3, newMode);
        Check(rosters.Count == 0 && queue.Counts()[0] == 3, "queued members retain their seat rules across PVF replacement");
        Join(4, oldMode); Join(5, newMode);
        Check(rosters.Count == 5 && queue.Counts()[0] == 0 &&
            rosters[1][4] == 2 && rosters[1].SequenceEqual(rosters[4]) &&
            rosters[2][4] == 3 && rosters[2].SequenceEqual(rosters[3]) && rosters[2].SequenceEqual(rosters[5]),
            "old and new seat configurations fill their own rosters");
        foreach (ushort uid in selections.Keys)
        {
            uint token = BinaryPrimitives.ReadUInt32LittleEndian(rosters[uid]);
            queue.Confirm(selections[uid], token, new(uid, uid, default, 100, 1, 474, 234, 5, 1, [1,1,0]));
        }
        Check(starts[1].Battle == 2 && starts[1] == starts[4] &&
            starts[2] == (2, 5) && starts[2] == starts[3] && starts[2] == starts[5],
            "only new matches start on the replacement pool's sole deathmatch map, while the previously bound map rules still start a normal battle");
    }

    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Live PVF selftest failed: " + operation); }
}
