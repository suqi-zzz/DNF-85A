namespace Native85Server.Data;

internal sealed class NativeQuickPartyRules
{
    private readonly HashSet<int> _excluded = [];
    private readonly Dictionary<(bool Ancient, int Difficulty),int> _minimum = [];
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
    }
    internal int Minimum(NativeDungeonDefinition dungeon, int difficulty) => _excluded.Contains(dungeon.Id) ||
        difficulty!=0 && (dungeon.QuestNpcDungeon || dungeon.BloodDungeonType!=0) ? 0 :
        _minimum.GetValueOrDefault((dungeon.DeclaredTags.Contains("[ancient dungeon]"),difficulty));
}
