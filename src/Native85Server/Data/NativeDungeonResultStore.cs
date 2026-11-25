using Native85Server.Runtime;

namespace Native85Server.Data;

internal sealed record NativeDungeonBestTimeResult(LoadedCharacter Loaded, int BestMilliseconds, bool NewRecord);

internal sealed partial class LocalStore
{
    internal NativeDungeonBestTimeResult RecordDungeonBestTime(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeDungeonResult result)
    {
        if (result.DungeonId is <= 0 or > ushort.MaxValue || result.Difficulty > 4)
            throw new InvalidDataException("副本通关记录的索引或难度无效。");
        _ = NativeDungeonCatalog.For(archive).Get(result.DungeonId);
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            var best = PlanDungeonBestTime(loaded, result);
            if (best.NewRecord) SaveWorldDocument(db, transaction, characterId, best.Loaded.State);
            transaction.Commit();
            return best;
        }
    }

    private static NativeDungeonBestTimeResult PlanDungeonBestTime(LoadedCharacter loaded, NativeDungeonResult result)
    {
        var previous = loaded.State.DungeonBestTimes.SingleOrDefault(time => time.DungeonId == result.DungeonId && time.Difficulty == result.Difficulty);
        int prior = previous?.Milliseconds ?? 0;
        if (result.QuestMaze) return new(loaded, prior == 0 ? result.ClearMilliseconds : prior, false);
        // BestClearTime::setBestClearTime clamps the signed wire time.
        int current = Math.Max(0, result.ClearMilliseconds);
        if (previous != null && prior != 0 && prior <= current) return new(loaded, prior, false);
        var best = new WorldDungeonBestTime(result.DungeonId, result.Difficulty, current);
        var updated = loaded.State with { DungeonBestTimes = loaded.State.DungeonBestTimes
            .Where(time => time.DungeonId != result.DungeonId || time.Difficulty != result.Difficulty)
            .Append(best).OrderBy(time => time.DungeonId).ThenBy(time => time.Difficulty).ToArray() };
        ValidateWorldState(loaded.Character, updated);
        return new(loaded with { State = updated }, current, true);
    }
}
