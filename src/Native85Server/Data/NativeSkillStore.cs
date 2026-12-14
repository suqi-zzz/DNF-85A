using Native85Server.Protocol;

namespace Native85Server.Data;

internal sealed record NativeSkillMoveResult(LoadedCharacter Loaded, byte Error);
internal sealed record NativeSkillBuyResult(LoadedCharacter Loaded, byte Error, byte FailedSkill,
    IReadOnlyList<WorldSkill> Changes)
{
    internal byte RefundReason { get; init; }
}

internal sealed partial class LocalStore
{
    internal (LoadedCharacter? Owner,byte Error,byte Tree) ResetSkills(LocalCharacter role,NativePvfResources resources,
        byte requested)
    {
        using var db=Open(); using var tx=db.BeginTransaction(deferred:false);
        var template=resources.Templates[role.Job];
        var owner=LoadCharacter(db,tx,role.AccountId,role.Id,template,resources.Archive);
        if (!owner.State.MatchesSkillTree(requested)) return (null,19,0);
        byte tree=owner.State.SkillTreeIndex==1 ? (byte)1 : (byte)0;
        bool fair=owner.State.DungeonSkillData!=null;
        if(fair && owner.Character.PvpRecord.Grade<=9) return (null,12,tree);
        var initial=fair ? NativeFairSkillRules.For(resources.Archive).Tree(owner,resources.Archive,true)
            : NativeCharacterSkillGrants.For(resources.Archive).InitialDungeonTree(owner,template);
        // clear_all_skills clears the SP and mastered skills. _ResetSFPoint only writes above level 49.
        var state=owner.State with { Skills=initial.Skills, Sp=initial.Sp, Sfp=!fair && owner.Character.Level>49 ? initial.Sfp : owner.State.Sfp };
        if (role.Job==NativeComboSkills.Job && state.ComboTrees.ContainsKey(tree))
        {
            var combos=state.ComboTrees.ToDictionary();
            combos.Remove(tree); state=state with {ComboTrees=combos};
        }
        ValidateWorldState(role,state); SaveWorldDocument(db,tx,role.Id,state); tx.Commit();
        return (owner with {State=state},0,tree);
    }

