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
        int level = loaded.Character.Level, sfp = 0;
        long sp = 0;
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
        if (total > int.MaxValue) throw new InvalidDataException("角色经验超出本地保存范围。");
        var result = loaded with
        {
            Character = loaded.Character with { Level = checked((byte)level) },
            State = loaded.State.GainSkillPoints(sp, sfp) with { Experience = (int)total,
                Stats = level == loaded.Character.Level ? loaded.State.Stats
                    : NativeCharacterInitialData.CharacterStatBytes(template, level,
                        loaded.Character.FirstGrowType, loaded.Character.SecondGrowType) }
        };
        if (level == loaded.Character.Level) return result;
        if(level==MaximumLevel) result=result with {State=result.State with {BatteryCharge=0,GrowthBuff=0}};
        var state = NativeCharacterSkillGrants.For(archive).ReconcileAwakening(result.Character, result.State);
        if(loaded.Character.Level<20 && level>=20)
            state=LocalStore.RefillTowerInvitations(state,NativeItemCatalog.For(archive));
        if (state.ExpertJobType != 0)
            state = NativeExpertJobCatalog.For(archive).AwardExperience(result.Character,state,0,out _);
        return NativeQuestCatalog.Load(archive).ResetUrgentQuestWaitingList(result with { State = state });
    }
}
