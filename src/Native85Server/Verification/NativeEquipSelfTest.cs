using Native85Server.Data;

namespace Native85Server.Verification;

internal static class NativeEquipSelfTest
{
    internal static void Run(NativePvfArchive archive, LoadedCharacter fixture, string directory,
        IReadOnlyDictionary<byte, CharacterTemplate> templates)
    {
        // Isolated synthetic character contexts exercise real item/PVF owners;
        // these variants are never persisted to the user's character database.
        var items = NativeItemCatalog.For(archive);
        Directory.CreateDirectory(directory);
        var store = new LocalStore(Path.Combine(directory, "native85.db"));
        var account = store.Login("equipment-job-fixtures", 20, 1);
        foreach (var template in templates.Values.OrderBy(template => template.Job))
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes("EquipJob" + template.Job), template) == 0,
                "create a real isolated native job fixture");
            var role = store.Characters(account.Id).Last();
            var loaded = store.LoadCharacter(account.Id, role.Id, template, archive);
            Check(loaded.State.Items.All(item => item.Location == "equipment"
                && items.Get(item.ItemId).CanEquip(loaded.Character, item.Slot, loaded.State)),
                $"job {template.Job} starting equipment respects its actual native initial skills");
            var minimums = NativeCharacterSkillGrants.For(archive).Mandatory(loaded);
            Check(template.Skills.All(skill => minimums.GetValueOrDefault(skill.Id) >= skill.Level),
                $"job {template.Job} mandatory skill floors retain every real initial gift");
        }
        var fighter = fixture.Character with { Job = 1, Level = 19 };
        var titlePrototype = NativeItemDropCatalog.For(archive).Definitions.Values.First(item => item.Type == "[title name]");
        var title = items.Get(titlePrototype.Id);
        Check(title.EquipmentSlot == 12 && title.EquipError(fixture.Character, 11, fixture.State) == 17,
            "the actual native title-name tag resolves the title slot without treating it as a weapon");
        var glove = items.Get(30201);
        Check(glove.RequiredSkill == 34 && glove.MaximumLevel == 85 && glove.EquipError(fighter, 11, fixture.State) == 17,
            "real apprentice boxing glove requires the actual learned glove skill");
        var learned = fixture.State with { Skills = [new WorldSkill(6, 34, 1)] };
        Check(glove.EquipError(fighter, 11, learned) == 0
            && glove.EquipError(fighter with { Level = 18 }, 11, learned) == 14
            && glove.EquipError(fighter with { Job = 11 }, 11, learned) == 17,
            "skill ownership does not override the real item level or job requirement");
        var accountCoat = items.Get(10194);
        Check(accountCoat.AttachType == "[account]" && accountCoat.MaximumLevel == 85
            && accountCoat.CanEquip(fixture.Character with { Level = 85 }, 13, fixture.State)
            && accountCoat.EquipError(fixture.Character with { Level = 86 }, 13, fixture.State) == 14,
            "account equipment enforces its PVF maximum level");
        var alchemistWrist = items.Get(22234);
        var professional = fixture.State with { ExpertJobType = 2, ExpertJobExperience = 899 };
        Check(alchemistWrist.EquipError(fixture.Character with { Level = 40 }, 19, fixture.State) == 17
            && alchemistWrist.EquipError(fixture.Character with { Level = 40 }, 19, professional) == 0,
            "real alchemist wrist requires the owned professional type and PVF-derived level");
        var expert = NativeExpertJobCatalog.For(archive);
        Check(expert.Level(40, 2, 899) == 5 && expert.Level(39, 2, 899) == 4
            && expert.Level(39, 2, 900) == 5 && expert.Level(85, 0, 0) == 0,
            "native professional EXP boundaries use the separate character-level gate");
        Console.WriteLine("PASS real equipment skill/job/level/account/professional conditions and native expert EXP boundary rules");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native equipment selftest failed: " + operation); }
}
