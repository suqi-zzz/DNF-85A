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
    internal NativeSkillBuyResult BuySkills(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, SkillBuyRequest request)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            var planned = PlanSkillActions(loaded, archive, request);
            if (planned.Error != 0) return planned;
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, planned.Loaded.State); transaction.Commit();
            return planned;
        }
    }

    private static NativeSkillBuyResult PlanSkillActions(LoadedCharacter loaded, NativePvfArchive archive, SkillBuyRequest request)
    {
        NativeSkillBuyResult Reject(byte error, byte id, byte refundReason = 0) =>
            new(loaded, error, id, []) { RefundReason = refundReason };
        if (request.Entries.Length is 0 or > 70) throw new InvalidDataException("原生技能学习请求数量无效。");
        if (loaded.State.SkillTreeIndex == 1 || request.Tree == 1) return Reject(19, request.Entries[0].Id);
        var catalog = NativeSkillCatalog.For(archive);
        var slots = loaded.State.Skills.ToDictionary(skill => (int)skill.Slot);
        var changes = new List<WorldSkill>(); int sp = loaded.State.Sp, sfp = loaded.State.Sfp;
        IReadOnlyDictionary<byte, int>? mandatory = null;
        static IEnumerable<int> Storage(int group) => group switch
        {
            0 => Enumerable.Range(6, 48), 1 => Enumerable.Range(54, 48),
            2 => Enumerable.Range(102, 48), 3 => Enumerable.Range(150, 48), _ => []
        };
        int Find(NativeSkillDefinition skill)
        {
            var order = Enumerable.Range(0, 6).Concat(Enumerable.Range(198, 6)).Concat(Storage(skill.Group));
            return order.FirstOrDefault(slot => slots.TryGetValue(slot, out var owned) && owned.Id == skill.Id, -1);
        }
        foreach (var entry in request.Entries)
        {
            // Guild authority and the independent second tree require
            // their own owners; never turn them into normal skill actions.
            if (entry.Kind > 1 || entry.Id is >= 200 and <= 208) return Reject(19, entry.Id, 7);
            var skill = catalog.Find(loaded.Character.Job, entry.Id);
            if (skill == null) return Reject(21, entry.Id, entry.Kind == 1 ? (byte)19 : (byte)0);
            var rules = skill.Learning;
            int first = loaded.Character.FirstGrowType, second = loaded.Character.SecondGrowType;
            int slot = Find(skill), oldLevel = slot < 0 ? 0 : slots[slot].Level;
            int amount = entry.Amount == 0 ? 1 : entry.Amount, target = oldLevel + amount;
            if (entry.Kind == 1)
            {
                if (slot < 0 || amount > oldLevel) return Reject(21, entry.Id, 19);
                if (skill.Group == 4 || NativeExpertJobCatalog.For(archive).IsGivenSkill(loaded.State.ExpertJobType, entry.Id))
                    return Reject(91, entry.Id, 7);
                int remaining = oldLevel - amount;
                mandatory ??= NativeCharacterSkillGrants.For(archive).Mandatory(loaded);
                if (remaining < mandatory.GetValueOrDefault(entry.Id)) return Reject(21, entry.Id, 7);
                foreach (var owned in slots.Values)
                {
                    var dependent = catalog.Get(loaded.Character.Job, owned.Id);
                    if (dependent.Learning.Prerequisites.Any(pre => pre.Skill == entry.Id && remaining < pre.Level))
                        return Reject(21, entry.Id, 20);
                }
                int refund = rules.Cost(remaining, oldLevel, first, second);
                if (refund < 0 || (long)(rules.Special ? sfp : sp) + refund > ushort.MaxValue) return Reject(1, entry.Id);
                if (rules.Special) sfp += refund; else sp += refund;
                if (remaining == 0) slots.Remove(slot);
                else slots[slot] = slots[slot] with { Level = checked((byte)remaining) };
                changes.Add(new(checked((byte)slot), entry.Id, checked((byte)remaining)));
                continue;
            }
            int effectiveLevel = loaded.Character.Level;
            if (rules.IsStealable(first, second))
            {
                if (loaded.State.ClearedQuests[355] != 1) return Reject(18, entry.Id);
                effectiveLevel -= rules.StealLevelPenalty;
            }
            if (!rules.CanLearn(effectiveLevel, first, second, target)) return Reject(18, entry.Id);
            foreach (var prerequisite in rules.Prerequisites)
            {
                var pre = catalog.Find(loaded.Character.Job, prerequisite.Skill);
                if (pre == null) throw new InvalidDataException($"技能 {skill.Resource} 缺少前置技能资源 {prerequisite.Skill}。");
                int preSlot = Find(pre);
                if (preSlot < 0 || slots[preSlot].Level < prerequisite.Level) return Reject(18, entry.Id);
            }
            int cost = rules.Cost(oldLevel, target, first, second);
            if (cost < 0) return Reject(1, entry.Id);
            if ((rules.Special ? sfp : sp) < cost) return Reject(22, entry.Id);
            if (slot < 0)
            {
                IEnumerable<int> order = skill.Active && loaded.Character.Job != 9
                    ? Enumerable.Range(0, 6).Concat(Enumerable.Range(198, 6)).Concat(Storage(skill.Group)) : Storage(skill.Group);
                slot = order.FirstOrDefault(candidate => !slots.ContainsKey(candidate), -1);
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
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            NativeSkillMoveResult Reject(byte error) => new(loaded, error);
            // The independent second skill-tree data model is not present yet.
            if (loaded.State.SkillTreeIndex == 1 || request.Tree == 1) return Reject(19);
            if (loaded.Character.Job == 9 && (request.Source <= 5 || request.Destination <= 5)) return Reject(19);
            var source = loaded.State.Skills.SingleOrDefault(skill => skill.Slot == request.Source);
            var destination = loaded.State.Skills.SingleOrDefault(skill => skill.Slot == request.Destination);
            if (source == null && destination == null) return Reject(21);
            int sourceGroup = NativeSkillCatalog.SlotGroup(request.Source), destinationGroup = NativeSkillCatalog.SlotGroup(request.Destination);
            if (sourceGroup == 6 || destinationGroup == 6) return Reject(1);
            if (sourceGroup == 4 || destinationGroup == 4) return Reject(19);
            var catalog = NativeSkillCatalog.For(archive);
            var sourceSkill = source == null ? null : catalog.Get(loaded.Character.Job, source.Id);
            var destinationSkill = destination == null ? null : catalog.Get(loaded.Character.Job, destination.Id);
            bool Fits(NativeSkillDefinition? skill, int group) => skill != null && (group == -1 ? skill.Active : skill.Group == group);
            bool bothQuick = source != null && destination != null && sourceGroup == -1 && destinationGroup == -1;
            if (!bothQuick && ((!Fits(sourceSkill, destinationGroup) && source != null)
                || (!Fits(destinationSkill, sourceGroup) && destination != null))) return Reject(19);
            if (source == destination) return new(loaded, 0);
            var skills = loaded.State.Skills.Where(skill => skill != source && skill != destination).ToList();
            if (source != null) skills.Add(source with { Slot = request.Destination });
            if (destination != null) skills.Add(destination with { Slot = request.Source });
            var updated = loaded.State with { Skills = skills.OrderBy(skill => skill.Slot).ToArray() };
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return new(loaded with { State = updated }, 0);
        }
    }
}
