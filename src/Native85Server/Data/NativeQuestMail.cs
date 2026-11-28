using Microsoft.Data.Sqlite;

namespace Native85Server.Data;

internal sealed record NativeQuestMail(sbyte Timing, byte[] SenderName, byte[] Contents, int[] Enclosures)
{
    internal static NativeQuestMail? Read(NativePvfArchive archive, string resource, sbyte timing,
        Func<string, ScriptToken[]> row)
    {
        if (timing == -1) return null;
        byte[] Text(string tag, int limit)
        {
            int at = 0;
            var text = NativeScriptStrings.ReadText(archive, row(tag), ref at, resource + " " + tag);
            if (text.IsEmpty) throw new InvalidDataException($"任务邮件缺少文本：{resource} {tag}");
            return text[..Math.Min(text.Length, limit)].ToArray();
        }
        var enclosures = row("[mail enclose]").Select(value => value.ScanInt(resource)).ToArray();
        if ((enclosures.Length & 1) != 0) throw new InvalidDataException($"任务邮件附件缺少数量：{resource}");
        return new(timing, Text("[mail title]", 29), Text("[mail contents]", 255), enclosures);
    }
}

internal sealed partial class LocalStore
{
    // Publish only after the owning character transaction has committed.
    internal event Action<int, int>? QuestMailDelivered;

    private static bool PostQuestMail(SqliteConnection db, SqliteTransaction tx, int characterId,
        NativeQuestMail mail, NativePvfArchive archive, DateTimeOffset now)
    {
        long created = now.ToUnixTimeSeconds(), expiry = MailExpiration(now);
        void Send(int gold, WorldItem? item) =>
            InsertMail(db, tx, characterId, 0, mail.SenderName, mail.Contents, gold, item, created, expiry);
        if (mail.Enclosures.Length == 0)
        {
            Send(0, null);
            return true;
        }
        bool sent = false;
        var catalog = NativeItemCatalog.For(archive);
        for (int index = 0; index < mail.Enclosures.Length; index += 2)
        {
            int id = mail.Enclosures[index], value = mail.Enclosures[index + 1];
            if (id == 0 && value > 0) Send(value, null);
            else if (catalog.Contains(id))
            {
                var definition = catalog.Get(id);
                var item = NativeItemFactory.Standalone.CreateDefault(definition, definition.Stackable ? value : 1, 0, value);
                Send(0, item with { Location = definition.IsSupportedCreatureSupply ? "creature" : "mail" });
            }
            else continue;
            sent = true;
        }
        return sent;
    }

    private static bool PostLevelQuestMail(SqliteConnection db, SqliteTransaction tx, byte oldLevel,
        LoadedCharacter updated, NativePvfArchive archive, DateTimeOffset now)
    {
        if (oldLevel >= updated.Character.Level) return false;
        var quests = NativeQuestCatalog.Load(archive).LevelMailQuests;
        bool sent = false;
        for (int level = oldLevel + 1; level <= updated.Character.Level; level++)
        {
            var atLevel = updated with { Character = updated.Character with { Level = (byte)level } };
            foreach (var quest in quests)
                if (quest.MinimumLevel == level && quest.CanSendMail(atLevel))
                    sent |= PostQuestMail(db, tx, updated.Character.Id, quest.Mail!, archive, now);
        }
        return sent;
    }
}
