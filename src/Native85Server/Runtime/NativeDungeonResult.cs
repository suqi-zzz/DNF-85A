using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Runtime;

internal sealed record NativeDungeonResult(int DungeonId, byte Difficulty, int ClearMilliseconds,
    int GradeScore, byte TimeBonus, byte RankPoint, bool QuestMaze)
{
    internal static NativeDungeonResult FromCompletedRun(INativeDungeonRun run, NativeDungeonRankRules ranks,
        PlayResultReport report, int members = 1)
    {
        byte difficulty = run.Scene.Difficulty;
        if (!run.CanReportResult || run.Clock.Loading || difficulty > 4)
            throw new InvalidDataException("服务端尚未确认副本通关，不能生成结算。");
        // CParty consumes the low signed dword of its frozen whole-run qword.
        // ReportValue and ClaimedBossClear do not supply a clear time.
        int clearTime = unchecked((int)run.Clock.PlayingMilliseconds);
        int bonus = ranks.TimeBonus(ranks.AverageTime(run.Scene.DungeonId, members, difficulty), clearTime);
        return new(run.Scene.DungeonId, difficulty, clearTime, ranks.GradeScore(checked(report.RankPoint + bonus)),
            unchecked((byte)bonus), report.RankPoint, run.Scene.QuestMaze);
    }
}
