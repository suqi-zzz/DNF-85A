namespace Native85Server.Data;

internal sealed class NativeQuickPartyRules
{
    private readonly HashSet<int> _excluded = [];
    private readonly Dictionary<(bool Ancient, int Difficulty),int> _minimum = [];
    private readonly List<(int A, int B)> _hellWeights = [];
    private readonly List<int> _cardGoldPercents = [];
    internal NativeQuickPartyRules(NativePvfArchive archive)
    {
        const string file = "etc/quickparty.etc";
        var tokens = archive.Tokens(file);
        int at = NativePvfSections.FindUnique(tokens,file,"[unable to quickparty]") + 1;
        while (at < tokens.Count && tokens[at].Type != 5) _excluded.Add(tokens[at++].ScanInt(file));
        at = NativePvfSections.FindUnique(tokens,file,"[require party num]") + 1;
        while (at < tokens.Count && tokens[at].Type != 5)
        {
            bool ancient = tokens[at++].Text switch { "[normal]" => false, "[ancient]" => true, _ => throw new InvalidDataException(file) };
            if (at+1 >= tokens.Count) throw new InvalidDataException(file);
            int diff = tokens[at++].Text switch { "[easy]" => 0, "[medium]" => 1, "[hard]" => 2, "[ultimate]" => 3, _ => throw new InvalidDataException(file) };
            int members = tokens[at++].ScanInt(file);
            if (members is <1 or >4) throw new InvalidDataException(file);
            _minimum[(ancient,diff)]=members;
        }
        for (int index = 0; index < tokens.Count; index++)
        {
            if (tokens[index] is { Type: 5, Text: "[increase gold card]" })
            {
                at = index + 1;
                while (at < tokens.Count && tokens[at].Type != 5)
                {
                    if (at + 2 >= tokens.Count || tokens[at + 2].Type != 7)
                        throw new InvalidDataException(file + " [increase gold card]");
                    _ = tokens[at++].ScanInt(file);
                    _cardGoldPercents.Add(tokens[at++].ScanInt(file));
                    at++;
                }
                index = at - 1;
                continue;
            }
            if (tokens[index] is not { Type: 5, Text: "[hell ratio]" }) continue;
            at = index + 1;
            if (at + 2 >= tokens.Count || tokens[at++].Type != 7)
                throw new InvalidDataException(file + " [hell ratio]");
            // The importer retains the two header values; increase_hell_party_ratio uses its own level check.
            _ = tokens[at++].ScanInt(file);
            _ = tokens[at++].ScanInt(file);
            while (at < tokens.Count && tokens[at].Type != 5)
            {
                if (at + 2 >= tokens.Count) throw new InvalidDataException(file + " [hell ratio]");
                _ = tokens[at++].ScanInt(file);
                int second = tokens[at++].ScanInt(file);
                int first = tokens[at++].ScanInt(file);
                _hellWeights.Add((first, second));
            }
            index = at - 1;
        }
    }
    internal int ResultCardGold(int gold, int members)
    {
        int row = members - 2;
        // increase_result_card_gold leaves the basic reward's dungeon key at its constructor default.
        if ((uint)row >= _cardGoldPercents.Count || _excluded.Contains(0)) return gold;
        float rate = 1f + _cardGoldPercents[row] / 100f;
        return checked((int)(gold * (double)rate));
    }
    internal (int A, int B)? RandomHellWeights(int dungeon, int members, int averageLevel)
    {
        int row = members - 2;
        return averageLevel >= 60 && !_excluded.Contains(dungeon) && (uint)row < _hellWeights.Count
            ? _hellWeights[row] : null;
    }
    internal int Minimum(NativeDungeonDefinition dungeon, int difficulty) => _excluded.Contains(dungeon.Id) ||
        difficulty!=0 && (dungeon.QuestNpcDungeon || dungeon.BloodDungeonType!=0) ? 0 :
        _minimum.GetValueOrDefault((dungeon.DeclaredTags.Contains("[ancient dungeon]"),difficulty));
}