    internal (LoadedCharacter Owner, bool Switched) SwitchSkillTree(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, sbyte expected)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            if (expected is not (0 or 1) || expected != owner.State.SkillTreeIndex) return (owner, false);
            var current = owner.State.ActiveSkillTree();
            var next = owner.State.InactiveSkillTree!;
            var state = owner.State with { Skills = next.Skills, Sp = next.Sp, Sfp = next.Sfp, InactiveSkillTree = current,
                SkillTreeIndex = (sbyte)(1 - expected) };
            ValidateWorldState(owner.Character, state);
            SaveWorldDocument(db, tx, characterId, state);
            tx.Commit();
            return (owner with { State = state }, true);
        }
    }

    internal LoadedCharacter RefreshSkillTrees(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, List<NativeTreeRefund> refunds, bool pvpSkillTree)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var grants = NativeCharacterSkillGrants.For(archive);
            var state = pvpSkillTree ? grants.ReconcileAwakening(owner.Character, owner.State) : grants.ReconcileOwnedSkills(owner.Character, owner.State, refunds);
            if (!ReferenceEquals(owner.State, state))
            {
                ValidateWorldState(owner.Character, state);
                SaveWorldDocument(db, tx, characterId, state);
            }
            tx.Commit();
            return owner with { State = state };
        }
    }

    internal (LoadedCharacter Loaded, ushort Error) SetSkillCommands(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, SkillCommandChange[]? changes)
    {
        lock (_gate)
        {
            using var db = Open();
            using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            if (changes is { Length: > 49 }) return (owner, 252);
            if (changes == null && owner.State.SkillCommands.Count == 0) return (owner, 252);
            var commands = new Dictionary<ushort, byte[]>(owner.State.SkillCommands);
            ushort error = 0;
            if (changes == null) commands.Clear();
            else
            {
                var skills = NativeSkillCatalog.For(archive);
                foreach (var change in changes)
                {
                    var skill = change.Skill <= byte.MaxValue ? skills.Find(owner.Character.Job, (byte)change.Skill) : null;
                    if (skill == null) error = 252;
                    else if (!skill.CanCustomizeCommand) error = 249;
                    else if (change.Keys.Length is 0 or > 5) error = 251;
                    else if (change.Keys.Any(key => key > 8) || change.Keys[^1] is < 4 or 7) error = 250;
                    if (error != 0)
                    {
                        // The native dispatcher restores every command to default on an invalid entry.
                        commands.Clear();
                        break;
                    }
                    commands[change.Skill] = change.Keys.Select(key => key == 8 ? (byte)7 : key).ToArray();
                }
            }
            if (commands.Count == owner.State.SkillCommands.Count && commands.All(entry =>
                owner.State.SkillCommands.TryGetValue(entry.Key, out var old) && entry.Value.AsSpan().SequenceEqual(old)))
                return (owner, error);
            var updated = owner.State with { SkillCommands = commands };
            ValidateWorldState(owner.Character, updated);
            SaveWorldAndItems(db, tx, characterId, updated);
            tx.Commit();
            return (owner with { State = updated }, error);
        }
    }

    internal NativeSkillBuyResult BuySkills(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, SkillBuyRequest request)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (request.Entries.Length>1 && loaded.State.Skills.GroupBy(skill=>skill.Id).Any(group=>group.Count()>1))
            {
                // Only duplicate IDs can resolve to different slots in the temporary and live trees.
                var preview=PlanSkillActions(loaded,archive,request,preview:true);
                if(preview.Error!=0) return preview;
            }
            var planned = PlanSkillActions(loaded, archive, request,
                (entry, rules) => BuyGuildSkill(db, transaction, loaded.Character, entry, rules));
            if (planned.Error != 0) return planned;
            SaveWorldAndItems(db, transaction, characterId, planned.Loaded.State); transaction.Commit();
            return planned;
        }
    }

    private static NativeSkillBuyResult PlanSkillActions(LoadedCharacter loaded, NativePvfArchive archive, SkillBuyRequest request,
        Func<SkillBuyEntry, NativeSkillLearning, (byte Error, byte Level)>? guildPurchase = null,bool preview=false)
    {
        NativeSkillBuyResult Reject(byte error, byte id, byte refundReason = 0) =>
            new(loaded, error, id, []) { RefundReason = refundReason };
        if (request.Entries.Length is 0 or > 70) throw new InvalidDataException("原生技能学习请求数量无效。");
        if (!loaded.State.MatchesSkillTree(request.Tree) && request.Entries.Any(e => e.Id is < 200 or > 208))
            return Reject(19, request.Entries[0].Id);
        var catalog = NativeSkillCatalog.For(archive);
        var slots = loaded.State.Skills.ToDictionary(skill => (int)skill.Slot);
        var ownedSkills = slots.Values.Where(skill => NativeSkillCatalog.SlotGroup(skill.Slot) != 4);
        var changes = new List<WorldSkill>(); int sp = loaded.State.Sp, sfp = loaded.State.Sfp;
        bool fair = loaded.State.DungeonSkillData != null;
        IReadOnlyDictionary<byte, int>? mandatory = null;
        foreach (var entry in request.Entries)
        {
            if (entry.Kind > 1) return Reject(19, entry.Id, 7);
            if (entry.Id is >= 200 and <= 208)
            {
                if(preview && entry.Kind==0) continue; // The original batch delegates guild purchases only in the commit pass.
                if (entry.Kind != 0 || guildPurchase == null) return Reject(19, entry.Id, 7);
                var guildSkill = catalog.Find(loaded.Character.Job, entry.Id);
                if (guildSkill == null) return Reject(21, entry.Id);
                var bought = guildPurchase(entry, guildSkill.Learning);
                if (bought.Error != 0) return Reject(bought.Error, entry.Id);
                changes.Add(new WorldSkill(byte.MaxValue, entry.Id, bought.Level));
                continue;
            }
            var skill = catalog.Find(loaded.Character.Job, entry.Id);
            if (skill == null) return Reject(21, entry.Id, entry.Kind == 1 ? (byte)19 : (byte)0);
            if (entry.Kind == 1 && fair && (skill.Group == 4 || loaded.Character.PvpRecord.Grade <= 9))
                return Reject(21, entry.Id, 7);
            var rules = skill.Learning;
            int first = loaded.Character.FirstGrowType, second = loaded.Character.SecondGrowType;
            var ownedSkill = skill.FindOwnedSlot(slots,checkExtensionBeforeGroup:!preview);
            if(ownedSkill==null || NativeSkillCatalog.SlotGroup(ownedSkill.Slot)==4)
            {
                // Keep a single historical rank addressable after a PVF group change.
                var historical=ownedSkills.Where(s=>s.Id==entry.Id).Take(2).ToArray();
                ownedSkill=historical.Length==1 ? historical[0] : null;
            }
            // Older stores could put normal group-two skills in reserved slots.
            // Keep such a record intact until it can be repaired explicitly.
            if (ownedSkill == null && slots.Values.Any(saved => saved.Id == entry.Id))
                return Reject(21, entry.Id);
            int slot = ownedSkill == null ? -1 : ownedSkill.Slot, oldLevel = ownedSkill?.Level ?? 0;
            int amount = entry.Amount == 0 ? 1 : entry.Amount, target = oldLevel + amount;
            if (entry.Kind == 1)
            {
                if (slot < 0 || amount > oldLevel) return Reject(21, entry.Id, 19);
                if (skill.Group == 4 || NativeExpertJobCatalog.For(archive).IsGivenSkill(loaded.State.ExpertJobType, entry.Id))
                    return Reject(91, entry.Id, 7);
                int remaining = oldLevel - amount;
                mandatory ??= fair ? NativeFairSkillRules.For(archive).FreeLevels(loaded.Character)
                    : NativeCharacterSkillGrants.For(archive).Mandatory(loaded);
                if (mandatory == null) return Reject(21, entry.Id, 19);
                if (remaining < mandatory.GetValueOrDefault(entry.Id)) return Reject(21, entry.Id, 7);
                foreach (var owned in ownedSkills)
                {
                    var dependent = catalog.Find(loaded.Character.Job, owned.Id);
                    if (dependent != null && dependent.Learning.Prerequisites.Any(pre => pre.Skill == entry.Id && remaining < pre.Level))
                        return Reject(21, entry.Id, 20);
                }
                int refund = rules.Cost(remaining, oldLevel, first, second);
                if (refund < 0 || (long)(rules.Special ? sfp : sp) + refund > int.MaxValue) return Reject(1, entry.Id);
                if (rules.Special) sfp += refund; else sp += refund;
                if (remaining == 0) slots.Remove(slot);
                else slots[slot] = slots[slot] with { Level = checked((byte)remaining) };
                changes.Add(new(checked((byte)slot), entry.Id, checked((byte)remaining)));
                continue;
            }
            int effectiveLevel = loaded.Character.Level + loaded.Character.ContractSkillLevels;
            if (rules.IsStealable(first, second))
            {
                if (loaded.State.ClearedQuests[355] != 1 && (loaded.State.PvpMissions is not { } missions ||
                    !NativePvpMissionBook.For(archive).HasClearedStealingMission(missions))) return Reject(18, entry.Id);
                effectiveLevel -= rules.StealLevelPenalty;
            }
            if (fair)
            {
                if (rules.RequiredRank > loaded.Character.PvpRecord.Grade) return Reject(18, entry.Id);
                effectiveLevel = CharacterDisplayRules.RevisedLevel;
            }
            if (!rules.CanLearn(effectiveLevel, first, second, target)) return Reject(18, entry.Id);
            foreach (var prerequisite in rules.Prerequisites)
            {
                var required = catalog.Find(loaded.Character.Job, prerequisite.Skill)
                    ?? throw new InvalidDataException($"技能 {skill.Resource} 缺少前置技能资源 {prerequisite.Skill}。");
                if (!required.IsMastered(slots, prerequisite.Level, checkExtensionBeforeGroup: false))
                    return Reject(18, entry.Id);
            }
            int cost = rules.Cost(oldLevel, target, first, second);
            if (cost < 0) return Reject(1, entry.Id);
            if ((rules.Special ? sfp : sp) < cost) return Reject(22, entry.Id);
            if (slot < 0)
            {
                slot = skill.FindFreeSlot(loaded.Character.Job, slots.Keys.ToHashSet());
                if (slot < 0) return Reject(21, entry.Id);
            }
            if (rules.Special) sfp -= cost; else sp -= cost;
            var changed = new WorldSkill(checked((byte)slot), skill.Id, checked((byte)target));
            slots[slot] = changed; changes.Add(changed);
        }
        var updated = loaded.State with { Skills = slots.Values.OrderBy(skill => skill.Slot).ToArray(), Sp = sp, Sfp = sfp };
        ValidateWorldState(loaded.Character, updated);
        return new(loaded with { State = updated }, 0, 0, changes);
    }

    internal NativeSkillMoveResult MoveSkillSlots(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, SkillMoveRequest request)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            NativeSkillMoveResult Reject(byte error) => new(loaded, error);
            if (!loaded.State.MatchesSkillTree(request.Tree)) return Reject(19);
            if (loaded.Character.Job == 9 && (request.Source <= 5 || request.Destination <= 5)) return Reject(19);
            var source = loaded.State.Skills.SingleOrDefault(skill => skill.Slot == request.Source);
            var destination = loaded.State.Skills.SingleOrDefault(skill => skill.Slot == request.Destination);
            if (source == null && destination == null) return Reject(21);
            var catalog = NativeSkillCatalog.For(archive);
            var sourceSkill = source == null ? null : catalog.Find(loaded.Character.Job, source.Id);
            var destinationSkill = destination == null ? null : catalog.Find(loaded.Character.Job, destination.Id);
            if (sourceSkill == null && destinationSkill == null) return Reject(1);
            int sourceGroup = NativeSkillCatalog.SlotGroup(request.Source), destinationGroup = NativeSkillCatalog.SlotGroup(request.Destination);
            if (sourceGroup == 6 || destinationGroup == 6) return Reject(1);
            if (sourceGroup == 4 || destinationGroup == 4) return Reject(19);
            bool Fits(NativeSkillDefinition? skill, int group) => skill != null && (group == -1 ? skill.Active : skill.Group == group);
            bool bothQuick = sourceSkill != null && destinationSkill != null && sourceGroup == -1 && destinationGroup == -1;
            if (!bothQuick && ((!Fits(sourceSkill, destinationGroup) && source != null)
                || (!Fits(destinationSkill, sourceGroup) && destination != null))) return Reject(19);
            if (source == destination) { transaction.Commit(); return new(loaded, 0); }
            var skills = loaded.State.Skills.Where(skill => skill != source && skill != destination).ToList();
            if (source != null) skills.Add(source with { Slot = request.Destination });
            if (destination != null) skills.Add(destination with { Slot = request.Source });
            var updated = loaded.State with { Skills = skills.OrderBy(skill => skill.Slot).ToArray() };
            updated=NativeComboSkills.RemoveExtensionDuplicates(updated,template);
            ValidateWorldState(loaded.Character, updated);
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0);
        }
    }
}
