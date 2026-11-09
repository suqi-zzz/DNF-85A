using System.Runtime.CompilerServices;

namespace Native85Server.Data;

internal sealed record NativeIndependentDropItem(int ItemId, int Weight);
internal sealed record NativeIndependentDropList(int FileIndex, int TotalWeight,
    IReadOnlyList<NativeIndependentDropItem> Items);
internal sealed record NativeIndependentDropEntry(int DungeonId, int MonsterScriptIndex,
    int RateGate, int[] MemberRates, int[] AttemptsByPartyCount, int MaximumAccepted,
    int MinimumMonsterKind, int MaximumMonsterKind, int Rate, int ListFlag,
    int TotalItemWeight, IReadOnlyList<NativeIndependentDropItem> Items);
internal sealed record NativeIndependentDropRateControl(int DungeonId, int MinimumGap, int RateScale);

/// <summary>PVF etc/independentdrop.lst and etc/independent_drop.etc owners.</summary>
internal sealed class NativeIndependentDropCatalog
{
    private static readonly ConditionalWeakTable<NativePvfArchive, NativeIndependentDropCatalog> Catalogs = new();
    internal IReadOnlyDictionary<int, NativeIndependentDropList> Lists { get; }
    internal IReadOnlyList<NativeIndependentDropEntry> Entries { get; }
    internal IReadOnlyList<NativeIndependentDropRateControl> RateControls { get; }
    internal static NativeIndependentDropCatalog For(NativePvfArchive archive)
        => Catalogs.GetValue(archive, value => new NativeIndependentDropCatalog(value));

    private NativeIndependentDropCatalog(NativePvfArchive archive)
    {
        Lists = ReadLists(archive);
        (Entries, RateControls) = ReadEntries(archive, Lists);
    }

    internal IReadOnlyList<NativeIndependentDropEntry> ForBaseMonster(int monsterScriptIndex)
        => Entries.Where(entry => entry.DungeonId == 0 && entry.MonsterScriptIndex == monsterScriptIndex).ToArray();

    private static IReadOnlyDictionary<int, NativeIndependentDropList> ReadLists(NativePvfArchive archive)
    {
        var index = NativeCharacterInitialData.Index(archive, "etc/independentdrop.lst");
        var result = new Dictionary<int, NativeIndependentDropList>();
        foreach (var (id, relative) in index)
        {
            string resource = "etc/" + relative.Replace('\\', '/');
            var tokens = archive.Tokens(resource);
            var rows = new List<NativeIndependentDropItem>();
            int total = 0; bool section = false;
            for (int at = 0; at < tokens.Count;)
            {
                var tag = tokens[at++];
                if (tag.Type != 5 || tag.Text == null) throw new InvalidDataException($"Independent drop list 标签无效：{resource}");
                if (tag.Text == "[/list]") continue;
                if (tag.Text != "[list]" || section) throw new InvalidDataException($"Independent drop list 区段重复或未知：{resource}");
                section = true;
                while (at < tokens.Count && IsScanInt(tokens[at]))
                {
                    if (at + 1 >= tokens.Count)
                        throw new InvalidDataException($"Independent drop list 键值对截断：{resource}");
                    int item = ScanInt(tokens[at++]), weight = ScanInt(tokens[at++]);
                    if (item <= 0 || weight < 0) throw new InvalidDataException($"Independent drop list 键值对无效：{resource}");
                    total = checked(total + weight); rows.Add(new(item, weight));
                }
            }
            if (!section || !result.TryAdd(id, new(id, total, rows.ToArray())))
                throw new InvalidDataException($"Independent drop list 缺少区段或ID重复：{resource}");
        }
        return result;
    }

