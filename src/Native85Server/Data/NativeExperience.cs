namespace Native85Server.Data;

internal static class NativeExperience
{
    // The native character-level cap in the 85A server's CharacterLevelConfig.
    internal const int MaximumLevel = 85;

    internal static LoadedCharacter Add(LoadedCharacter loaded, int gained, CharacterTemplate template, NativePvfArchive archive)
    {
        if (gained < 0 || template.Job != loaded.Character.Job
            || loaded.Character.Level is < 1 or > MaximumLevel) throw new InvalidDataException("当前经验事务的角色或职业状态不符。");
        if (gained == 0 || loaded.Character.Level == MaximumLevel) return loaded;
        int level = loaded.Character.Level, sfp = loaded.State.Sfp;
        long sp = loaded.State.Sp;
        long total = (long)loaded.State.Experience + gained;
        while (level < MaximumLevel && total >= NativeCharacterInitialData.LevelExperience(archive, level + 1))
        {
            level++;
            int gain = NativeCharacterInitialData.SpAtLevelUp(archive, level);
            if (gain < 0) throw new InvalidDataException($"PVF 等级 {level} 的技能点增量为负数。");
            sp += gain;
            // Native CUser::_check_level_up awards one SFP for each new
            // level above 49; no external default table is substituted.
            if (level > 49) sfp++;
        }
        if (level == MaximumLevel) total = NativeCharacterInitialData.LevelExperience(archive, MaximumLevel);
        if (total > int.MaxValue || sp is < 0 or > ushort.MaxValue || sfp is < 0 or > ushort.MaxValue)
            throw new InvalidDataException("角色经验或可用技能点超出本地保存范围。");
        var result = loaded with
        {
            Character = loaded.Character with { Level = checked((byte)level) },
            State = loaded.State with { Experience = (int)total, Sp = (int)sp, Sfp = sfp,
                Stats = level == loaded.Character.Level ? loaded.State.Stats
                    : NativeCharacterInitialData.CharacterStatBytes(template, level,
                        loaded.Character.FirstGrowType, loaded.Character.SecondGrowType) }
        };
        return level == loaded.Character.Level ? result
            : NativeQuestCatalog.Load(archive).ResetUrgentQuestWaitingList(result);
    }
}
