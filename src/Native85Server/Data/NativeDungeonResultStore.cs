using Native85Server.Runtime;
using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed record NativeDungeonBestTimeResult(LoadedCharacter Loaded, int BestMilliseconds, bool NewRecord);

internal sealed partial class LocalStore
{
    private static WorldState RestoreDungeonPermissions(SqliteConnection db, SqliteTransaction transaction,
        LocalCharacter character, WorldState state)
    {
        // Prior releases committed only normal-mode solo clears through this path.
        // The seat's quest plan identifies its dungeon even for a quest maze with no best time.
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT DISTINCT r.dungeon_id
            FROM native_dungeon_round_members m JOIN native_dungeon_rounds r USING(run_id)
            JOIN json_each(CASE WHEN json_valid(r.document) THEN r.document ELSE '{}' END,'$.Members') j ON j.key=m.seat
            WHERE m.character_id=$id AND m.account_id=$account AND r.format=$format
              AND r.dungeon_id BETWEEN 1 AND 65535 AND j.type='object'
              AND j.value->>'$.CharacterId'=m.character_id AND j.value->>'$.AccountId'=m.account_id
              AND j.value->>'$.QuestClear.CharacterId'=m.character_id AND j.value->>'$.QuestClear.DungeonId'=r.dungeon_id
              AND j.value->>'$.QuestClear.ArchiveHash'=r.pvf_hash AND j.value->>'$.QuestClear.Difficulty'=0
              AND r.document->>'$.Result.Difficulty'=0 AND r.document->>'$.Result.DungeonId'=r.dungeon_id
            """;
        command.Parameters.AddWithValue("$id", character.Id);
        command.Parameters.AddWithValue("$account", character.AccountId);
        command.Parameters.AddWithValue("$format", DungeonRoundFormat);
        var permissions = new Dictionary<int, byte>();
        using (var rows = command.ExecuteReader())
            while (rows.Read()) permissions.Add(rows.GetInt32(0), 1);
        var updated = state with { DungeonPermissions = permissions };
        SaveWorldDocument(db, transaction, character.Id, updated);
        return updated;
    }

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
            var best = PlanDungeonBestTime(RecordDragonTime(loaded,result), result);
            if (best.Loaded.State!=loaded.State) SaveWorldDocument(db, transaction, characterId, best.Loaded.State);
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
