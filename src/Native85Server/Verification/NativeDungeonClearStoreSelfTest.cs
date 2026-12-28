using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;

namespace Native85Server.Verification;

internal static class NativeDungeonClearStoreSelfTest
{
    private sealed record Fixture(string Path, LocalStore Store, LocalAccount Account, LoadedCharacter Role);
    internal static void Run(NativePvfArchive archive, TutorialRun completed, string directory, CharacterTemplate template)
    {
        // Every account, balance, supplied reward/EXP and injected SQL error
        // in this suite is ISOLATED SYNTHETIC. Real PVF definitions, factories,
        // completed dungeon proof and the actual persistence owners are used.
        Directory.CreateDirectory(directory); var templates = new Dictionary<byte, CharacterTemplate> { [template.Job] = template };
        var catalog = NativeItemCatalog.For(archive); var factory = new NativeItemFactory(17, 1);
        var boots = factory.CreateDefault(catalog.Get(100260012), 1, 9);
        var potion = factory.CreateDefault(catalog.Get(8474), 2, 3);
        int fee = NativeClearRewardRules.Load(archive).GoldCardCommission(1);
        int levelTwoExperience = NativeCharacterInitialData.LevelExperience(archive, 2);
        var result = NativeDungeonResult.FromCompletedRun(completed, NativeDungeonRankRules.Load(archive),
            new(0, 0, [(0, 0, 95)], 95, 1, 0, new int[5], 0));

        Fixture Create(string name, int money)
        {
            string path = Path.Combine(directory, name + ".db"); var store = new LocalStore(path);
            var account = store.Login("isolated-clear-" + name, 20, 1);
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes("Clear" + name), template) == 0, "create isolated actual character");
            var character = store.Characters(account.Id).Single(); var role = store.LoadCharacter(account.Id, character.Id, template, archive);
            SetState(path, role, role.State with { Money = money });
            return new(path, store, account, store.LoadCharacter(account.Id, character.Id, template, archive));
        }
        NativeDungeonMemberPreparation?[] Input(Fixture fixture, int experience = 0)
        {
            uint[] components = new uint[21]; components[0] = (uint)experience;
            return [new(fixture.Account.Id, fixture.Role.Character.Id,
                new((uint)experience, (uint)experience, 0, components), new(26, boots), null, new(7, potion),
                0, fee, 1, new(false, false), false), null, null, null];
        }
        NativeDungeonClearPrepared Prepare(Fixture fixture, NativeDungeonMemberPreparation?[] input) =>
            fixture.Store.PrepareDungeonClear(completed, result, archive, templates, input);
        LoadedCharacter Reload(Fixture fixture) => fixture.Store.LoadCharacter(fixture.Account.Id, fixture.Role.Character.Id, template, archive);
        NativeDungeonCardCommit Advance(Fixture fixture, NativeDungeonCardOperation operation, long now = 100, NativeCardSelectRequest? selection = null) =>
            fixture.Store.AdvanceDungeonCards(completed.InstanceId, archive, templates, operation,
                fixture.Account.Id, fixture.Role.Character.Id, now, selection);
        NativeDungeonClearPaid Pay(Fixture fixture) => fixture.Store.PayDungeonClear(completed.InstanceId, archive, templates);
        void Timeout(Fixture fixture)
        {
            var rights = Advance(fixture, NativeDungeonCardOperation.Rights);
            Check(DungeonRewardNotifications.Cards(rights).Single().Id == (ushort)CommandType.ENUM_CMDPACKET_CARD_SELECT_RIGHT_STATE,
                "a committed right-stage owner emits its native response");
            var selection = Advance(fixture, NativeDungeonCardOperation.Timeout, 4100);
            Check(selection.Change.Settle && DungeonRewardNotifications.Cards(selection).Single().Id == (ushort)CommandType.ENUM_CMDPACKET_SELECT_CARD,
                "the actual four-second deadline commits and publishes server-assigned normal cards");
        }

        {
            var drops=NativeItemDropCatalog.For(archive);
            int level=NativeDungeonCatalog.For(archive).Get(3501).BasisLevel;
            var artifacts=Enumerable.Range(0,6).SelectMany(r=>drops.ClearPool(2,r,level).Rows)
                .Where(row=>row.Item.Type is "[artifact red]" or "[artifact blue]" or "[artifact green]").ToArray();
            Check(artifacts.Length>0,"swamp clear pool includes creature artifacts");
            var item=factory.CreateDefault(catalog.Get(artifacts[0].Item.Id),1,0);
            Console.WriteLine($"Swamp level {level} equipment pool has {artifacts.Length} artifacts, testing {item.ItemId}");
            var pet=Create("PetCard",1000);
            var feed=factory.CreateDefault(catalog.Get(24),2,0);
            var material=factory.CreateDefault(catalog.Get(3037),1,140);
            SetState(pet.Path,pet.Role,pet.Role.State with {Items=[..pet.Role.State.Items,material]});
            var entries=Input(pet);
            entries[0]=entries[0]! with {Normal=new(26,item),Paid=new(7,feed),PaidCost=0};
            Prepare(pet,entries);
            Advance(pet,NativeDungeonCardOperation.ScoreScroll);
            Advance(pet,NativeDungeonCardOperation.Rights);
            Advance(pet,NativeDungeonCardOperation.Select,selection:new(0,0));
            Advance(pet,NativeDungeonCardOperation.Select,selection:new(1,0));
            Sql(pet.Path,"CREATE TRIGGER pet_abort BEFORE INSERT ON native_dungeon_reward_receipts BEGIN SELECT RAISE(ABORT,'pet reward'); END");
            Check(SqlRejected(()=>Pay(pet)) && Reload(pet).State.Money==1000 &&
                !Reload(pet).State.Items.Any(i=>i.Location=="creature"),"failed receipt rolls back gold and both creature grants");
            Sql(pet.Path,"DROP TRIGGER pet_abort");
            var granted=Pay(pet);
            var actual=Reload(pet);
            Check(actual.State.Items.Contains(material),"same-numbered main slot remains unchanged");
            Check(actual.State.Money==1033 && actual.State.Items.Single(i=>i.ItemId==item.ItemId) ==
                item with {Location="creature",Slot=140} && actual.State.Items.Single(i=>i.ItemId==24) ==
                feed with {Location="creature",Slot=189},"artifact and feed go to the correct creature bag pages");
            var updates=DungeonRewardNotifications.Payout(granted,pet.Account.Id,pet.Role.Character.Id);
            Check(updates.All(p=>p.Id==14) && updates.Select(p=>p.Body[0]).SequenceEqual(new byte[]{0,7,0,7}) &&
                updates[1].Body.SequenceEqual(WorldPackets.CreatureFeedList(actual.State,140)) &&
                updates[3].Body.SequenceEqual(WorldPackets.CreatureFeedList(actual.State,189)),"separate money and creature grant packets");
            var later=actual with {State=actual.State with {Items=actual.State.Items.Where(i=>i.ItemId!=item.ItemId).ToArray()}};
            var recovered=DungeonRewardNotifications.ReconcileRecoveredPayout(granted,later);
            Check(recovered.Count==3 && recovered[0].Body[0]==0 && recovered[1].Body.SequenceEqual(InventoryPackets.RemovedSlot(7,140)) &&
                recovered[2].Body.SequenceEqual(updates[3].Body),"recovery reconciles present and vacant creature slots");
            Check(!Pay(pet).Applied && Reload(pet).State.Money==1033 &&
                Reload(pet).State.Items.Single(i=>i.ItemId==24).Count==2,"creature card replay cannot duplicate items");
            var fullArtifacts=pet.Role.State with {Items=Enumerable.Range(140,49).Select(slot=>item with {Location="creature",Slot=slot}).ToArray()};
            Check(new NativeCardReward(26,item).Preview(fullArtifacts,catalog) is {Gold:26,Item:null},
                "a full artifact page preserves gold and never spills into the main bag");
            Console.WriteLine("PASS creature card: mixed bags, rollback, replay, full page, late recovery and slot collision");
        }
        foreach(bool automatic in new[]{false,true})
        {
            var champion=Create(automatic ? "ChampTime":"ChampPick",1000);
            var entries=Input(champion);
            entries[0]=entries[0]! with {PaidCost=0,ChampionBuff=3};
            Prepare(champion,entries);
            Advance(champion,NativeDungeonCardOperation.ScoreScroll);
            var rights=Advance(champion,NativeDungeonCardOperation.Rights);
            var body=DungeonRewardNotifications.Cards(rights).Single().Body;
            Check(Enumerable.Range(0,8).All(n=>BitConverter.ToUInt16(body,1+2*n)==(n%4==0 ? 1 : ushort.MaxValue)),
                "Champion Break grants both rows only to real seats");
            if(!automatic) Advance(champion,NativeDungeonCardOperation.Select,selection:new(0,1));
            var selectedBuff=automatic ? Advance(champion,NativeDungeonCardOperation.Timeout,4100) :
                Advance(champion,NativeDungeonCardOperation.Select,selection:new(1,2));
            var rows=selectedBuff.Change.Round.CardRows();
            Check(selectedBuff.Change.Settle && selectedBuff.Change.ChargedGold==0 &&
                rows.Single(r=>r.PaidOwner==0).ChampionBuff==3 &&
                DungeonRewardPackets.SelectedCards(rows).AsSpan().IndexOf(new byte[]{255,255,255,255,3,0,0,0})>=0,
                "Champion Break free lower card and typed buff marker");
            Check(Pay(champion).Applied && !Pay(champion).Applied && Reload(champion).State is {PendingChampionBuff:3,Money:1033},
                "Champion Break payment and pending reward survive replay");
        }
        Console.WriteLine("PASS Champion Break manual and timeout, both row rights, reward marker and single payout");
        foreach(bool automatic in new[]{false,true})
        {
            var filled=Create(automatic ? "AutoFull" : "PickFull",1000);
            var entries=Input(filled);
            entries[0]=entries[0]! with { Paid=new(7,boots),PaidCost=0,ChampionBuff=3 };
            Prepare(filled,entries);
            var owner=Reload(filled);
            var gear=owner.State.Items.First(i=>!i.Stackable);
            SetState(filled.Path,owner,owner.State with {Items=[..owner.State.Items,
                ..Enumerable.Range(3,46).Select(slot=>gear with {Location="main",Slot=slot})]});
            Advance(filled,NativeDungeonCardOperation.ScoreScroll);
            Advance(filled,NativeDungeonCardOperation.Rights);
            Advance(filled,NativeDungeonCardOperation.Select,selection:new(0,0));
            var fullPick=automatic ? Advance(filled,NativeDungeonCardOperation.Timeout,4100) :
                Advance(filled,NativeDungeonCardOperation.Select,selection:new(1,0));
            Check(fullPick.Change.Round.Snapshot().Members[0]!.PaidReward is {Item:null,Gold:7},
                $"full bag lower row preview automatic={automatic}");
            Check(Pay(filled).Applied && Reload(filled).State is {Money:1033,PendingChampionBuff:3},
                "full bag preserves Champion Break gold and buff");
        }
        var prepareFailure = Create("PrepareFail", 1000); var prepareInput = Input(prepareFailure, levelTwoExperience);
        Sql(prepareFailure.Path, "CREATE TRIGGER fixture_prepare_abort BEFORE INSERT ON native_dungeon_round_members BEGIN SELECT RAISE(ABORT,'isolated prepare failure'); END");
        Check(SqlRejected(() => Prepare(prepareFailure, prepareInput)), "inject preparation write failure after real EXP planning");
        Check(Reload(prepareFailure).State.Experience == 0 && Reload(prepareFailure).Character.Level == 1
            && Reload(prepareFailure).State.DungeonBestTimes.Length == 0
            && Scalar(prepareFailure.Path, "SELECT COUNT(*) FROM native_dungeon_rounds") == 0
            && Scalar(prepareFailure.Path, "SELECT COUNT(*) FROM native_dungeon_round_members") == 0,
            "preparation SQL failure rolls back EXP, level and all round records together");
        Sql(prepareFailure.Path, "DROP TRIGGER fixture_prepare_abort");
        var retryPrepared = Prepare(prepareFailure, prepareInput);
        Check(retryPrepared.Created && Reload(prepareFailure).Character.Level == 2
            && retryPrepared.BestTimes.Single().NewRecord
            && Reload(prepareFailure).State.DungeonBestTimes.Single().Milliseconds == result.ClearMilliseconds
            && retryPrepared.Stored.Document.Members[0]!.Paid == prepareInput[0]!.Paid,
            "retry commits the same prepared card, best time and EXP together");

        var unmigrated = Create("Unmigrated", 0);
        Sql(unmigrated.Path, "DELETE FROM character_world_state");
        Sql(unmigrated.Path, "CREATE TRIGGER fixture_init_abort BEFORE INSERT ON native_dungeon_rounds BEGIN SELECT RAISE(ABORT,'isolated initial state failure'); END");
        var unmigratedInput = Input(unmigrated, levelTwoExperience);
        Check(SqlRejected(() => Prepare(unmigrated, unmigratedInput))
            && Scalar(unmigrated.Path, "SELECT COUNT(*) FROM character_world_state") == 0
            && Scalar(unmigrated.Path, "SELECT level FROM characters") == 1,
            "failed preparation rolls back legacy state initialization as well as experience");
        Sql(unmigrated.Path, "DROP TRIGGER fixture_init_abort");
        Check(Prepare(unmigrated, unmigratedInput).Created && Reload(unmigrated).Character.Level == 2,
            "a legacy owner can retry initialization and preparation in the same transaction");

        var fixture = Create("Main", 1000); var input = Input(fixture, levelTwoExperience);
        var prepared = Prepare(fixture, input);
        Check(prepared.Created && prepared.Stored.Document.Cards.Phase == 2 && Reload(fixture).Character.Level == 2
            && Reload(fixture).State.Experience == levelTwoExperience
            && !Reload(fixture).State.Items.Any(item => item.ItemId == boots.ItemId || item.ItemId == potion.ItemId),
            "actual preparation commits EXP/level before card selection and keeps generated items pending");
        Check(!Prepare(fixture, input).Created && Reload(fixture).State.Experience == levelTwoExperience,
            "the same completed run cannot grant EXP twice");
        var altered = input.ToArray(); altered[0] = altered[0]! with { Normal = new(27, boots) };
        Check(InvalidRejected(() => Prepare(fixture, altered)) && Reload(fixture).State.Experience == levelTwoExperience,
            "the same run rejects a changed generated reward instead of rerolling or re-crediting EXP");
        Check(InvalidRejected(() => Pay(fixture)), "phase2 cannot claim pending cards early");
        var scoreStage = Advance(fixture, NativeDungeonCardOperation.ScoreScroll);
        var scorePackets = DungeonRewardNotifications.Cards(scoreStage);
        var rightsStage = Advance(fixture, NativeDungeonCardOperation.Rights);
        var rightsPackets = DungeonRewardNotifications.Cards(rightsStage);
        Check(scoreStage.Stored.Document.Cards.Phase == 3
            && scorePackets.Single() is { Class: 1, Id: (ushort)CommandType.ENUM_CMDPACKET_SCORE_SCROLL_STATE, Body.Length: 1 }
            && scorePackets[0].Body[0] == 1
            && rightsStage.Stored.Document.Cards.Phase == 4 && rightsStage.Members.Count == 1
            && rightsPackets.Single() is { Class: 1, Id: (ushort)CommandType.ENUM_CMDPACKET_CARD_SELECT_RIGHT_STATE }
            && rightsPackets[0].Body.Length == 17 && rightsPackets[0].Body[0] == 1
            && BinaryPrimitives.ReadUInt16LittleEndian(rightsPackets[0].Body.AsSpan(1)) == 1,
            "committed card stages publish native score and eight-seat rights commands using the real fatigue state");
        Sql(fixture.Path, "CREATE TRIGGER fixture_card_abort BEFORE UPDATE ON native_dungeon_rounds BEGIN SELECT RAISE(ABORT,'isolated card failure'); END");
        Check(SqlRejected(() => Advance(fixture, NativeDungeonCardOperation.Select, selection: new(1, 2))), "inject failure after planning paid-card debit");
        Check(Reload(fixture).State.Money == 1000 && fixture.Store.LoadDungeonRound(completed.InstanceId, archive).Document.Cards.Owners[1].All(owner => owner == 255),
            "card state and money debit roll back in the same real SQLite transaction");
        Sql(fixture.Path, "DROP TRIGGER fixture_card_abort");
        var selected = Advance(fixture, NativeDungeonCardOperation.Select, selection: new(1, 2));
        Check(selected.Change.ChargedGold == fee && Reload(fixture).State.Money == 1000 - fee,
            "successful paid selection commits the actual fee with its owner");
        var selectedPackets = DungeonRewardNotifications.Cards(selected);
        Check(selected.Change.PublishCards
            && selectedPackets.Single() is { Class: 1, Id: (ushort)CommandType.ENUM_CMDPACKET_SELECT_CARD }
            && selectedPackets[0].Body[0] == 1 && selectedPackets[0].Body.Length > 1,
            "the committed card owner publishes its native eight-row selection table after the charge");
        var chargedPacket = DungeonRewardNotifications.CardCost(selected).Single();
        Check(chargedPacket.Id == 14 && chargedPacket.Body.Length == 35
            && BinaryPrimitives.ReadInt32LittleEndian(chargedPacket.Body.AsSpan(5)) == 0
            && BinaryPrimitives.ReadInt32LittleEndian(chargedPacket.Body.AsSpan(9)) == 1000 - fee,
            "only the committed paid-card fee produces the native single currency-row update");
        var reopened = new LocalStore(fixture.Path);
        var replay = reopened.AdvanceDungeonCards(completed.InstanceId, archive, templates, NativeDungeonCardOperation.Select,
            fixture.Account.Id, fixture.Role.Character.Id, 200, new(1, 3));
        Check(replay.Change.ChargedOwner == null && Reload(fixture).State.Money == 1000 - fee
            && replay.Stored.Document.Cards.Owners[1][2] == 0 && replay.Stored.Document.Cards.Owners[1][3] == 255
            && replay.Stored.Document.Cards.Members[0]!.PaidReward.Item == potion,
            "JSON round reloading retains real owners, generated instance fields and duplicate-fee protection");
        var finalSelection = Advance(fixture, NativeDungeonCardOperation.Select, selection: new(0, 0));
        Check(finalSelection.Change.Settle && finalSelection.Change.PublishCards
            && DungeonRewardNotifications.Cards(finalSelection).Single().Id == (ushort)CommandType.ENUM_CMDPACKET_SELECT_CARD,
            "both selected groups enter the committed settlement phase");
        Sql(fixture.Path, "CREATE TRIGGER fixture_payout_abort BEFORE INSERT ON native_dungeon_reward_receipts BEGIN SELECT RAISE(ABORT,'isolated payout failure'); END");
        Check(SqlRejected(() => Pay(fixture)), "inject receipt failure after actual money/item insertion");
        Check(Reload(fixture).State.Money == 1000 - fee && !Reload(fixture).State.Items.Any(item => item.ItemId == boots.ItemId || item.ItemId == potion.ItemId)
            && !fixture.Store.LoadDungeonRound(completed.InstanceId, archive).Settled
            && Scalar(fixture.Path, "SELECT COUNT(*) FROM native_dungeon_reward_receipts") == 0,
            "payout failure rolls back every credit/item/receipt without losing the already-committed paid selection");
        Sql(fixture.Path, "DROP TRIGGER fixture_payout_abort");

        string beforeSkippedPayout = JsonSerializer.Serialize(Reload(fixture).State);
        string beforeSkippedRound = JsonSerializer.Serialize(fixture.Store.LoadDungeonRound(completed.InstanceId, archive));
        Sql(fixture.Path, """
            CREATE TRIGGER fixture_payout_skip BEFORE INSERT ON native_dungeon_reward_receipts
            BEGIN SELECT RAISE(IGNORE); END
            """);
        try
        {
            Check(InvalidRejected(() => Pay(fixture))
                && JsonSerializer.Serialize(Reload(fixture).State) == beforeSkippedPayout
                && JsonSerializer.Serialize(fixture.Store.LoadDungeonRound(completed.InstanceId, archive)) == beforeSkippedRound
                && Scalar(fixture.Path, "SELECT COUNT(*) FROM native_dungeon_reward_receipts") == 0,
                "a receipt write that affects zero rows preserves balances, inventory and the exact unsettled round for retry");
        }
        finally { Sql(fixture.Path, "DROP TRIGGER fixture_payout_skip"); }
        var paid = Pay(fixture); var final = Reload(fixture);
        Check(paid.Applied && paid.Stored.Settled && final.State.Money == 1000 - fee + 26 + 7
            && final.State.Items.Single(item => item.ItemId == boots.ItemId) == boots
            && final.State.Items.Single(item => item.ItemId == potion.ItemId) == potion
            && final.State.Experience == levelTwoExperience && paid.Receipts.Single().Pairs.Sum(pair => pair.GoldDelta) == 33,
            "actual payout inserts the original prepared equipment/consumable and money without recreating gear or repeating EXP");
        var notices = DungeonRewardNotifications.Payout(paid, accountId: fixture.Account.Id, characterId: fixture.Role.Character.Id);
        Check(notices.Count == 2 && notices.All(packet => packet.Id == 14 && packet.Body.Length == 67)
            && BinaryPrimitives.ReadUInt16LittleEndian(notices[0].Body.AsSpan(1)) == 2
            && BinaryPrimitives.ReadInt32LittleEndian(notices[0].Body.AsSpan(9)) == 1000 - fee + 26
            && BinaryPrimitives.ReadInt32LittleEndian(notices[1].Body.AsSpan(9)) == 1000 - fee + 33
            && BinaryPrimitives.ReadInt32LittleEndian(notices[0].Body.AsSpan(37)) == boots.ItemId
            && BinaryPrimitives.ReadInt32LittleEndian(notices[0].Body.AsSpan(41)) == boots.AdditionalInfo,
            "real receipt notifications preserve pair-by-pair balances and the original gear seed instead of sending the final total in every row");
        string afterPay = JsonSerializer.Serialize(final.State);
        var repeatedPay = new LocalStore(fixture.Path).PayDungeonClear(completed.InstanceId, archive, templates);
        Check(!repeatedPay.Applied && DungeonRewardNotifications.Payout(repeatedPay, fixture.Account.Id, fixture.Role.Character.Id).Count == 0
            && JsonSerializer.Serialize(Reload(fixture).State) == afterPay,
            "receipt/state survives reopening and a repeated payout cannot duplicate money or items");
        var committedReceipt = paid.Receipts.Single();
        var firstPair = committedReceipt.Pairs[0];
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = fixture.Path }.ToString()))
        {
            db.Open();
            using var receipt = db.CreateCommand();
            receipt.CommandText = "SELECT document FROM native_dungeon_reward_receipts WHERE run_id=$run AND character_id=$character";
            receipt.Parameters.AddWithValue("$run", completed.InstanceId.ToString("N"));
            receipt.Parameters.AddWithValue("$character", fixture.Role.Character.Id);
            string original = (string)receipt.ExecuteScalar()!;
            using var update = db.CreateCommand();
            update.CommandText = "UPDATE native_dungeon_reward_receipts SET document=$document WHERE run_id=$run AND character_id=$character";
            update.Parameters.AddWithValue("$run", completed.InstanceId.ToString("N"));
            update.Parameters.AddWithValue("$character", fixture.Role.Character.Id);
            var updatedDocument = update.Parameters.Add("$document", SqliteType.Text);
            foreach (string invalid in new[] { "{", JsonSerializer.Serialize(committedReceipt with { AccountId = -1 }),
                JsonSerializer.Serialize(committedReceipt with { Pairs = [] }),
                JsonSerializer.Serialize(committedReceipt with { Pairs = [firstPair with { ItemsAfter = [] }, .. committedReceipt.Pairs.Skip(1)] }) })
            {
                updatedDocument.Value = invalid;
                Check(update.ExecuteNonQuery() == 1 && InvalidRejected(() => Pay(fixture))
                    && Equals(receipt.ExecuteScalar(), invalid) && JsonSerializer.Serialize(Reload(fixture).State) == afterPay
                    && fixture.Store.LoadDungeonRound(completed.InstanceId, archive).Settled,
                    "invalid payout replay preserves the exact receipt and settled character state");
            }
            updatedDocument.Value = original;
            Check(update.ExecuteNonQuery() == 1 && !Pay(fixture).Applied && Equals(receipt.ExecuteScalar(), original),
                "the restored receipt replays without reissuing rewards or rewriting the receipt");
        }
        var laterConsumption = fixture.Store.ConsumeItems(fixture.Account.Id, fixture.Role.Character.Id, template, archive,
            new(0, [new(0, 3, 8474, 1)], 0)) ?? throw new InvalidDataException("actual isolated post-payout consumption failed");
        var delayedNotice = DungeonRewardNotifications.ReconcileRecoveredPayout(paid, laterConsumption).Single();
        Check(BinaryPrimitives.ReadUInt16LittleEndian(delayedNotice.Body.AsSpan(35)) == 3
            && BinaryPrimitives.ReadInt32LittleEndian(delayedNotice.Body.AsSpan(37)) == 8474
            && BinaryPrimitives.ReadInt32LittleEndian(delayedNotice.Body.AsSpan(41)) == 1,
            "a delayed recovery publication uses the actual post-consumption quantity instead of restoring the old receipt snapshot");

        var stack=Create("Overflow",1000);
        var initial=Reload(stack);
        SetState(stack.Path,initial,initial.State with { Items=[..initial.State.Items.Where(i=>i.ItemId!=potion.ItemId &&
            !(i.Location=="main" && i.Slot==3)),potion with {Count=potion.StackLimit}] });
        var rewards=Input(stack);
        rewards[0]=rewards[0]! with { Normal=new(26,potion) };
        Prepare(stack,rewards);Timeout(stack);
        Check(Pay(stack).Applied && !Pay(stack).Applied,"overflow payout is committed only once");
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var letters=stack.Store.MailPage(stack.Account.Id,stack.Role.Character.Id,now,new(),false).Rows
            .Where(r=>r.Item?.ItemId==potion.ItemId).ToArray();
        Check(letters.Length==1 && letters[0].Item!.Count==2 && Reload(stack).State.Items.Single(i=>i.ItemId==8474).Count==potion.StackLimit,
            "full shortcut stack sends one overflow attachment instead of losing the card");
        var full = Create("Capacity", 1000); Prepare(full, Input(full));
        var fullOwner = Reload(full); var existingGear = fullOwner.State.Items.First(item => !item.Stackable);
        SetState(full.Path, fullOwner, fullOwner.State with { Items = [..fullOwner.State.Items,
            ..Enumerable.Range(3, 6).Concat(Enumerable.Range(9, 40)).Select(slot => existingGear with { Location = "main", Slot = slot })] });
        Timeout(full); var overflow = Pay(full);
        Check(overflow.Applied && Reload(full).State.Money == 1026
            && overflow.Receipts.Single().Pairs.Single().DiscardedItem == boots
            && !Reload(full).State.Items.Any(item => item.ItemId == boots.ItemId),
            "inventory filling after preparation follows native no-mail behavior: credit gold, record the failed item, and do not fake insertion");

        int cap = NativeGoldLimits.Load(archive).AtLevel(1);
        var capped = Create("GoldCap", cap - 3); Prepare(capped, Input(capped)); Timeout(capped); var cappedPay = Pay(capped);
        Check(Reload(capped).State.Money == cap && cappedPay.Receipts.Single().Pairs.Single().GoldDelta == 3,
            "actual payout uses the PVF per-level gold limit and records the real admitted amount");
        var capPackets = DungeonRewardNotifications.Payout(cappedPay, capped.Account.Id, capped.Role.Character.Id);
        Check(capPackets.Count == 2 && capPackets[0].Id == 51 && capPackets[0].Body.Length == 9
            && BinaryPrimitives.ReadInt32LittleEndian(capPackets[0].Body.AsSpan(1)) == 26
            && BinaryPrimitives.ReadInt32LittleEndian(capPackets[0].Body.AsSpan(5)) == 3 && capPackets[1].Id == 14,
            "actual cap truncation publishes the native reason/requested/admitted money notice before its committed inventory update");

        var concurrent = Create("Concurrent", 1000); Prepare(concurrent, Input(concurrent)); Advance(concurrent, NativeDungeonCardOperation.Rights);
        var otherStore = new LocalStore(concurrent.Path);
        var selections = Task.WhenAll(Task.Run(() => Advance(concurrent, NativeDungeonCardOperation.Select, selection: new(1, 0))),
            Task.Run(() => otherStore.AdvanceDungeonCards(completed.InstanceId, archive, templates, NativeDungeonCardOperation.Select,
                concurrent.Account.Id, concurrent.Role.Character.Id, 100, new(1, 0)))).GetAwaiter().GetResult();
        Check(selections.Sum(selection => selection.Change.ChargedGold) == fee && Reload(concurrent).State.Money == 1000 - fee,
            "independent LocalStore instances serialize a real paid-card race without a second debit");
        Advance(concurrent, NativeDungeonCardOperation.Select, selection: new(0, 0));
        var payouts = Task.WhenAll(Task.Run(() => Pay(concurrent)),
            Task.Run(() => otherStore.PayDungeonClear(completed.InstanceId, archive, templates))).GetAwaiter().GetResult();
        Check(payouts.Count(payout => payout.Applied) == 1 && Reload(concurrent).State.Money == 1000 - fee + 33
            && Scalar(concurrent.Path, "SELECT COUNT(*) FROM native_dungeon_reward_receipts") == 1,
            "concurrent payout attempts share one committed receipt and one actual reward grant");

        var party = Create("Party", 1000);
        var secondAccount = party.Store.Login("isolated-clear-party-second", 20, 1);
        Check(party.Store.Create(secondAccount, "ClearPartySecond"u8.ToArray(), template) == 0, "create a second actual isolated account/character");
        var secondCharacter = party.Store.Characters(secondAccount.Id).Single();
        var secondOwner = party.Store.LoadCharacter(secondAccount.Id, secondCharacter.Id, template, archive);
        SetState(party.Path, secondOwner, secondOwner.State with { Money = 700 });
        var secondBoots = factory.CreateDefault(catalog.Get(100260012), 1, 9);
        var partyInput = Input(party, 10); uint[] secondComponents = new uint[21]; secondComponents[0] = 20;
        partyInput[1] = new(secondAccount.Id, secondCharacter.Id, new(20, 20, 0, secondComponents),
            new(51, secondBoots), null, new(0, null), 0, fee, 1, new(false, false), false);
        Prepare(party, partyInput);
        Check(Reload(party).State.Experience == 10
            && party.Store.LoadCharacter(secondAccount.Id, secondCharacter.Id, template, archive).State.Experience == 20,
            "one preparation transaction credits two actual members independently before either chooses a card");
        Advance(party, NativeDungeonCardOperation.Rights);
        party.Store.AdvanceDungeonCards(completed.InstanceId, archive, templates, NativeDungeonCardOperation.Rights,
            secondAccount.Id, secondCharacter.Id, 100);
        Advance(party, NativeDungeonCardOperation.Timeout, 4100);
        Sql(party.Path, $"CREATE TRIGGER fixture_second_member_abort BEFORE INSERT ON native_dungeon_reward_receipts WHEN NEW.character_id={secondCharacter.Id} BEGIN SELECT RAISE(ABORT,'isolated second member failure'); END");
        Check(SqlRejected(() => Pay(party)) && Reload(party).State.Money == 1000
            && party.Store.LoadCharacter(secondAccount.Id, secondCharacter.Id, template, archive).State.Money == 700
            && Scalar(party.Path, "SELECT COUNT(*) FROM native_dungeon_reward_receipts") == 0,
            "a failure while writing the second member's receipt rolls back the first member's money, item and receipt too");
        Sql(party.Path, "DROP TRIGGER fixture_second_member_abort"); var partyPaid = Pay(party);
        Check(partyPaid.Applied && partyPaid.Receipts.Count == 2 && Reload(party).State.Money == 1026
            && party.Store.LoadCharacter(secondAccount.Id, secondCharacter.Id, template, archive).State.Money == 751
            && party.Store.LoadCharacter(secondAccount.Id, secondCharacter.Id, template, archive).State.Items.Single(item => item.ItemId == secondBoots.ItemId) == secondBoots,
            "the retried party payout atomically delivers each member's original distinct prepared equipment and money");

        string changedPath = Path.Combine(directory, "changed-reference.pvf");
        const string goldResource = "etc/goldlimitbylevel.etc";
        var goldTokens = archive.Tokens(goldResource);
        int goldAt = Enumerable.Range(0, goldTokens.Count).Single(at => goldTokens[at].Text == "[gold limit from level]") + 1;
        int levelOneAt = Enumerable.Range(0, (goldTokens.Count - goldAt) / 2).Select(row => goldAt + row * 2)
            .Single(at => goldTokens[at].Integer == 1);
        NativePvfFixture.Write(archive, changedPath, new Dictionary<string, byte[]> { ["etc/serverparameter.etc"] =
            NativePvfFixture.ChangeAfter(archive, "etc/serverparameter.etc", "[clear rank exp bonusrate]", 1, BitConverter.SingleToUInt32Bits(0.3f)),
            [goldResource] = NativePvfFixture.ChangeToken(archive, goldResource, goldTokens[levelOneAt], 2) });
        using (var changed = new NativePvfArchive(changedPath))
        {
            Check(changed.ContentHash != archive.ContentHash && InvalidRejected(() => fixture.Store.LoadDungeonRound(completed.InstanceId, changed)),
                "a real encrypted PVF edit cannot reinterpret a prepared round belonging to the retained old content hash");
            Check(NativeGoldLimits.Load(changed).AtLevel(1) == 0 && NativeGoldLimits.Load(changed).AtLevel(2) == NativeGoldLimits.Load(archive).AtLevel(2)
                && NativeGoldLimits.Load(archive).AtLevel(1) == cap,
                "an actual gold-table edit preserves native zero defaults for missing supported levels and later duplicate assignment without changing old readers");
        }
        Console.WriteLine("PASS 真实结算数据库准备/经验、选牌扣费、成品领奖/凭据、失败回滚、重载/并发重放与PVF绑定；尚未开放生产dispatch");
    }
    private static void SetState(string path, LoadedCharacter owner, WorldState state)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var tx = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = tx;
        command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$character; DELETE FROM character_items WHERE character_id=$character";
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(state)); command.Parameters.AddWithValue("$character", owner.Character.Id);
        command.ExecuteNonQuery();
        foreach (var item in state.Items)
        {
            command.Parameters.Clear(); command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($character,$location,$slot,$item,$count)";
            command.Parameters.AddWithValue("$character", owner.Character.Id); command.Parameters.AddWithValue("$location", item.Location);
            command.Parameters.AddWithValue("$slot", item.Slot); command.Parameters.AddWithValue("$item", item.ItemId); command.Parameters.AddWithValue("$count", item.Count);
            command.ExecuteNonQuery();
        }
        tx.Commit();
    }
    private static void Sql(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()); db.Open();
        using var command = db.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery();
    }
    private static long Scalar(string path, string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString()); db.Open();
        using var command = db.CreateCommand(); command.CommandText = sql; return Convert.ToInt64(command.ExecuteScalar());
    }
    private static bool SqlRejected(Action action)
    { try { action(); return false; } catch (SqliteException) { return true; } }
    private static bool InvalidRejected(Action action)
    { try { action(); return false; } catch (InvalidDataException) { return true; } }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native clear store selftest failed: " + operation); }
}
