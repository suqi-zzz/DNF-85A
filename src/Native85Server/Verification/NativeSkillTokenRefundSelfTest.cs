using System.Buffers.Binary;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Native85Server.Data;
using Native85Server.Protocol;

namespace Native85Server.Verification;

internal static class NativeSkillTokenRefundSelfTest
{
    internal static void Run(NativePvfArchive archive, string directory, CharacterTemplate template)
    {
        // Owned item and level contexts here are explicitly synthetic fixtures
        // in this temporary selftest database, never the running role database.
        Directory.CreateDirectory(directory); string database = Path.Combine(directory, "native85.db");
        var store = new LocalStore(database); var account = store.Login("skill-token-fixtures", 20, 1);
        var items = NativeItemCatalog.For(archive); var token = items.Get(2660294);
        Check(token.Stackable && token.StackableType == "[etc]", "refund token definition and page are read from the actual PVF");
        void PersistFixture(LoadedCharacter loaded)
        {
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
            db.Open(); using var transaction = db.BeginTransaction(); using var command = db.CreateCommand(); command.Transaction = transaction;
            command.Parameters.AddWithValue("$id", loaded.Character.Id); command.Parameters.AddWithValue("$level", loaded.Character.Level);
            command.CommandText = "UPDATE characters SET level=$level WHERE id=$id"; command.ExecuteNonQuery();
            command.Parameters.RemoveAt("$level"); command.Parameters.AddWithValue("$document", JsonSerializer.Serialize(loaded.State));
            command.CommandText = "UPDATE character_world_state SET document=$document WHERE character_id=$id"; command.ExecuteNonQuery();
            command.Parameters.RemoveAt("$document"); command.CommandText = "DELETE FROM character_items WHERE character_id=$id"; command.ExecuteNonQuery();
            command.CommandText = "INSERT INTO character_items(character_id,location,slot,item_id,count) VALUES($id,$location,$slot,$item,$count)";
            var location = command.Parameters.Add("$location", SqliteType.Text); var slot = command.Parameters.Add("$slot", SqliteType.Integer);
            var itemId = command.Parameters.Add("$item", SqliteType.Integer); var count = command.Parameters.Add("$count", SqliteType.Integer);
            foreach (var item in loaded.State.Items)
            {
                location.Value = item.Location; slot.Value = item.Slot; itemId.Value = item.ItemId; count.Value = item.Count;
                command.ExecuteNonQuery();
            }
            transaction.Commit();
        }
        LoadedCharacter Reload(LoadedCharacter role) => new LocalStore(database).LoadCharacter(account.Id, role.Character.Id, template, archive);
        LoadedCharacter Create(string name, int level = 5)
        {
            Check(store.Create(account, System.Text.Encoding.ASCII.GetBytes(name), template) == 0, "create actual isolated token refund owner");
            var character = store.Characters(account.Id).Last();
            var loaded = NativeExperience.Add(store.LoadCharacter(account.Id, character.Id, template, archive),
                NativeCharacterInitialData.LevelExperience(archive, level), template, archive);
            PersistFixture(loaded);
            var learned = store.BuySkills(account.Id, character.Id, template, archive, new(0, [new(1, 0, 2)]));
            Check(learned.Error == 0, "purchase real refundable levels before creating a token context");
            return learned.Loaded;
        }
        LoadedCharacter Give(LoadedCharacter role, params WorldItem[] given)
        {
            var updated = Reload(role);
            updated = updated with { State = updated.State with { Items = [..updated.State.Items, ..given] } };
            PersistFixture(updated); return updated;
        }
        WorldItem Rune(int slot, int count) => new("main", slot, 2660294, count, 0, true, token.StackLimit);
        NativeSkillTokenRefundResult Refund(LoadedCharacter role, byte amount = 1, byte skill = 1, byte tree = 0, int item = 2660294) =>
            store.RefundSkillWithItem(account.Id, role.Character.Id, template, archive, new(item, tree, skill, amount));
        var role = Create("RuneRefund");
        string withoutToken = JsonSerializer.Serialize(Reload(role).State);
        Check(Refund(role).Error == 22 && JsonSerializer.Serialize(Reload(role).State) == withoutToken,
            "a refund without the actual owned token cannot return any skill points");
        role = Give(role, Rune(65, 2));
        int beforePoints = role.State.Sp;
        var success = Refund(role);
        Check(success.Error == 0 && !success.Special && success.Change!.Level == 2
            && Reload(role).State.Sp == beforePoints + 15 && Reload(role).State.Items.Single(item => item.ItemId == 2660294).Count == 1,
            "one token, one purchased level and its real SP cost change in the same persisted transaction");
        byte[] ack = SkillPackets.TokenRefundResult(new(2660294, 0, 1, 1), success);
        Check(ack.Length == 13 && ack[0] == 1 && ack[1] == 0 && ack[2] == 255
            && BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(3)) == success.Loaded.State.Sp
            && ack[6] == 1 && ack[7] == 2 && BinaryPrimitives.ReadInt32LittleEndian(ack.AsSpan(8)) == 2660294 && ack[12] == 1,
            "CMD424 body matches the current client's point-pool, tree, skill and token reader");
        Check(Refund(role).Error == 0 && !Reload(role).State.Items.Any(item => item.ItemId == 2660294)
            && Reload(role).State.Skills.Single(skill => skill.Id == 1).Level == 1,
            "the last token is removed only after refunding the last purchased level");
        role = Give(role, Rune(65, 1)); string atGift = JsonSerializer.Serialize(Reload(role).State);
        Check(Refund(role).Error == 7 && JsonSerializer.Serialize(Reload(role).State) == atGift,
            "a mandatory gift rejection preserves both the token and the point balance");
        Check(Refund(role, 0).Error == 19 && Refund(role, tree: 1).Error == 19 && Refund(role, item: 8474).Error == 22,
            "zero count, unavailable tree and the wrong material preserve the native error distinctions");

