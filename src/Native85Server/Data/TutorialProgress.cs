using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace Native85Server.Data;

internal sealed partial class LocalStore
{
    internal (LoadedCharacter Loaded, bool StaminaChanged) RecoverStaminaOnTimer(int accountId,
        int characterId, CharacterTemplate template, NativePvfArchive archive, NativeLuckRules luck,
        bool recoverStamina = true)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var state = owner.State;
            byte stamina = state.Stamina;
            if (recoverStamina && stamina <= 99) stamina = (byte)Math.Min(100, stamina + 9);

            uint updateCount = unchecked(state.LuckPointUpdateCount + 1);
            int? luckPoint = state.LuckPoint;
            if (luck.PlayTimeForPoint <= 0 || updateCount >= (uint)luck.PlayTimeForPoint)
            {
                updateCount = 0;
                if (luckPoint is int current && current != 100000)
                {
                    int increased = unchecked(current + luck.PointPerPlayTime);
                    luckPoint = unchecked(increased - current) == 100000
                        ? 100000 : Math.Clamp(increased, 0, 99999);
                }
            }

            var updated = state with { Stamina = stamina, LuckPointUpdateCount = updateCount, LuckPoint = luckPoint };
            if (updated != state)
            {
                ValidateWorldState(owner.Character, updated);
                SaveWorldDocument(db, tx, characterId, updated);
            }
            tx.Commit();
            return (owner with { State = updated }, stamina != state.Stamina);
        }
    }

    internal LoadedCharacter? TryEnterDungeon(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, TutorialScene scene, NativeLuckRules? luck = null)
    {
        lock (_gate)
        {
            using var db = Open(); using var transaction = db.BeginTransaction();
            var loaded = LoadCharacter(db, transaction, accountId, characterId, template, archive);
            if (scene.OrdinaryDungeon)
            {
                var dungeon = NativeDungeonCatalog.For(archive).Get(scene.DungeonId);
                if (!HasLeftIntroduction(loaded.State) || scene.ArchiveHash != archive.ContentHash
                    || NativeSoloDungeon.CheckEntry(archive, loaded, dungeon, 0) != 0
                    || !dungeon.SoloMazeCandidates(loaded, 0).Any(maze => maze.Index == scene.MazeIndex)) return null;
            }
            if (!NativeTutorial.MeetsEntryRequirements(loaded, scene)) return null;
            if (scene.NoFatigue) { transaction.Commit(); return loaded; }
            // Native fatigue_acceleration::ConsumeFatigue's ordinary charge
            // is one without an active personal acceleration benefit.
            var charged = ChargeRoomFatigue(db, transaction, loaded, luck ?? NativeLuckRules.Load(archive));
            transaction.Commit();
            return charged;
        }
    }
    internal (LoadedCharacter Owner, int? Slot) ConsumeDungeonTicket(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, int itemId, int count)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var ticket = NativeSoloDungeon.FindTicket(owner.State, archive, itemId, count);
            if (ticket == null) return (owner, null);
            var items = owner.State.Items.ToList();
            if (ticket.Count == count) items.Remove(ticket);
            else items[items.IndexOf(ticket)] = ticket with { Count = ticket.Count - count };
            var state = owner.State with { Items = items.ToArray() };
            ValidateWorldState(owner.Character, state);
            SaveWorldAndItems(db, tx, characterId, state);
            tx.Commit();
            return (owner with { State = state }, ticket.Slot);
        }
    }

    internal LoadedCharacter EnterNewRoom(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, NativeLuckRules luck)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var updated = ChargeRoomFatigue(db, tx, owner, luck);
            tx.Commit();
            return updated;
        }
    }

    internal LoadedCharacter RefreshDailyFatigue(int accountId, int characterId, CharacterTemplate template,
        NativePvfArchive archive, long dayStart, ushort maximumFatigue)
    {
        lock (_gate)
        {
            using var db = Open(); using var tx = db.BeginTransaction();
            var owner = LoadCharacter(db, tx, accountId, characterId, template, archive);
            var state = owner.State.AtFatigueDay(dayStart, maximumFatigue, NativeQuestCatalog.Load(archive));
            if (state != owner.State) SaveWorldDocument(db, tx, characterId, state);
            tx.Commit();
            return owner with { State = state };
        }
    }

    private static LoadedCharacter ChargeRoomFatigue(SqliteConnection db, SqliteTransaction tx, LoadedCharacter owner,
        NativeLuckRules luck)
    {
        var state = owner.State;
        ushort fatigue = (ushort)Math.Min(state.MaximumFatigue, state.Fatigue + 1);
        int delta = (fatigue - state.Fatigue) * luck.PointPerFatigue;
        int? points = state.LuckPoint;
        if (points is int previous && previous != 100000)
            points = delta == 100000 ? 100000 : Math.Clamp(unchecked(previous + delta), 0, 99999);
        var updated = state with { Fatigue = fatigue, UsedFatigue = unchecked((ushort)(state.UsedFatigue + 1)), LuckPoint = points };
        ValidateWorldState(owner.Character, updated);
        SaveWorldDocument(db, tx, owner.Character.Id, updated);
        return owner with { State = updated };
    }
    internal LoadedCharacter TutorialLevelUp(int accountId, int characterId,
        CharacterTemplate template, NativePvfArchive archive, int mapId)
    {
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
            if (character.Job != template.Job || mapId != NativeTutorial.LevelUpMapIdFor(character.Job)
                || character.Level != 1 || character.GrowType != 0)
                throw new InvalidDataException("教程升级角色状态不符合原生等级 1 条件。");

            command.Parameters.Clear();
            command.CommandText = "SELECT format,document FROM character_world_state WHERE character_id=$id";
            command.Parameters.AddWithValue("$id", characterId);
            WorldState state;
            using (var row = command.ExecuteReader())
            {
                if (!row.Read()) throw new InvalidDataException("教程升级缺少合法世界状态。");
                state = ReadWorldState(row, characterId, accountId);
            }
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
