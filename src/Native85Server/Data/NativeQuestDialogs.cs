namespace Native85Server.Data;

internal sealed record NativeQuestDialog(
    int QuestId,
    string Resource,
    uint Raw00,
    uint Raw04,
    uint Raw08,
    uint Raw0C,
    byte Raw10,
    uint Raw14,
    uint Raw18,
    string Text);

/// <summary>
/// Native 85A quest [dialog] records used by
/// UserQuest::CheckDungeonEventStoryPause.  This deliberately loads the PVF
/// catalog without inventing active quests for a local character.
/// </summary>
internal sealed class NativeQuestDialogCatalog
{
    private readonly IReadOnlyList<NativeQuestDialog> _dialogs;
    private NativeQuestDialogCatalog(IReadOnlyList<NativeQuestDialog> dialogs) => _dialogs = dialogs;

    internal IReadOnlyList<NativeQuestDialog> Dialogs => _dialogs;

    internal static NativeQuestDialogCatalog Load(NativePvfArchive archive)
    {
        var index = NativeCharacterInitialData.Index(archive, "n_quest/quest.lst");
        var result = new List<NativeQuestDialog>();
        foreach (var (questId, resource) in index.OrderBy(pair => pair.Key))
        {
            var tokens = archive.Tokens("n_quest/" + resource);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (tokens[i].Type != 5 || tokens[i].Text != "[dialog]") continue;
                if (i + 9 >= tokens.Count || Enumerable.Range(i + 1, 7).Any(at => tokens[at].Type != 2)
                    || tokens[i + 8].Type != 9 || tokens[i + 9].Type != 10)
                    throw new InvalidDataException($"原生 quest 对话记录截断：{resource}");

                uint raw00 = tokens[i + 1].Raw;
                uint raw04 = tokens[i + 2].Raw;
                uint raw08 = tokens[i + 3].Raw;
                uint raw0c = tokens[i + 4].Raw;
                byte raw10 = checked((byte)tokens[i + 5].Integer);
                uint raw14 = tokens[i + 6].Raw;
                uint raw18 = tokens[i + 7].Raw;
                // ScanStr consumes the native pair-string token as
                // DNF_TOK_PAIR_INT(file index) + DNF_TOK_PAIR_STR(key).
                string text = tokens[i + 9].Text!;
                result.Add(new NativeQuestDialog(questId, resource, raw00, raw04, raw08,
                    raw0c, raw10, raw14, raw18, text));

                // ParseQuestDialog consumes one trailing ScanTypeOrStr token
                // after the dialogue pair. The compiled catalog must retain
                // the closing type/string token at this location.
                if (i + 10 >= tokens.Count || tokens[i + 10].Type is not (2 or 3 or 4 or 5 or 6 or 7 or 8 or 10))
                    throw new InvalidDataException($"原生 quest 对话尾部类型无效：{resource}");
                i += 9;
            }
        }
        return new NativeQuestDialogCatalog(result);
    }

    /// <summary>
    /// Implements the native matching rule for one active quest. raw_00=1
    /// matches the playing dungeon; raw_00=0 matches the current map.
    /// </summary>
    internal bool Matches(int questId, int playingDungeon, int currentMap)
        => _dialogs.Any(dialog => dialog.QuestId == questId
            && (dialog.Raw00 != 0
                ? dialog.Raw00 == 1 && (int)dialog.Raw08 == playingDungeon
                : (int)dialog.Raw08 == currentMap));
}
