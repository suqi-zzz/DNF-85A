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
                if (i + 8 >= tokens.Count || Enumerable.Range(i + 1, 7).Any(at => tokens[at].Type != 2))
                    throw new InvalidDataException($"原生 quest 对话记录截断：{resource}");

                uint raw00 = tokens[i + 1].Raw;
                uint raw04 = tokens[i + 2].Raw;
                uint raw08 = tokens[i + 3].Raw;
                uint raw0c = tokens[i + 4].Raw;
                byte raw10 = checked((byte)tokens[i + 5].Integer);
                uint raw14 = tokens[i + 6].Raw;
                uint raw18 = tokens[i + 7].Raw;
                // ScanStr consumes either a literal or an n_string.lst index/key pair.
                int value=i+8;
                if(tokens[value].Type==9)
                {
                    if(++value>=tokens.Count || tokens[value].Type!=10)
                        throw new InvalidDataException($"任务对话缺少文本键：{resource} @{value}");
                }
                else if(tokens[value].Type is not (6 or 7 or 8))
                    throw new InvalidDataException($"任务对话预期文本，实际类型 {tokens[value].Type}：{resource} @{value}");
                string text = tokens[value].Text!;
                result.Add(new NativeQuestDialog(questId, resource, raw00, raw04, raw08,
                    raw0c, raw10, raw14, raw18, text));

                // ParseQuestDialog consumes one trailing ScanTypeOrStr token
                // after the dialogue text. The compiled catalog must retain
                // the closing type/string token at this location.
                if (value+1 >= tokens.Count || tokens[value+1].Type is not (2 or 3 or 4 or 5 or 6 or 7 or 8 or 10))
                    throw new InvalidDataException($"原生 quest 对话尾部类型无效：{resource}");
                i = value;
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
