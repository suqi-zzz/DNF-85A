namespace Native85Server.Data;

internal static class NativeExperience
{
    internal static LoadedCharacter Add(LoadedCharacter loaded, int gained, CharacterTemplate template, NativePvfArchive archive)
    {
        if (gained < 0 || loaded.Character.GrowType != 0 || template.Job != loaded.Character.Job
            || loaded.Character.Level is < 1 or > 85) throw new InvalidDataException("当前经验事务的角色或职业状态不符。");
        if (gained == 0 || loaded.Character.Level == 85) return loaded;
        int level = loaded.Character.Level, total = checked(loaded.State.Experience + gained), sp = loaded.State.Sp, sfp = loaded.State.Sfp;
        while (level < 85 && total >= NativeCharacterInitialData.LevelExperience(archive, level + 1))
        {
            level++; sp = checked(sp + NativeCharacterInitialData.SpAtLevelUp(archive, level));
            // Native CUser::_check_level_up awards one SFP for each new
            // level above 49; no external default table is substituted.
            if (level > 49) sfp++;
        }
        if (level == 85) total = NativeCharacterInitialData.LevelExperience(archive, 85);
        var result = loaded with
        {
            Character = loaded.Character with { Level = checked((byte)level) },
            State = loaded.State with { Experience = total, Sp = sp, Sfp = sfp,
                Stats = level == loaded.Character.Level ? loaded.State.Stats : NativeCharacterInitialData.UnadvancedStatBytes(archive, template, level) }
        };
        return level == loaded.Character.Level ? result
            : NativeQuestCatalog.Load(archive).ResetUrgentQuestWaitingList(result);
    }
}
