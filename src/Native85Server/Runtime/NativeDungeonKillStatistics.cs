using Native85Server.Data;

namespace Native85Server.Runtime;

/// <summary>The five BattleData counters owned by successful CParty::die_mob
/// and the successful room-transition reset. They do not grant rewards.</summary>
internal sealed class NativeDungeonKillStatistics
{
    internal int OtherKills { get; private set; }
    internal int RoleOneKills { get; private set; }
    internal int BossKills { get; private set; }
    internal int AcceptedOrdinaryKills { get; private set; }
    internal int CurrentRoomCandidates { get; private set; }
    internal int TotalKills => unchecked(OtherKills + RoleOneKills + BossKills);

    internal static int MonsterRole(byte role) => role is >= 5 and <= 8 ? role - 5 : unchecked((sbyte)role);
    internal void Record(byte role, int maximumOrdinaryDrops)
    {
        switch (MonsterRole(role))
        {
            case 1: RoleOneKills = unchecked(RoleOneKills + 1); break;
            case 3: BossKills = unchecked(BossKills + 1); break;
            default:
                OtherKills = unchecked(OtherKills + 1);
                CurrentRoomCandidates = unchecked(CurrentRoomCandidates + 1);
                if (maximumOrdinaryDrops == 0 || CurrentRoomCandidates <= maximumOrdinaryDrops)
                    AcceptedOrdinaryKills = unchecked(AcceptedOrdinaryKills + 1);
                break;
        }
    }
    internal void BeginRoom() => CurrentRoomCandidates = 0;

    internal NativeClearGoldContext GoldContext(int level, int members, byte difficulty, int rankBonusIndex) =>
        new(level, members, difficulty, rankBonusIndex, unchecked((ushort)AcceptedOrdinaryKills),
            unchecked((ushort)RoleOneKills), unchecked((ushort)BossKills));
    internal NativeClearExpContext ExperienceContext(int standardLevel, int characterLevel, int members,
        byte difficulty, double partyEventWeight, bool riskDungeon) =>
        new(TotalKills, standardLevel, characterLevel, members, difficulty, partyEventWeight, riskDungeon);
}
