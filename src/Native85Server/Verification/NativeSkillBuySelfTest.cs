using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeSkillBuySelfTest
{
    internal static void Run(NativePvfArchive archive, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        CharacterTemplate template = templates[11];
        // Explicit synthetic level/point contexts in a selftest-only temporary
        // database. No real character records or running-server data are opened.
        Directory.CreateDirectory(directory); string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var account = store.Login("skill-buy-fixtures", 20, 1);
        var catalog = NativeSkillCatalog.For(archive);
        LoadedCharacter Create(string name, int level, int? sp = null)
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), template) == 0, "create isolated native skill buyer");
            var role = store.Characters(account.Id).Last();
            var initial = store.LoadCharacter(account.Id, role.Id, template, archive);
            var loaded = NativeExperience.Add(initial, NativeCharacterInitialData.LevelExperience(archive, level), template, archive);
            if (sp != null) loaded = loaded with { State = loaded.State with { Sp = sp.Value } };
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.Parameters.AddWithValue("$id", role.Id); command.Parameters.AddWithValue("$level", loaded.Character.Level);
            command.CommandText = "UPDATE characters SET level=$level WHERE id=$id"; command.ExecuteNonQuery();
            command.Parameters.RemoveAt("$level"); command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(loaded.State));
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; command.ExecuteNonQuery();
            transaction.Commit(); return loaded;
        }
        LoadedCharacter Reload(LoadedCharacter role) => new LocalStore(database).LoadCharacter(account.Id, role.Character.Id, template, archive);
        NativeSkillBuyResult Buy(LoadedCharacter role, params SkillBuyEntry[] entries) =>
            store.BuySkills(account.Id, role.Character.Id, template, archive, new(0, entries));
        var darkSlash = catalog.Get(11, 1).Learning;
        Check(darkSlash.RequiredLevel == 1 && darkSlash.LevelInterval == 2 && darkSlash.PointCosts.Length == 70
            && darkSlash.Cost(1, 3, 0, 0) == 30 && !darkSlash.CanLearn(1, 0, 0, 2) && darkSlash.CanLearn(3, 0, 0, 2),
            "actual DarkSlash cost padding and level interval follow the native importer and CSkill gates");
        Check(!catalog.Get(11, 19).Learning.CanLearn(50, 3, 0, 1)
            && catalog.Get(11, 19).Learning.CanLearn(50, 3, 1, 1),
            "the actual awakening skill uses its positive second-grow maximum instead of the zero base maximum");
        var beginner = Create("SkillTooYoung", 1);
        string untouched = JsonSerializer.Serialize(Reload(beginner).State);
        Check(Buy(beginner, new SkillBuyEntry(1, 0, 1)).Error == 18 && JsonSerializer.Serialize(Reload(beginner).State) == untouched,
            "an unmet skill level gate cannot consume points or alter learned levels");
        var learner = Create("SkillLearn", 5);
        Check(learner.State.Skills.Single(skill => skill.Id == 1).Level == 1, "the actual initial DarkSlash level is retained");
        var learned = Buy(learner, new SkillBuyEntry(1, 0, 1), new SkillBuyEntry(1, 0, 1));
        Check(learned.Error == 0 && learned.Changes.Select(skill => skill.Level).SequenceEqual(new byte[] { 2, 3 })
            && Reload(learner).State.Skills.Single(skill => skill.Id == 1).Level == 3
            && Reload(learner).State.Sp == learner.State.Sp - 30 && Reload(learner).State.Sfp == learner.State.Sfp
            && Reload(learner).State.Items.SequenceEqual(learner.State.Items),
            "a real two-step learning batch spends both SP rows and commits one final owned skill record");
        byte[] ack = SkillPackets.BuyResult(learned);
        Check(ack.Length == 15 && ack[0] == 1 && ack[1] == 255 && ack[6] == 2
            && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(2)) == learner.State.Sp - 30
            && ack[8] == 1 && ack[9] == 2 && ack[10] == 0 && ack[12] == 1 && ack[13] == 3 && ack[14] == 0,
            "CMD29 success includes actual remaining points, per-entry slot/id/level and absence of saved commands");
        string beforeRefundFailure = JsonSerializer.Serialize(Reload(learner).State);
        Check(Buy(learner, new SkillBuyEntry(1, 1, 1), new SkillBuyEntry(1, 1, 3)).Error == 21
            && JsonSerializer.Serialize(Reload(learner).State) == beforeRefundFailure,
            "a later invalid refund rolls back an earlier provisional credit and level reduction");
        var refunded = Buy(learner, new SkillBuyEntry(1, 1, 2));
        Check(refunded.Error == 0 && Reload(learner).State.Skills.Single(skill => skill.Id == 1).Level == 1
            && Reload(learner).State.Sp == learner.State.Sp,
            "refunding purchased levels restores exactly their native SP cost");
        string atMinimum = JsonSerializer.Serialize(Reload(learner).State);
        Check(Buy(learner, new SkillBuyEntry(1, 1, 1)).Error == 21
            && JsonSerializer.Serialize(Reload(learner).State) == atMinimum,
            "the real .chr mandatory gift floor prevents converting the free initial skill into points");
        var fresh = Create("SkillFresh", 5);
        Check(!fresh.State.Skills.Any(skill => skill.Id == 4), "Guard is not fabricated as already learned");
        var guard = Buy(fresh, new SkillBuyEntry(4, 0, 1));
        Check(guard.Error == 0 && Reload(fresh).State.Skills.Single(skill => skill.Id == 4).Level == 1
            && Reload(fresh).State.Sp == fresh.State.Sp - 20 && catalog.Get(11, 4).Active,
            "learning a new actual skill inserts its native slot and charges the PVF cost");
        var removedGuard = Buy(fresh, new SkillBuyEntry(4, 1, 1));
        Check(removedGuard.Error == 0 && removedGuard.Changes.Single().Level == 0
            && !Reload(fresh).State.Skills.Any(skill => skill.Id == 4) && Reload(fresh).State.Sp == fresh.State.Sp,
            "full refund removes an optional learned record while keeping a zero-level native callback");
        var poor = Create("SkillNoPoints", 3, 14);
        string poorBefore = JsonSerializer.Serialize(Reload(poor).State);
        Check(Buy(poor, new SkillBuyEntry(1, 0, 1)).Error == 22 && JsonSerializer.Serialize(Reload(poor).State) == poorBefore,
            "insufficient SP returns native error22 without a partial skill mutation");
        var partial = Create("SkillRollback", 3);
        string partialBefore = JsonSerializer.Serialize(Reload(partial).State);
        var rejectedBatch = Buy(partial, new SkillBuyEntry(1, 0, 1), new SkillBuyEntry(1, 0, 1));
        Check(rejectedBatch.Error == 18 && rejectedBatch.FailedSkill == 1
            && JsonSerializer.Serialize(Reload(partial).State) == partialBefore,
            "a later level-gate failure rolls back an earlier valid SP debit and level increment");
        var expert = Create("SkillTP", 50);
        Check(Buy(expert, new SkillBuyEntry(210, 0, 1)).Error == 18 && Reload(expert).State.Sfp == expert.State.Sfp,
            "DarkSlash enhancement cannot ignore its real level10 prerequisite");
        var combo = Buy(expert, new SkillBuyEntry(1, 0, 9), new SkillBuyEntry(210, 0, 1));
        Check(combo.Error == 0 && Reload(expert).State.Skills.Single(skill => skill.Id == 1).Level == 10
            && Reload(expert).State.Skills.Single(skill => skill.Id == 210).Level == 1
            && Reload(expert).State.Sp == expert.State.Sp - 135 && Reload(expert).State.Sfp == expert.State.Sfp - 1,
            "ordered batch preflight sees newly learned prerequisites and spends SP/SFP from their separate real pools");
        string beforeDependent = JsonSerializer.Serialize(Reload(expert).State);
        Check(Buy(expert, new SkillBuyEntry(1, 1, 1)).Error == 21
            && JsonSerializer.Serialize(Reload(expert).State) == beforeDependent,
            "an owned enhancement protects its prerequisite from being refunded below the required level");
        var reversed = Buy(expert, new SkillBuyEntry(210, 1, 1), new SkillBuyEntry(1, 1, 9));
        Check(reversed.Error == 0 && !Reload(expert).State.Skills.Any(skill => skill.Id == 210)
            && Reload(expert).State.Skills.Single(skill => skill.Id == 1).Level == 1
            && Reload(expert).State.Sp == expert.State.Sp && Reload(expert).State.Sfp == expert.State.Sfp,
            "ordered dependent-first refund returns SP and SFP to their original pools");
        var awakeningContext = learner with { Character = learner.Character with { Level = 55, GrowType = 0x13 } };
        Check(NativeCharacterSkillGrants.For(archive).Mandatory(awakeningContext)[19] == 2,
            "real awakening gift floors normalize GigaBlade from its PVF five-level policy");
        var zeroAmount = SkillPackets.ReadBuy(new byte[] { 0, 1, 1, 0, 0 }.Concat(Enumerable.Repeat((byte)0xA5, 11)).ToArray());
        Check(zeroAmount.Entries.Single().Amount == 1, "native zero requested amount means one level");
        Check(store.BuySkills(account.Id, learner.Character.Id, template, archive, new(1, [new(1, 0, 1)])).Error == 19,
            "an unavailable independent tree never becomes a successful action on the current tree");
        for (byte job = 0; job < NativeJobIds.Count; job++)
        {
            var professionTemplate = templates[job];
            var professionAccount = store.Login($"skill-buy-profession-{job}", 20, 1);
            Check(store.Create(professionAccount, System.Text.Encoding.ASCII.GetBytes($"SkillBuy{job:D2}"), professionTemplate) == 0,
                $"create profession-{job} skill buyer");
            var professionRole = store.Characters(professionAccount.Id).Single();
            var initialProfession = store.LoadCharacter(professionAccount.Id, professionRole.Id, professionTemplate, archive);
            var professionProgress = NativeExperience.Add(initialProfession,
                NativeCharacterInitialData.LevelExperience(archive, 85), professionTemplate, archive);
            var professionCatalog = NativeSkillCatalog.For(archive);
            var learnable = professionProgress.State.Skills
                .Select(owned => (Owned: owned, Definition: professionCatalog.Get(job, owned.Id)))
                .Where(pair => !pair.Definition.Learning.IsStealable(professionProgress.Character.FirstGrowType,
                        professionProgress.Character.SecondGrowType)
                    && pair.Definition.Learning.CanLearn(professionProgress.Character.Level,
                        professionProgress.Character.FirstGrowType, professionProgress.Character.SecondGrowType,
                        pair.Owned.Level + 1)
                    && pair.Definition.Learning.Cost(pair.Owned.Level, pair.Owned.Level + 1,
                        professionProgress.Character.FirstGrowType, professionProgress.Character.SecondGrowType) is > 0 and var cost
                    && (pair.Definition.Learning.Special ? professionProgress.State.Sfp : professionProgress.State.Sp) >= cost
                    && pair.Definition.Learning.Prerequisites.All(prerequisite =>
                        professionProgress.State.Skills.Any(skill => skill.Id == prerequisite.Skill && skill.Level >= prerequisite.Level)))
                .OrderBy(pair => pair.Owned.Id).ToArray();
            if (learnable.Length == 0)
                throw new InvalidDataException($"PVF has no initial skill eligible for a profession-{job} learning smoke test.");
            var choice = learnable[0];
            int pointCost = choice.Definition.Learning.Cost(choice.Owned.Level, choice.Owned.Level + 1,
                professionProgress.Character.FirstGrowType, professionProgress.Character.SecondGrowType);
            PersistProgress(database, professionRole.Id, professionProgress);
            var learnedProfession = store.BuySkills(professionAccount.Id, professionRole.Id, professionTemplate,
                archive, new(0, [new(choice.Owned.Id, 0, 1)]));
            var professionReload = new LocalStore(database).LoadCharacter(professionAccount.Id, professionRole.Id,
                professionTemplate, archive);
            int beforePoints = choice.Definition.Learning.Special ? professionProgress.State.Sfp : professionProgress.State.Sp;
            int afterPoints = choice.Definition.Learning.Special ? professionReload.State.Sfp : professionReload.State.Sp;
            Check(learnedProfession.Error == 0
                && professionReload.State.Skills.Single(skill => skill.Id == choice.Owned.Id).Level == choice.Owned.Level + 1
                && beforePoints - afterPoints == pointCost,
                $"profession-{job} learns a PVF-owned skill level using its correct SP/SFP pool");
        }
        Console.WriteLine("PASS native skill costs, level/awakening/prerequisite gates, SP/SFP accounting, ordered batches and atomic persistence");
    }

    private static void PersistProgress(string database, int characterId, LoadedCharacter loaded)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        db.Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE characters SET level=$level WHERE id=$id";
        command.Parameters.AddWithValue("$level", loaded.Character.Level);
        command.Parameters.AddWithValue("$id", characterId);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Could not persist isolated profession skill level.");
        command.Parameters.Clear();
        command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
        command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(loaded.State));
        command.Parameters.AddWithValue("$id", characterId);
        if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("Could not persist isolated profession skill state.");
        transaction.Commit();
    }

    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native skill purchase selftest failed: " + operation); }
}
