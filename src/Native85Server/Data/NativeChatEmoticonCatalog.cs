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
        const string listPath = "chatemoticon/chatemoticon.lst";
        var list = archive.Tokens(listPath);
        if (list.Count == 0 || list.Count % 2 != 0)
            throw new InvalidDataException($"{listPath} 为空或记录截断。");

        var entries = new List<NativeChatEmoticonDefinition>(list.Count / 2);
        var ids = new HashSet<ushort>();
        for (int at = 0; at < list.Count; at += 2)
        {
            if (list[at].Type != 2 || list[at + 1].Type != 7 || string.IsNullOrWhiteSpace(list[at + 1].Text))
                throw new InvalidDataException($"{listPath} 的表情记录格式无效（token {at}）。");
            int rawId = list[at].Integer;
            if (rawId is <= 0 or > ushort.MaxValue)
                throw new InvalidDataException($"{listPath} 的表情ID {rawId} 超出1..65535范围（token {at}）。");
            ushort id = (ushort)rawId;
            if (!ids.Add(id)) throw new InvalidDataException($"{listPath} 的表情ID {rawId} 重复（token {at}）。");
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
                throw new InvalidDataException($"{resource} 的 [type] 参数无效：类型={kind?.ToString() ?? "缺失"}，原值={value}。");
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

    internal void RewriteMessage(byte[] text, byte level)
    {
        for (int i = 2; i < text.Length; i++)
        {
            if (text[i - 2] != 0x1e || text[i - 1] != 0x20) continue;
            if (text[i] > sbyte.MaxValue || !_byId.TryGetValue(text[i], out var icon)
                || !icon.IsCommon || level < icon.Value) text[i] = 0xff;
        }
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
