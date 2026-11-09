using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal LoadedCharacter ConsumeDungeonFatigue(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, TutorialScene scene)
    {
        lock (_gate)
        {
            var loaded = LoadCharacter(accountId, characterId, template, archive);
            if (scene.NoFatigue) return loaded;
            // Native fatigue_acceleration::ConsumeFatigue's ordinary charge
            // is one without an active personal acceleration benefit.
            var updated = loaded.State with
            {
                Fatigue = checked((ushort)Math.Min(loaded.State.MaximumFatigue, loaded.State.Fatigue + 1)),
                UsedFatigue = unchecked((ushort)(loaded.State.UsedFatigue + 1))
            };
            ValidateWorldState(loaded.Character, updated);
            using var db = Open(); using var transaction = db.BeginTransaction();
            SaveWorldAndItems(db, transaction, characterId, updated); transaction.Commit();
            return loaded with { State = updated };
        }
    }
    internal LoadedCharacter TutorialLevelUp(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, int mapId)
    {
        if (mapId != NativeTutorial.LevelUpMapId)
            throw new InvalidDataException("教程升级请求不在当前 85A 客户端定义的升级房间。");
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT id,account_id,slot,name,job,grow_type,level FROM characters WHERE id=$id AND account_id=$account AND slot>=0";
            command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$account", accountId);
            LocalCharacter character;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidDataException("教程升级角色不存在或账号归属不符。");
                character = new LocalCharacter(row.GetInt32(0), row.GetInt32(1), row.GetInt32(2),
                    (byte[])row[3], row.GetByte(4), row.GetByte(5), row.GetByte(6));
            }
            if (template.Job != 11 || character.Job != template.Job || character.Level != 1 || character.GrowType != 0)
                throw new InvalidDataException("教程升级角色状态不符合原生等级 1 条件。");

            command.Parameters.Clear();
            command.CommandText = "SELECT format,document FROM character_world_state WHERE character_id=$id";
            command.Parameters.AddWithValue("$id", characterId);
            WorldState state;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read() || row.GetString(0) != "native85-world-v1")
                    throw new InvalidDataException("教程升级缺少合法世界状态。");
                state = JsonSerializer.Deserialize<WorldState>(row.GetString(1))
                    ?? throw new InvalidDataException("教程升级世界状态损坏。");
            }
            ValidateWorldState(character, state);
            int targetExp = NativeCharacterInitialData.LevelExperience(archive, 2);
            int spGain = NativeCharacterInitialData.SpAtLevelUp(archive, 2);
            if (targetExp <= 0 || spGain < 0 || state.Experience >= targetExp)
                throw new InvalidDataException("教程升级前经验与原生等级不一致。");
            var upgraded = NativeExperience.Add(new(character, state), targetExp - state.Experience, template, archive).State;

            command.Parameters.Clear();
            command.CommandText = "UPDATE characters SET level=2 WHERE id=$id AND account_id=$account AND level=1";
            command.Parameters.AddWithValue("$id", characterId); command.Parameters.AddWithValue("$account", accountId);
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("教程升级角色事务竞争失败。");
            command.Parameters.Clear();
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id";
            command.Parameters.AddWithValue("$id", characterId);
            command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(upgraded));
            if (command.ExecuteNonQuery() != 1) throw new InvalidDataException("教程升级世界状态事务失败。");
            transaction.Commit();
            return new LoadedCharacter(character with { Level = 2 }, upgraded);
        }
    }
}
