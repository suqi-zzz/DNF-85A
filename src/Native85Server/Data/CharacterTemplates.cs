namespace Native85Server.Data;

internal sealed record StartingItem(string Location, int Slot, int ItemId);
internal sealed record CharacterTemplate(byte Job, string Resource, int StartTown,
    IReadOnlyDictionary<string, float> InitialStats, IReadOnlyList<StartingItem> StartingItems,
    byte[] StatBytes, IReadOnlyList<InitialSkill> Skills, InitialTown Town, int InitialSp);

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
            var equipment = new Dictionary<string, int>();
            bool initial = false, createItems = false; int town = 1;
            for (int i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Type == 5)
                {
                    if (token.Text == "[initial value]") initial = true;
                    else if (token.Text?.StartsWith("[growtype ", StringComparison.Ordinal) == true) initial = false;
                    if (token.Text == "[create equipment list]") createItems = true;
                    else if (token.Text == "[/create equipment list]") createItems = false;
                    if (token.Text == "[start town]" && i + 1 < tokens.Count && tokens[i + 1].Type == 2)
                        town = tokens[i + 1].Integer;
                    if (initial && token.Text != "[skill]" && i + 1 < tokens.Count && tokens[i + 1].Type is 2 or 4 && token.Text != null)
                        stats[token.Text] = tokens[i + 1].Type == 4 ? tokens[i + 1].Float : tokens[i + 1].Integer;
                }
                else if (createItems && token.Type == 7 && i + 1 < tokens.Count && tokens[i + 1].Type == 2)
                    equipment[token.Text!] = tokens[++i].Integer;
            }
            if (!stats.TryGetValue("[HP MAX]", out float hp) || hp <= 0
                || !equipment.TryGetValue("[coat]", out int coat)
                || !equipment.TryGetValue("[pants]", out int pants)
                || !equipment.TryGetValue("[weapon]", out int weapon)
                || coat <= 0 || pants <= 0 || weapon <= 0)
                throw new InvalidDataException($"85A 职业初始定义不完整：{path}");
            // Native 85A slots are weapon=11, coat=13, pants=15. The user
            // requests an equipped starting weapon instead of a bag gift.
            StartingItem[] items = [new("equipment", 13, coat), new("equipment", 15, pants), new("equipment", 11, weapon)];
            int startTown = town > 0 ? town : 1; // original create owner uses 1 when the .chr has no start town
            result.Add(job, new CharacterTemplate(job, path, startTown, stats, items,
                NativeCharacterInitialData.StatBytes(stats, resource: path), NativeCharacterInitialData.Skills(archive, job, tokens, path),
                NativeCharacterInitialData.Town(archive, startTown), NativeCharacterInitialData.InitialSp(archive)));
        }
        return result;
    }
}
