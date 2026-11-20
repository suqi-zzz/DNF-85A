namespace Native85Server.Data;

internal static class NativeExperience
{
    internal static LoadedCharacter Add(LoadedCharacter loaded, int gained, CharacterTemplate template, NativePvfArchive archive)
    {
        if (gained < 0 || loaded.Character.GrowType != 0 || template.Job != loaded.Character.Job
            || loaded.Character.Level is < 1 or > 85) throw new InvalidDataException("当前经验事务的角色或职业状态不符。");
        if (gained == 0 || loaded.Character.Level == 85) return loaded;
        int level = loaded.Character.Level, sfp = loaded.State.Sfp;
        long sp = loaded.State.Sp;
        long total = (long)loaded.State.Experience + gained;
        while (level < 85 && total >= NativeCharacterInitialData.LevelExperience(archive, level + 1))
        {
            level++;
            int gain = NativeCharacterInitialData.SpAtLevelUp(archive, level);
            if (gain < 0) throw new InvalidDataException($"PVF 等级 {level} 的技能点增量为负数。");
            sp += gain;
            // Native CUser::_check_level_up awards one SFP for each new
            // level above 49; no external default table is substituted.
            if (level > 49) sfp++;
        }
        if (level == 85) total = NativeCharacterInitialData.LevelExperience(archive, 85);
        if (total > int.MaxValue || sp is < 0 or > ushort.MaxValue || sfp is < 0 or > ushort.MaxValue)
            throw new InvalidDataException("角色经验或可用技能点超出本地保存范围。");
        var result = loaded with
        {
            Character = loaded.Character with { Level = checked((byte)level) },
            State = loaded.State with { Experience = (int)total, Sp = (int)sp, Sfp = sfp,
                Stats = level == loaded.Character.Level ? loaded.State.Stats : NativeCharacterInitialData.UnadvancedStatBytes(archive, template, level) }
        };
        return level == loaded.Character.Level ? result
            : NativeQuestCatalog.Load(archive).ResetUrgentQuestWaitingList(result);
    }
}