    private static (NativeIndependentDropEntry[] Entries, NativeIndependentDropRateControl[] RateControls)
        ReadEntries(NativePvfArchive archive, IReadOnlyDictionary<int, NativeIndependentDropList> lists)
    {
        const string resource = "etc/independent_drop.etc";
        var tokens = archive.Tokens(resource);
        var entries = new List<NativeIndependentDropEntry>();
        var controls = new List<NativeIndependentDropRateControl>();
        bool entrySection = false, controlSection = false;
        for (int at = 0; at < tokens.Count;)
        {
            var tag = tokens[at++];
            if (tag.Type != 5 || tag.Text == null) throw new InvalidDataException($"Independent drop 参数标签无效：{resource}");
            if (tag.Text == "[/independent drop]" || tag.Text == "[/dungeon drop rate balance]") continue;
            if (tag.Text == "[independent drop]")
            {
                entrySection = true;
                while (at < tokens.Count && tokens[at].Type == 2)
                {
                    if (tokens.Count - at < 17 || tokens.Skip(at).Take(17).Any(token => token.Type is not (2 or 3 or 4)))
                        throw new InvalidDataException("Independent drop 参数记录必须包含17个原生整数。");
                    int[] fields = tokens.Skip(at).Take(17).Select(ScanInt).ToArray(); at += 17;
                    int dungeon = fields[0], monster = fields[1], attemptsCap = fields[12];
                    int minimumKind = fields[13], maximumKind = fields[14], rate = fields[15], flag = fields[16];
                    if (dungeon < 0 || monster < 0 || attemptsCap < 0 || minimumKind < 0
                        || maximumKind < minimumKind || flag is < 0 or > 2)
                        throw new InvalidDataException("Independent drop 参数字段越界。");
                    NativeIndependentDropItem[] itemRows = [];
                    int totalWeight = 0;
                    if (flag is 1 or 2)
                    {
                        if (at >= tokens.Count || tokens[at].Type != 5 || tokens[at].Text != "[list]")
                            throw new InvalidDataException("Independent drop 参数缺少引用的 [list] 区段。");
                        at++;
                        var expanded = new List<NativeIndependentDropItem>();
                        while (at < tokens.Count && IsScanInt(tokens[at]))
                        {
                            if (flag == 1)
                            {
                                if (at + 1 >= tokens.Count)
                                    throw new InvalidDataException("Independent drop inline [list] 键值对截断。");
                                int first = ScanInt(tokens[at++]), second = ScanInt(tokens[at++]);
                                if (first <= 0 || second < 0) throw new InvalidDataException("Independent drop inline item row invalid.");
                                totalWeight = checked(totalWeight + second); expanded.Add(new(first, second));
                            }
                            else
                            {
                                int fileIndex = ScanInt(tokens[at++]);
                                if (!lists.TryGetValue(fileIndex, out var list))
                                    throw new InvalidDataException($"Independent drop list file index {fileIndex} is absent from etc/independentdrop.lst.");
                                foreach (var item in list.Items)
                                { totalWeight = checked(totalWeight + item.Weight); expanded.Add(item); }
                            }
                        }
                        if (at >= tokens.Count || tokens[at].Type != 5 || tokens[at].Text != "[/list]")
                            throw new InvalidDataException("Independent drop [list] 区段未闭合。");
                        at++;
                        itemRows = expanded.ToArray();
                    }
                    entries.Add(new(dungeon, monster, fields[2],
                        [fields[3], ..fields.Skip(4).Take(4)], fields.Skip(8).Take(4).ToArray(),
                        attemptsCap, minimumKind, maximumKind, rate, flag, totalWeight, itemRows));
                }
            }
            else if (tag.Text == "[dungeon drop rate balance]")
            {
                controlSection = true;
                while (at < tokens.Count && IsScanInt(tokens[at]))
                {
                    if (tokens.Count - at < 3 || tokens.Skip(at).Take(3).Any(token => token.Type is not (2 or 3 or 4)))
                        throw new InvalidDataException("Independent drop rate control triple is truncated.");
                    int dungeon = ScanInt(tokens[at++]), minimumGap = ScanInt(tokens[at++]), scale = ScanInt(tokens[at++]);
                    controls.Add(new(dungeon, minimumGap, scale));
                }
            }
            else throw new InvalidDataException($"Independent drop 参数含未知区段：{tag.Text}");
        }
        if (!entrySection || !controlSection) throw new InvalidDataException("Independent drop 参数表缺少原生区段。");
        return (entries.ToArray(), controls.ToArray());
    }

    private static int ScanInt(ScriptToken token)
    {
        if (token.Type == 2) return token.Integer;
        if (token.Type is not (3 or 4) || !float.IsFinite(token.Float)
            || token.Float < int.MinValue || token.Float > int.MaxValue)
            throw new InvalidDataException("原生 ScanInt 值不是有效的32位整数。");
        return (int)token.Float;
    }

    private static bool IsScanInt(ScriptToken token) => token.Type is 2 or 3 or 4;
}
