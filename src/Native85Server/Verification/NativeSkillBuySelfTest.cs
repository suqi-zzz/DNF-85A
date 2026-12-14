using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;
using Native85Server.Runtime;
using Client = Native85Server.Verification.NativeNetworkRecoverySelfTest.Client;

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
        VerifyCostRange();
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
        var prior = awakeningContext with
        {
            Character = awakeningContext.Character with { Level = 54 },
            State = awakeningContext.State with { Experience = NativeCharacterInitialData.LevelExperience(archive, 55) - 1,
                Skills = [..awakeningContext.State.Skills.Where(s => s.Id != 19 && s.Slot != 199), new(199, 19, 1)] }
        };
        var promoted = NativeExperience.Add(prior, 1, template, archive);
        Check(promoted.Character.Level == 55 && promoted.State.Skills.Single(s => s.Id == 19) == new WorldSkill(199, 19, 2)
            && promoted.State.Sp == prior.State.Sp + NativeCharacterInitialData.SpAtLevelUp(archive, 55)
            && promoted.State.Sfp == prior.State.Sfp + 1, "awakening level changes in place at the real EXP threshold without charging skill points");
        var stale = promoted.State with { Skills = [..promoted.State.Skills.Where(s => s.Id != 19), new(199, 19, 7)] };
        var grants = NativeCharacterSkillGrants.For(archive);
        var normalized = grants.ReconcileAwakening(promoted.Character, stale);
        Check(normalized.Skills.Single(s => s.Id == 19) == new WorldSkill(199, 19, 2)
            && ReferenceEquals(normalized, grants.ReconcileAwakening(promoted.Character, normalized))
            && ReferenceEquals(stale, grants.ReconcileAwakening(learner.Character, stale)),
            "fixed skill reconciliation lowers an excess saved level once and skips an unawakened character");
        var full = promoted.State with { Skills = Enumerable.Range(0, 204).Select(i => new WorldSkill((byte)i, 1, 1)).ToArray() };
        Check(ReferenceEquals(full, grants.ReconcileAwakening(promoted.Character, full)), "full skill storage preserves its occupants");
        var zeroAmount = SkillPackets.ReadBuy(new byte[] { 0, 1, 1, 0, 0 }.Concat(Enumerable.Repeat((byte)0xA5, 11)).ToArray());
        Check(zeroAmount.Entries.Single().Amount == 1, "native zero requested amount means one level");
        Check(store.BuySkills(account.Id, learner.Character.Id, template, archive, new(1, [new(1, 0, 1)])).Error == 19,
            "an unavailable independent tree never becomes a successful action on the current tree");
        var regroupedRole = Create("SkillRegroup", 5);
        var originalSkill = catalog.Get(11, 1);
        var paid = Buy(regroupedRole, new SkillBuyEntry(originalSkill.Id, 0, 1));
        Check(paid.Error == 0, "learn the first paid level before the PVF grouping changes");
        var originalSlot = paid.Changes.Single().Slot;
        byte storedSlot = checked((byte)Enumerable.Range(6, 192).First(slot =>
            NativeSkillCatalog.SlotGroup(slot) == originalSkill.Group && paid.Loaded.State.Skills.All(skill => skill.Slot != slot)));
        var stored = store.MoveSkillSlots(account.Id, regroupedRole.Character.Id, template, archive,
            new(0, originalSlot, storedSlot));
        Check(stored.Error == 0, "store the existing skill in its original group");
        string reclassifiedPath = Path.Combine(directory, "skill-reclassified.pvf");
        byte[] regroupedScript = NativePvfFixture.AppendNumericSetting(archive, originalSkill.Resource,
            "[skill class]", 4, BitConverter.SingleToUInt32Bits(originalSkill.Group == 2 ? 0.75f : 4.75f));
        var characterTokens = archive.Tokens(template.Resource);
        int initial = NativePvfSections.FindUnique(characterTokens, template.Resource, "[initial value]");
        var skillRow = characterTokens.Skip(initial + 1).SkipWhile(token => token.Text != "[skill]").ToArray();
        int closing = Array.FindIndex(skillRow, token => token.Text == "[/skill]");
        int grantAt = Enumerable.Range(0, (closing - 1) / 2).Select(i => 1 + 2 * i)
            .Single(i => skillRow[i].Integer == originalSkill.Id && skillRow[i + 1].Integer == 1);
        var originalCharacter = archive.Read(template.Resource);
        int end = skillRow[closing].SourceOffset + 5;
        var replacement = originalCharacter[skillRow[0].SourceOffset..end];
        int idOffset = skillRow[grantAt].SourceOffset - skillRow[0].SourceOffset;
        int levelOffset = skillRow[grantAt + 1].SourceOffset - skillRow[0].SourceOffset;
        replacement[idOffset] = replacement[levelOffset] = 4;
        BinaryPrimitives.WriteSingleLittleEndian(replacement.AsSpan(idOffset + 1), originalSkill.Id + 0.75f);
        BinaryPrimitives.WriteSingleLittleEndian(replacement.AsSpan(levelOffset + 1), 2.75f);
        NativePvfFixture.Write(archive, reclassifiedPath, new Dictionary<string, byte[]>
        {
            [template.Resource] = [.. originalCharacter[..end], .. replacement, .. originalCharacter[end..]],
            [originalSkill.Resource] = NativePvfFixture.AppendNumericSetting(archive, originalSkill.Resource,
                "[purchase cost]", 4, BitConverter.SingleToUInt32Bits(23.75f), regroupedScript)
        });
        using (var reclassified = new NativePvfArchive(reclassifiedPath))
        {
            var revisedTemplate = CharacterTemplates.Load(reclassified)[11];
            var revisedSkill = NativeSkillCatalog.For(reclassified).Get(11, originalSkill.Id);
            var starterAccount = store.Login("skill-grant-update", 20, 1);
            Check(store.Create(starterAccount, "GrantUpdate"u8.ToArray(), revisedTemplate) == 0,
                "create a character with the replacement grant table");
            int starterId = store.Characters(starterAccount.Id).Single().Id;
            var starter = store.LoadCharacter(starterAccount.Id, starterId, revisedTemplate, reclassified);
            Check(starter.State.Skills.Single(skill => skill.Id == originalSkill.Id).Level == 2
                && NativeCharacterSkillGrants.For(reclassified).Mandatory(starter)[originalSkill.Id] == 2
                && template.Skills.Single(skill => skill.Id == originalSkill.Id).Level == 1
                && NativeCharacterSkillGrants.For(archive).Mandatory(starter)[originalSkill.Id] == 1,
                "creation and the refund floor use the last grant table of their own archive");
            Check(revisedSkill.Group != originalSkill.Group && revisedSkill.Learning.Cost(2, 3, 0, 0) == 23,
                "rebuild the skill catalog with its new group and replacement cost table");
            var purchase = store.BuySkills(account.Id, regroupedRole.Character.Id, revisedTemplate, reclassified,
                new(0, [new(originalSkill.Id, 0, 1)]));
            var persisted = new LocalStore(database).LoadCharacter(account.Id, regroupedRole.Character.Id, revisedTemplate, reclassified);
            Check(purchase.Error == 0 && purchase.Changes.Single() == new WorldSkill(storedSlot, originalSkill.Id, 3)
                && persisted.State.Skills.Single(skill => skill.Id == originalSkill.Id) == purchase.Changes.Single()
                && persisted.State.Sp == stored.Loaded.State.Sp - 23,
                "a PVF group change retains the original stored skill and debits the next level once");
        }
        var legacy = Create("SkillOldSlot", 5);
        const byte reservedSlot = 138;
        var reserved = legacy.State with
        {
            Skills = legacy.State.Skills.Select(skill => skill.Id == originalSkill.Id ? skill with { Slot = reservedSlot } : skill).ToArray()
        };
        string reservedDocument = JsonSerializer.Serialize(reserved);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
            command.Parameters.AddWithValue("$document", reservedDocument);
            command.Parameters.AddWithValue("$id", legacy.Character.Id);
            Check(command.ExecuteNonQuery() == 1, "prepare a legacy ordinary skill in a reserved slot");
        }
        Check(Buy(legacy, new SkillBuyEntry(originalSkill.Id, 0, 1)).Error == 21
            && JsonSerializer.Serialize(Reload(legacy).State) == reservedDocument,
            "legacy reserved-slot storage rejects duplicate learning without changing skills or points");
        var savedUpgrade = Buy(learner, new SkillBuyEntry(1, 0, 1));
        var savedPrerequisite = Buy(expert, new SkillBuyEntry(1, 0, 9));
        Check(savedUpgrade.Error == 0 && savedPrerequisite.Error == 0, "prepare existing paid skills under the original archive");
        VerifyPrerequisiteSlots(archive, database, store, savedPrerequisite.Loaded, template);
        VerifyReplacedSkillRules(archive, directory, database, store, savedUpgrade.Loaded, savedPrerequisite.Loaded, template);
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
        VerifyStealingMission(archive,Path.Combine(directory,"stealing-mission")).GetAwaiter().GetResult();
        Console.WriteLine("PASS native skill costs, level/awakening/prerequisite gates, SP/SFP accounting, ordered batches and atomic persistence");
    }

    private static async Task VerifyStealingMission(NativePvfArchive archive,string directory)
    {
        Directory.CreateDirectory(directory);
        string database=Path.Combine(directory,"native85.db"), live=Path.Combine(directory,"live.pvf");
        File.Copy(archive.Path,live);
        using var resources=new NativePvfResources(archive.Path,1);
        var template=resources.Templates[0];
        var store=new LocalStore(database);
        var account=store.Login("stealing-mission",20,1);
        Check(store.Create(account,"StealMission"u8.ToArray(),template)==0,"create isolated swordman");
        var role=store.Characters(account.Id).Single();
        LoadedCharacter Reload()=>store.LoadCharacter(account.Id,role.Id,template,archive);
        var leveled=NativeExperience.Add(Reload(),NativeCharacterInitialData.LevelExperience(archive,60),template,archive);
        PersistProgress(database,role.Id,leveled);
        var ranked=store.GmSetPvpGrade(leveled.Character,resources,10);
        var list=store.GmPvpMission(ranked.Character,resources,NativeGmOperation.ResetMissionList,0,0);
        int mission=list.Missions.Active[6].Id;
        const byte skill=50;
        var rules=resources.Skills.Get(role.Job,skill).Learning;
        Check(rules.IsStealable(0,0) && !ranked.State.Skills.Any(s=>s.Id==skill) && ranked.State.ClearedQuests[355]==0,
            "untrained Grand Wave and no legacy quest clearance");
        var other=store.GmPvpMission(ranked.Character,resources,NativeGmOperation.ClearMissionKind,1,0);
        Check(other.Cleared && !other.Missions.Cleared.Contains(mission),"unrelated mission cleared, stealing mission still active");
        using var input=new NativePvfArchive(live);
        using var log=File.CreateText(Path.Combine(directory,"session.log"));
        await using var host=new ServerHost(input,directory,log);
        input.Dispose();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var channel=resources.Channels.Single(c=>c.ChannelId==11);
        async Task<Client> Login()
        {
            var client=await Client.Connect(host,channel,timeout.Token);
            await client.Login(account.Login);await client.Select();return client;
        }
        async Task<byte[]> Buy(Client client)
        {
            await client.Send(29,[0,1,skill,0,1]);return (await client.ReadUntil(1,29)).Body;
        }
        await using var town=await Login();
        int before=Reload().State.Sp;
        Check((await Buy(town)).AsSpan(0,3).SequenceEqual(new byte[]{0,18,skill}) && Reload().State.Sp==before,
            "active stealing mission and unrelated clearance do not unlock learning");
        var clear=store.GmPvpMission(ranked.Character,resources,NativeGmOperation.ClearMissionKind,6,0);
        Check(clear.Cleared && clear.Missions.Cleared.Contains(mission),"actual mission clearance persisted");
        int firstCost=rules.Cost(0,1,0,0);
        Check((await Buy(town))[0]==1 && Reload().State.Sp==before-firstCost,"mission clearance unlocks the paid skill without quest 355");
        await town.DisposeAsync();
        await using var relog=await Login();
        var learned=Reload();
        Check(learned.State.Skills.Single(s=>s.Id==skill).Level==1 && learned.State.Sp==before-firstCost &&
            relog.Seen.Last(p=>p.Class==0 && p.Id==19).Body.AsSpan().StartsWith(WorldPackets.Skills(learned,resources.Skills)),
            "learned skill and charged balance reach the next selection");
        var index=NativeCharacterInitialData.Index(archive,"pvp_mission/mission.lst");
        string script="pvp_mission/"+index[mission];
        var series=clear.Missions.Active[1];
        string seriesPath="pvp_mission/"+index[series.Id];
        ushort revisedTarget=checked((ushort)(series.Target+3));
        string next=Path.Combine(directory,"reclassified.pvf");
        NativePvfFixture.Write(archive,next,new Dictionary<string,byte[]>{
            [script]=NativePvfFixture.ChangeAfter(archive,script,"[kind]",1,7),
            [seriesPath]=NativePvfFixture.ChangeAfter(archive,seriesPath,"[condition]",3,revisedTarget)
        });
        File.Move(next,live,true);
        Check((await Buy(relog)).AsSpan(0,3).SequenceEqual(new byte[]{0,18,skill}) && Reload().State.Sp==before-firstCost,
            "a newly reclassified mission no longer authorizes a purchase");
        var quests=(byte[])learned.State.ClearedQuests.Clone();quests[355]=1;
        PersistProgress(database,role.Id,learned with {State=learned.State with {ClearedQuests=quests}});
        Check((await Buy(relog))[0]==1 && Reload().State.Skills.Single(s=>s.Id==skill).Level==2 &&
            Reload().State.Sp==before-firstCost-rules.Cost(1,2,0,0),"legacy quest independently permits the next paid level");
        Console.WriteLine($"PASS town CMD29 stealing: mission {mission}, skill {skill}, first rank costs {firstCost} SP, relog, PVF reclassification and quest 355");
        await relog.DisposeAsync();
        await using(var updatedLogin=await Login())
        {
            var notice=new PacketReader(updatedLogin.Seen.Single(p=>p.Class==0 && p.Id==320).Body);
            int count=notice.Byte();
            var rows=Enumerable.Range(0,count).Select(_=>(Id:notice.U16(),Current:notice.U16(),Target:notice.U16())).ToArray();
            var row=rows.Single(x=>x.Id==series.Id);
            Check(row.Current==series.Current && row.Target==revisedTarget,
                $"mission {series.Id} on reselect expected progress {series.Current}/{revisedTarget}, received {row.Current}/{row.Target}");
            Check((notice.Bytes(32)[mission/8] & (1<<(mission%8)))!=0,"mission notice preserves the original clearance");
            notice.EndWithCipherTail();
            Console.WriteLine($"PASS town NOTI320: mission {series.Id} target {series.Target}->{row.Target}, prior progress {row.Current} preserved");
        }
        using var runtime=new NativePvfRuntime(live);
        using var bound=runtime.Acquire();
        void RejectMissionEdit(string path,string tag,uint value,string diagnostic)
        {
            NativePvfFixture.Write(archive,next,new Dictionary<string,byte[]>{[path]=NativePvfFixture.ChangeAfter(archive,path,tag,1,value)});
            File.Move(next,live,true);
            bool refused=false;
            try { using var invalid=runtime.Acquire(); }
            catch(InvalidDataException e) when(e.Message.Contains(diagnostic,StringComparison.OrdinalIgnoreCase)) { refused=true; }
            Check(refused,$"invalid mission {path} {tag}={value} must reject the candidate before publication");
        }
        RejectMissionEdit(script,"[kind]",36,script);
        int absent=Enumerable.Range(1,255).First(id=>!index.ContainsKey(id));
        string successor="pvp_mission/"+index[2];
        RejectMissionEdit(successor,"[prev mission]",(uint)absent,$"[prev mission] {absent}");
        Check(!bound.Resources.PvpMissions.HasClearedStealingMission(clear.Missions),
            "a bound generation continues using its reclassified mission");
        File.Copy(archive.Path,next);File.Move(next,live,true);
        using var restored=runtime.Acquire();
        Check(restored.Resources.Generation==bound.Resources.Generation+1 &&
            restored.Resources.PvpMissions.HasClearedStealingMission(clear.Missions),
            "only the repaired candidate publishes a generation and restores eligibility");
        Console.WriteLine($"PASS mission candidate: invalid kind and absent predecessor {absent} refused; old lease retains kind 7, repaired generation restores kind 6");
    }

    private static void VerifyPrerequisiteSlots(NativePvfArchive archive, string database, LocalStore store,
        LoadedCharacter owner, CharacterTemplate template)
    {
        int account = owner.Character.AccountId, character = owner.Character.Id;
        var required = NativeSkillCatalog.For(archive).Get(template.Job, 1);
        byte wrongSlot = (byte)(6 + 48 * ((required.Group + 1) % 4));
        WorldSkill[] Place(byte slot) => [..owner.State.Skills.Where(s => s.Id != required.Id && s.Slot != slot),
            new(slot, required.Id, 10)];
        var misplaced = Place(wrongSlot);
        var extended = Place(203);
        PersistProgress(database, character, owner with { State = owner.State with { Skills = misplaced } });
        Check(store.BuySkills(account, character, template, archive, new(0, [new(210, 0, 1)])).Error == 18,
            "a prerequisite stored in the wrong PVF group cannot authorize learning");
        PersistProgress(database, character, owner with { State = owner.State with { Skills = extended } });
        var bought = store.BuySkills(account, character, template, archive, new(0, [new(210, 0, 1)]));
        Check(bought.Error == 0, "an extended shortcut qualifies a prerequisite in the pending purchase buffer");
        var dependent = bought.Changes.Single();
        var state = bought.Loaded.State with { Skills = [..misplaced, dependent],
            InactiveSkillTree = new([..extended, dependent], bought.Loaded.State.Sp, bought.Loaded.State.Sfp) };
        PersistProgress(database, character, owner with { State = state });
        var refunds = new List<NativeTreeRefund>();
        var refreshed = store.RefreshSkillTrees(account, character, template, archive, refunds, false);
        Check(refunds.Count == 1 && refunds[0].Tree == 0 && refunds[0].Rows.Single() == new NativeSkillReturn(210, 1, 0, 1)
            && refreshed.State.Skills.All(s => s.Id != dependent.Id) && refreshed.State.Sfp == state.Sfp + 1
            && refreshed.State.GetSkillTree(1).Skills.Contains(dependent) && refreshed.State.GetSkillTree(1).Sfp == state.Sfp,
            "the saved tree with the misplaced prerequisite alone receives the refund");
        refunds.Clear();
        var reloaded = new LocalStore(database).RefreshSkillTrees(account, character, template, archive, refunds, false);
        Check(refunds.Count == 0 && reloaded.State.Sfp == refreshed.State.Sfp,
            "reopening the repaired character cannot refund the removed rank again");
        var reserved = required with { Group = 2 };
        var slots = new[] { new WorldSkill(149, required.Id, 10), new WorldSkill(198, required.Id, 2) }
            .ToDictionary(s => (int)s.Slot);
        Check(reserved.IsMastered(slots, 10, checkExtensionBeforeGroup: false)
            && !reserved.IsMastered(slots, 10, checkExtensionBeforeGroup: true),
            "group 2 includes slot 149 and both native overloads honor their own search order");
        var towns=NativeTownCatalog.For(archive);
        var blacklist=NativeBlacklistRules.Load(archive);
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        LoadedCharacter Select() => store.EnterTownOnSelection(account,character,template,archive,towns,
            owner.State.FatigueDayStartUtc??now,owner.State.MaximumFatigue,blacklist,now,refunds);
        PersistProgress(database,character,owner with {State=state});
        refunds.Clear();
        var selected=Select();
        var learned=selected.State.Skills.Where(s=>s.Id==required.Id).ToArray();
        int free=template.Skills.Single(s=>s.Id==required.Id).Level;
        Check(learned.Any(s=>s.Slot==wrongSlot && s.Level==10) && learned.Any(s=>s.Slot!=wrongSlot && s.Level==free),
            "selection must restore a missing initial skill in its native group while keeping the old misplaced slot");
        Check(refunds.Count==1 && refunds[0].Rows.Single()==new NativeSkillReturn(210,1,0,1),
            "restoring the initial skill does not retroactively qualify its dependent or change the other tree");
        var upgraded=store.BuySkills(account,character,template,archive,new(0,[new(required.Id,0,1)]));
        Check(upgraded.Error==0 && upgraded.Changes.Single().Level==free+1 && upgraded.Changes.Single().Slot!=wrongSlot,
            "learning after repair must use the visible rank and leave its legacy duplicate untouched");
        refunds.Clear();
        var reopened=Select();
        Check(refunds.Count==0 && reopened.State.Sp==upgraded.Loaded.State.Sp && reopened.State.Sfp==selected.State.Sfp &&
            reopened.State.Skills.Contains(upgraded.Changes.Single()) && reopened.State.Skills.Any(s=>s.Id==required.Id && s.Slot==wrongSlot && s.Level==10),
            "reselection must keep the purchase without a second refund");
        byte groupSlot=(byte)(6+48*required.Group);
        var copies=reopened.State.Skills.Where(s=>s.Id!=required.Id && s.Slot!=groupSlot && s.Slot!=198)
            .Append(new(groupSlot,required.Id,1)).Append(new(198,required.Id,10)).ToArray();
        PersistProgress(database,character,reopened with {State=reopened.State with {Skills=copies}});
        var mixed=store.BuySkills(account,character,template,archive,new(0,[new(required.Id,1,2),new(required.Id,0,1)]));
        Check(mixed.Error==21 && store.LoadCharacter(account,character,template,archive).State.Skills.SequenceEqual(copies),
            "a batch first validates the class-group copy before the extended shortcut and rejects without mutation");
        var single=store.BuySkills(account,character,template,archive,new(0,[new(required.Id,0,1)]));
        Check(single.Error==0 && single.Changes.Single()==new WorldSkill(198,required.Id,11),
            "single purchase changes the extended shortcut before the class-group copy");
        var batch=store.BuySkills(account,character,template,archive,new(0,[new(required.Id,0,1),new(required.Id,0,1)]));
        Check(batch.Error==0 && batch.Changes.SequenceEqual(new WorldSkill[]{new(198,required.Id,12),new(198,required.Id,13)})
            && batch.Loaded.State.Skills.Contains(new(groupSlot,required.Id,1)),
            "validated batch applies each rank to the live shortcut and preserves the group copy");
        PersistProgress(database, character, owner);
    }

    private static void VerifyReplacedSkillRules(NativePvfArchive archive, string directory, string database, LocalStore store,
        LoadedCharacter learner, LoadedCharacter expert, CharacterTemplate template)
    {
        byte job = template.Job;
        var original = NativeSkillCatalog.For(archive);
        var learned = original.Get(job, 1);
        var enhancement = original.Get(job, 210);
        string listPath = "skill/" + NativeCharacterInitialData.Index(archive, "skill/skilllist.lst")[job];
        var indexed = NativeCharacterInitialData.Index(archive, listPath).Keys.Where(id => id is >= 1 and <= byte.MaxValue and not (>= 200 and <= 208))
            .Order().Select(id => original.Get(job, (byte)id)).ToArray();
        var referenced = indexed.SelectMany(skill => skill.Learning.Prerequisites).Select(entry => entry.Skill).ToHashSet();
        var mandatory = NativeCharacterSkillGrants.For(archive).Mandatory(learner);
        var withdrawn = indexed.First(skill => skill.Id != enhancement.Id && !referenced.Contains(skill.Id)
            && !mandatory.ContainsKey(skill.Id) && learner.State.Skills.All(saved => saved.Id != skill.Id));
        byte slot = checked((byte)Enumerable.Range(6, 192).First(at => NativeSkillCatalog.SlotGroup(at) == withdrawn.Group
            && learner.State.Skills.All(saved => saved.Slot != at)));
        var historical = new WorldSkill(slot, withdrawn.Id, 1);
        learner = learner with { State = learner.State with { Skills = learner.State.Skills.Append(historical).OrderBy(skill => skill.Slot).ToArray() } };
        PersistProgress(database, learner.Character.Id, learner);

        var listTokens = archive.Tokens(listPath);
        int row = Enumerable.Range(0, listTokens.Count / 2).Select(index => index * 2)
            .Single(at => listTokens[at].Integer == withdrawn.Id);
        int start = listTokens[row].SourceOffset, end = listTokens[row + 1].SourceOffset + 5;
        Check(start >= 2 && string.Equals(listTokens[row].SourcePath, listPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(listTokens[row + 1].SourcePath, listPath, StringComparison.OrdinalIgnoreCase),
            "the withdrawn skill is registered in the real list file");
        var list = archive.Read(listPath);

        var tag = archive.Tokens(enhancement.Resource).First(token => token.Type == 5 && token.Text == "[pre required skill]");
        byte[] earlierTable = new byte[15];
        earlierTable[0] = 5;
        BinaryPrimitives.WriteUInt32LittleEndian(earlierTable.AsSpan(1), tag.Raw);
        earlierTable[5] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(earlierTable.AsSpan(6), learned.Id);
        earlierTable[10] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(earlierTable.AsSpan(11), 11);
        var enhancementScript = archive.Read(enhancement.Resource);
        string path = Path.Combine(directory, "skill-replaced-rules.pvf");
        NativePvfFixture.Write(archive, path, new Dictionary<string, byte[]>
        {
            [learned.Resource] = NativePvfFixture.AppendNumericSetting(archive, learned.Resource, "[required level]", 2, 99),
            [enhancement.Resource] = [..enhancementScript[..2], ..earlierTable, ..enhancementScript[2..]],
            [listPath] = [..list[..start], ..list[end..]]
        });
        using var changed = new NativePvfArchive(path);
        var updated = NativeSkillCatalog.For(changed);
        updated.ValidateJobs([job]);
        var currentTemplate = CharacterTemplates.Load(changed)[job];
        NativeSkillBuyResult Apply(LoadedCharacter owner, SkillBuyEntry entry) => store.BuySkills(owner.Character.AccountId,
            owner.Character.Id, currentTemplate, changed, new(0, [entry]));
        LoadedCharacter Reload(LoadedCharacter owner) => store.LoadCharacter(owner.Character.AccountId,
            owner.Character.Id, currentTemplate, changed);
        string before = JsonSerializer.Serialize(learner.State);
        Check(updated.Get(job, learned.Id).Learning.RequiredLevel == 99
            && Apply(learner, new(learned.Id, 0, 1)).Error == 18 && JsonSerializer.Serialize(Reload(learner).State) == before,
            "a later required-level setting blocks only the next upgrade and preserves the existing skill, points and inventory");
        Check(updated.Get(job, enhancement.Id).Learning.Prerequisites.SequenceEqual(enhancement.Learning.Prerequisites)
            && Apply(expert, new(enhancement.Id, 0, 1)).Error == 0,
            "the later prerequisite table replaces the earlier one rather than blocking a qualified purchase");

        Check(updated.Find(job, withdrawn.Id) == null && Apply(learner, new(withdrawn.Id, 1, 1)).Error == 21
            && JsonSerializer.Serialize(Reload(learner).State) == before,
            "an explicit refund of a withdrawn definition leaves the saved record and balances intact");
        var refunded = Apply(learner, new(learned.Id, 1, 1));
        var saved = Reload(learner).State;
        Check(refunded.Error == 0 && saved.Skills.Single(skill => skill.Id == withdrawn.Id) == historical
            && saved.Skills.Single(skill => skill.Id == learned.Id) == refunded.Changes.Single()
            && saved.Sp == learner.State.Sp + learned.Learning.Cost(1, 2, 0, 0) && saved.Sfp == learner.State.Sfp,
            "a current skill can be refunded without modifying an unrelated learned skill removed from the PVF");
        var savedAfterUnknown = learner.State.Skills.Select(s => s.Id == historical.Id ? s with { Slot = 0 }
            : s.Id == learned.Id ? s with { Slot = 203 } : s)
            .Where(s => s.Slot != 0 || s.Id == historical.Id).ToArray();
        var retained = NativeCharacterSkillGrants.For(changed).ReconcileOwnedSkills(learner.Character,
            learner.State with { Skills = savedAfterUnknown }, []);
        Check(retained.Skills.Contains(new WorldSkill(0, historical.Id, historical.Level))
            && retained.Skills.Contains(savedAfterUnknown.Single(s => s.Id == learned.Id)) && retained.Sp == learner.State.Sp,
            "an unregistered definition stops this tree before a later over-level record");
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

    private static void VerifyCostRange()
    {
        static ScriptToken Int(uint value) => new(2, value, null);
        var large = NativeSkillLearning.Parse(tag => tag switch
        {
            "[purchase cost]" => [Int(int.MaxValue), Int(int.MaxValue), Int(int.MaxValue)],
            "[steel learning skill]" => [Int(1), Int(0), Int(int.MaxValue), Int(0)],
            _ => []
        }, [], false, "isolated skill expense fixture");
        bool rangeRejected = false;
        try { _ = large.Cost(0, 3, 0, 0); }
        catch (InvalidDataException) { rangeRejected = true; }
        Check(rangeRejected, "wide skill cost calculations route out-of-range PVF expense through the normal data error");
    }

    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native skill purchase selftest failed: " + operation); }
}
