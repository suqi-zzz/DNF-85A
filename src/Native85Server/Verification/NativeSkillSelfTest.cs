using System.Text.Json;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeSkillSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory, IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        Directory.CreateDirectory(directory); string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var account = store.Login("skill-slot-fixtures", 20, 1);
        var catalog = NativeSkillCatalog.For(archive);
        LoadedCharacter Create(byte job, string name)
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), templates[job]) == 0, "create actual native skill owner");
            var role = store.Characters(account.Id).Last();
            return store.LoadCharacter(account.Id, role.Id, templates[job], archive);
        }
        LoadedCharacter Reload(LoadedCharacter role) => new LocalStore(database).LoadCharacter(account.Id, role.Character.Id, templates[role.Character.Job], archive);
        NativeSkillMoveResult Move(LoadedCharacter role, byte source, byte destination, byte tree = 0) =>
            store.MoveSkillSlots(account.Id, role.Character.Id, templates[role.Character.Job], archive, new(tree, source, destination));
        var role = Create(11, "SkillGirl");
        Check(role.State.SkillTreeIndex == -1, "fresh role retains the native current skill-tree sentinel");
        var active = role.State.Skills.First(skill => catalog.Get(11, skill.Id).Active);
        byte extension = checked((byte)Enumerable.Range(198, 6).First(slot => !role.State.Skills.Any(skill => skill.Slot == slot)));
        var moved = Move(role, active.Slot, extension);
        Check(moved.Error == 0 && Reload(role).State.Skills.Single(skill => skill.Id == active.Id) == active with { Slot = extension }
            && Reload(role).State.Sp == role.State.Sp && Reload(role).State.Sfp == role.State.Sfp
            && Reload(role).State.Items.SequenceEqual(role.State.Items),
            "moving a learned active skill to the second quickbar persists without spending points or changing inventory");
        Check(SkillPackets.MoveResult(new(0, active.Slot, extension), moved.Loaded.State.SkillTreeIndex, 0)
            .SequenceEqual(new byte[] { 1, 255, active.Slot, extension }), "CMD28 ACK preserves native tree/source/destination bytes");
        Check(Move(role, active.Slot, extension).Error == 0
            && Reload(role).State.Skills.Single(skill => skill.Id == active.Id).Slot == active.Slot,
            "a destination-only move reuses the native symmetric slot swap");
        Check(Move(role, active.Slot, active.Slot).Error == 0
            && Reload(role).State.Skills.Select(skill => skill.Slot).Distinct().Count() == role.State.Skills.Length,
            "same-slot movement does not duplicate the learned skill record");
        var passive = role.State.Skills.First(skill => !catalog.Get(11, skill.Id).Active);
        string before = JsonSerializer.Serialize(Reload(role).State);
        Check(Move(role, passive.Slot, extension).Error == 19 && JsonSerializer.Serialize(Reload(role).State) == before,
            "passive skills cannot enter active quickbar slots");
        int wrongGroupStart = catalog.Get(11, active.Id).Group == 0 ? 54 : 6;
        byte wrongGroup = checked((byte)Enumerable.Range(wrongGroupStart, 48).First(slot => !role.State.Skills.Any(skill => skill.Slot == slot)));
        Check(Move(role, active.Slot, wrongGroup).Error == 19 && Move(role, active.Slot, extension, 1).Error == 19
            && JsonSerializer.Serialize(Reload(role).State) == before,
            "wrong-group and unavailable-tree requests preserve all learned skills");
        var empty = Enumerable.Range(6, 48).Where(slot => !role.State.Skills.Any(skill => skill.Slot == slot)).Take(2).ToArray();
        Check(Move(role, (byte)empty[0], (byte)empty[1]).Error == 21, "two empty native slots do not report a skill transition");
        var demon = Create(9, "SkillDemon");
        Check(!demon.State.Skills.Any(skill => skill.Slot <= 5), "native demonic-swordman creation reserves its combo quickbar");
        var demonActive = demon.State.Skills.First(skill => catalog.Get(9, skill.Id).Active);
        Check(Move(demon, demonActive.Slot, 0).Error == 19
            && Move(demon, demonActive.Slot, 198).Error == 0,
            "class-specific combo restrictions match the native first-row/extension-row distinction");
        for (byte job = 0; job < NativeJobIds.Count; job++)
        {
            var template = templates[job];
            var professionAccount = store.Login($"skill-slot-profession-{job}", 20, 1);
            Check(store.Create(professionAccount, System.Text.Encoding.ASCII.GetBytes($"SkillSlot{job:D2}"), template) == 0,
                $"create profession-{job} skill-slot fixture");
            var professionRole = store.Characters(professionAccount.Id).Single();
            var professionLoaded = store.LoadCharacter(professionAccount.Id, professionRole.Id, template, archive);
            var professionActive = professionLoaded.State.Skills.First(skill => catalog.Get(job, skill.Id).Active);
            byte professionExtension = checked((byte)Enumerable.Range(198, 6)
                .First(slot => !professionLoaded.State.Skills.Any(skill => skill.Slot == slot)));
            var professionMove = store.MoveSkillSlots(professionAccount.Id, professionRole.Id, template, archive,
                new(0, professionActive.Slot, professionExtension));
            var professionReload = new LocalStore(database).LoadCharacter(professionAccount.Id, professionRole.Id, template, archive);
            Check(professionMove.Error == 0
                && professionReload.State.Skills.Single(skill => skill.Id == professionActive.Id).Slot == professionExtension,
                $"profession-{job} moves an owned active skill into the extension quickbar");
        }
        Console.WriteLine("PASS PVF skill groups, native slot swaps, extended quickbar, class restrictions and persistent learned-skill authority");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native skill selftest failed: " + operation); }
}