        var firstStack = Give(Create("RuneFirst"), Rune(65, 1), Rune(66, 3));
        string firstBefore = JsonSerializer.Serialize(Reload(firstStack).State);
        Check(Refund(firstStack, 2).Error == 22 && JsonSerializer.Serialize(Reload(firstStack).State) == firstBefore,
            "the native first matching page stack is not replaced by a later sufficient stack");
        var wrongPage = Give(Create("RuneWrong"), Rune(233, 1));
        Check(Refund(wrongPage).Error == 22 && Reload(wrongPage).State.Items.Single(item => item.ItemId == 2660294).Count == 1,
            "a misplaced token in the expert-material page cannot satisfy the native consumable-page lookup");
        var precedence = Give(Create("RunePage"), Rune(65, 2), Rune(3, 4));
        Check(Refund(precedence, 2).Error == 0 && !Reload(precedence).State.Items.Any(item => item.Location == "main" && item.Slot == 65)
            && Reload(precedence).State.Items.Single(item => item.Location == "main" && item.Slot == 3).Count == 4,
            "ordinary-page material is consumed before an older quickslot copy");

        var special = Create("RuneTP", 50);
        var boosted = store.BuySkills(account.Id, special.Character.Id, template, archive, new(0, [new(1, 0, 7), new(210, 0, 1)]));
        Check(boosted.Error == 0, "purchase a real enhancement and its prerequisite before testing special-point refunds");
        special = Give(boosted.Loaded, Rune(65, 2));
        string protectedBefore = JsonSerializer.Serialize(Reload(special).State);
        Check(Refund(special).Error == 20 && JsonSerializer.Serialize(Reload(special).State) == protectedBefore,
            "an enhancement dependency returns native reason20 without consuming the refund item");
        var specialResult = Refund(special, skill: 210);
        Check(specialResult.Error == 0 && specialResult.Special && specialResult.Loaded.State.Sfp == special.State.Sfp + 1
            && specialResult.Loaded.State.Sp == special.State.Sp
            && SkillPackets.TokenRefundResult(new(2660294, 0, 210, 1), specialResult)[1] == 1,
            "the actual refunded enhancement selects the SFP pool independently of its numeric slot");

        var failing = Give(Create("RuneCommit"), Rune(65, 1));
        string beforeFailure = JsonSerializer.Serialize(Reload(failing).State);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString()))
        {
            db.Open(); using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER synthetic_skill_token_commit_failure BEFORE UPDATE ON character_world_state BEGIN SELECT RAISE(ABORT,'isolated synthetic commit failure'); END";
            command.ExecuteNonQuery();
            bool rolledBack = false;
            try { Refund(failing); }
            catch (SqliteException) { rolledBack = true; }
            finally { command.CommandText = "DROP TRIGGER synthetic_skill_token_commit_failure"; command.ExecuteNonQuery(); }
            Check(rolledBack, "the isolated SQLite failure was exercised");
        }
        Check(JsonSerializer.Serialize(Reload(failing).State) == beforeFailure,
            "SQLite commit failure rolls back inventory rows, skill levels and point credits together");
        Console.WriteLine("PASS owned skill-refund tokens, native page selection, protected gifts/dependencies, SP/SFP payloads and transactional rollback");
    }
    private static void Check(bool value, string operation)
    { if (!value) throw new InvalidDataException("Native skill token refund selftest failed: " + operation); }
}
