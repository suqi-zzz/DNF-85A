namespace Native85Server.Data;

internal sealed record CharacterTemplate(byte Job, string Resource, int StartTown,
    IReadOnlyDictionary<string, float> InitialStats, IReadOnlyList<WorldItem> StartingItems,
    byte[] StatBytes, IReadOnlyDictionary<(int Parent, int Stage), byte[]> GrowthRows,
    IReadOnlyList<InitialSkill> Skills, InitialTown Town, int InitialSp);

internal static class CharacterTemplates
{
    internal static IReadOnlyDictionary<byte, CharacterTemplate> Load(NativePvfArchive archive)
    {
        const string listPath = "character/character.lst";
        var list = archive.Tokens(listPath);
        var result = new Dictionary<byte, CharacterTemplate>();
        for (int at = 0; at < list.Count; at += 2)
        {
            if (at + 1 >= list.Count || list[at].Type != 2 || list[at + 1].Type != 7
                || string.IsNullOrWhiteSpace(list[at + 1].Text))
                throw new InvalidDataException($"{listPath} 的职业记录格式无效（token {at}）。");
            int rawJob = list[at].Integer;
            if (rawJob is < 0 or > byte.MaxValue)
                throw new InvalidDataException($"{listPath} 的职业ID {rawJob} 超出0..255范围（token {at}）。");
            byte job = (byte)rawJob;
            if (result.ContainsKey(job))
                throw new InvalidDataException($"{listPath} 的职业ID {rawJob} 重复（token {at}）。");
            string path = "character/" + list[at + 1].Text!;
            var tokens = archive.Tokens(path);
            var stats = new Dictionary<string, float>();
            bool initial = false;
            int town = 1;
            for (int i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Type == 5)
                {
                    if (token.Text == "[initial value]") initial = true;
                    else if (token.Text is "[awakening 1]" or "[awakening 2]" ||
                        token.Text is "[growtype 1]" or "[growtype 2]" or "[growtype 3]"
                            or "[growtype 4]" or "[growtype 5]" or "[growtype 6]") initial = false;
                    if (token.Text == "[start town]")
                    {
                        if (i + 1 >= tokens.Count || (town = tokens[i + 1].ScanInt("[start town]")) is <= 0 or > byte.MaxValue)
                            throw new InvalidDataException($"{path} 的 [start town] 必须在 1..255 范围内。");
                    }
                    if (initial && token.Text != "[skill]" && i + 1 < tokens.Count && tokens[i + 1].Type is 2 or 4 && token.Text != null)
                        stats[token.Text] = tokens[i + 1].Type == 4 ? tokens[i + 1].Float : tokens[i + 1].Integer;
                }
            }
            if (!stats.TryGetValue("[HP MAX]", out float hp) || hp <= 0)
                throw new InvalidDataException($"85A 职业初始定义不完整：{path}");
            result.Add(job, new CharacterTemplate(job, path, town, stats, StartingEquipment(tokens, path, NativeItemCatalog.For(archive)),
                NativeCharacterInitialData.StatBytes(stats, resource: path), NativeCharacterInitialData.GrowthRows(tokens, path),
                NativeCharacterSkillGrants.For(archive).StartingSkills(job, path),
                NativeCharacterInitialData.Town(archive, town), NativeCharacterInitialData.SpAtLevelUp(archive, 1)));
        }
        return result;
    }

    private static WorldItem[] StartingEquipment(IReadOnlyList<ScriptToken> tokens, string path, NativeItemCatalog catalog)
    {
        const string tag = "[create equipment list]";
        int at = NativePvfSections.FindUnique(tokens, path, tag) + 1;
        var ids = new Dictionary<string, int>();
        while (at < tokens.Count && tokens[at].Type == 7)
        {
            string? kind = tokens[at++].Text;
            if (kind is not ("[coat]" or "[pants]" or "[weapon]") || at >= tokens.Count)
                throw new InvalidDataException($"{path} 的 {tag} 装备行无效。");
            int id = tokens[at++].ScanInt(tag);
            if (id <= 0 || !ids.TryAdd(kind, id))
                throw new InvalidDataException($"{path} 的 {tag} 装备行无效或重复：{kind}。");
        }
        if (ids.Count != 3 || at >= tokens.Count || tokens[at] is not { Type: 5, Text: "[/create equipment list]" })
            throw new InvalidDataException($"{path} 的 {tag} 缺少装备或结束标记。");
        WorldItem Equipment(string kind, int slot)
        {
            var definition = catalog.Get(ids[kind]);
            if (definition.Stackable || definition.EquipmentSlot != slot)
                throw new InvalidDataException($"{path} 的 {tag} 物品 {definition.Id} 与装备部位 {kind} 不符。");
            return new WorldItem("equipment", slot, definition.Id, 1, definition.Durability);
        }
        return [Equipment("[coat]", 13), Equipment("[pants]", 15), Equipment("[weapon]", 11)];
    }
}
