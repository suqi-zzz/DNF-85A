using Native85Server.Protocol;

namespace Native85Server.Data;

internal enum NativeChatEmoticonKind : byte { Event, Premium, Level }

internal sealed record NativeChatEmoticonDefinition(ushort Id, NativeChatEmoticonKind Kind, int Value)
{
    internal int FirstSlot => Kind switch
    {
        NativeChatEmoticonKind.Event => 0,
        NativeChatEmoticonKind.Premium => 6,
        _ => 18
    };
    internal int LastSlot => Kind switch
    {
        NativeChatEmoticonKind.Event => 5,
        NativeChatEmoticonKind.Premium => 17,
        _ => 23
    };

    // In the native owner, level emoticons override isCommonEmoticon to true;
    // event/cash entries require premium ownership, which this local profile
    // does not currently model.
    internal bool IsCommon => Kind == NativeChatEmoticonKind.Level;
}

/// <summary>Reads ChatEmoticon.lst and each referenced .emo from the active native PVF.</summary>
internal sealed class NativeChatEmoticonCatalog
{
    private readonly IReadOnlyDictionary<ushort, NativeChatEmoticonDefinition> _byId;
    internal IReadOnlyList<NativeChatEmoticonDefinition> Entries { get; }

    private NativeChatEmoticonCatalog(NativeChatEmoticonDefinition[] entries)
    {
        Entries = entries;
        _byId = entries.ToDictionary(entry => entry.Id);
    }

    internal static NativeChatEmoticonCatalog Load(NativePvfArchive archive)
    {
        var list = archive.Tokens("chatemoticon/chatemoticon.lst");
        if (list.Count == 0 || list.Count % 2 != 0)
            throw new InvalidDataException("原生 ChatEmoticon.lst 为空或截断。");

        var entries = new List<NativeChatEmoticonDefinition>(list.Count / 2);
        var ids = new HashSet<ushort>();
        for (int at = 0; at < list.Count; at += 2)
        {
            if (list[at].Type != 2 || list[at + 1].Type != 7 || string.IsNullOrWhiteSpace(list[at + 1].Text))
                throw new InvalidDataException("原生 ChatEmoticon.lst 记录格式无效。");
            ushort id = checked((ushort)list[at].Integer);
            if (id == 0 || !ids.Add(id)) throw new InvalidDataException($"原生表情索引重复或无效：{id}");
            string resource = "chatemoticon/" + list[at + 1].Text!.Replace('\\', '/');
            var script = archive.Tokens(resource);
            NativeChatEmoticonKind? kind = null;
            int value = 0;
            for (int index = 0; index < script.Count; index++)
            {
                if (script[index].Type != 5 || script[index].Text != "[type]") continue;
                if (kind != null || index + 2 >= script.Count || script[index + 1].Type != 7 || script[index + 2].Type != 2)
                    throw new InvalidDataException($"原生表情类型段无效：{resource}");
                kind = script[index + 1].Text switch
                {
                    "EVENT" => NativeChatEmoticonKind.Event,
                    "CASH" => NativeChatEmoticonKind.Premium,
                    "LEVEL" => NativeChatEmoticonKind.Level,
                    _ => throw new InvalidDataException($"未知原生表情类型：{resource}")
                };
                value = script[index + 2].Integer;
                index += 2;
            }
            if (kind == null || value < 0 || kind == NativeChatEmoticonKind.Level && value < 1)
                throw new InvalidDataException($"原生表情缺少有效类型参数：{resource}");
            entries.Add(new(id, kind.Value, value));
        }
        return new(entries.OrderBy(entry => entry.Id).ToArray());
    }

    internal (byte[] Configuration, bool Changed) Recalculate(byte[] configuration)
    {
        NativeChatEmoticonPackets.ValidateConfiguration(configuration);
        var previous = NativeChatEmoticonPackets.ReadConfiguration(configuration);
        var retained = new List<NativeChatEmoticonSlot>();
        var oldIndexes = new HashSet<ushort>();
        foreach (var row in previous)
        {
            if (_byId.TryGetValue(row.IconId, out var definition) && definition.IsCommon)
            {
                retained.Add(row);
                oldIndexes.Add(row.IconId);
            }
        }

        var result = Enumerable.Range(0, NativeChatEmoticonPackets.SlotCount)
            .Select(_ => new NativeChatEmoticonSlot(new byte[NativeChatEmoticonPackets.TextBytes], 0)).ToArray();
        foreach (var row in retained)
        {
            if (!_byId.TryGetValue(row.IconId, out var definition)) continue;
            Place(result, definition, row);
        }
        foreach (var definition in Entries)
        {
            if (!definition.IsCommon || oldIndexes.Contains(definition.Id)) continue;
            Place(result, definition, new(new byte[NativeChatEmoticonPackets.TextBytes], definition.Id));
        }

        byte[] updated = NativeChatEmoticonPackets.WriteConfiguration(result);
        return (updated, !configuration.AsSpan().SequenceEqual(updated));
    }

    private static void Place(NativeChatEmoticonSlot[] rows, NativeChatEmoticonDefinition definition,
        NativeChatEmoticonSlot value)
    {
        for (int slot = definition.FirstSlot; slot <= definition.LastSlot; slot++)
        {
            if (rows[slot].IconId != 0) continue;
            rows[slot] = value;
            return;
        }
    }
}
