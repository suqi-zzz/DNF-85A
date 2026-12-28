namespace Native85Server.Data;

internal sealed record AvatarCompoundRow(int Item, int Value);

internal sealed class AvatarCompoundPart
{
    internal AvatarCompoundRow[] Normal = [], Rare = [], Upper = [], Ancient = [];
    internal int RareRate, UpperRate, Clone;
}

internal sealed class AvatarCompoundGrade(int grade)
{
    internal int Grade { get; } = grade;
    internal int UpperGrade { get; set; }
    internal AvatarCompoundPart[] Parts { get; } = Enumerable.Range(0,10).Select(_ => new AvatarCompoundPart()).ToArray();
    internal Dictionary<int,AvatarCompoundRow[]> Materials { get; } = [];
}

internal sealed class NativeAvatarCompoundCatalog
{
    private static readonly string[] Parts = ["hat","hair","face","coat","pants","shoes","neck","belt","skin","aurora"];
    private readonly Dictionary<int,SortedDictionary<int,AvatarCompoundGrade>> _jobs = [];
    internal AvatarCompoundGrade? For(int job, int kind, int recipe) =>
        _jobs.TryGetValue(job,out var grades) ? grades.Values.FirstOrDefault(g =>
            g.Materials.TryGetValue(kind,out var rows) && rows.Any(r => r.Item == recipe)) : null;

    internal IEnumerable<AvatarCompoundGrade> PreviewGrades(byte job) => _jobs[job].Values;
    internal int UpperBonus { get; }
    internal int LowerReduction { get; }
    internal int MasterBonus { get; }

    internal NativeAvatarCompoundCatalog(NativePvfArchive archive)
    {
        const string parameters = "etc/serverparameter.etc";
        var settings = archive.Tokens(parameters);
        for (int i=0; i<settings.Count; i++)
        {
            if (settings[i].Type != 5) continue;
            int Rate() => i+1 < settings.Count ? settings[i+1].ScanInt(parameters) : throw new InvalidDataException(parameters);
            switch (settings[i].Text)
            {
                case "[upper bind cube rate bonus]": UpperBonus = Rate(); break;
                case "[lower bind cube rate bonus]": LowerReduction = Rate(); break;
                case "[master bind cube rate bonus]": MasterBonus = Rate(); break;
            }
        }
        const string index = "etc/tw_compoundavatar.etc";
        var files = NativeCharacterInitialData.Index(archive,index);
        if (files.Count != NativeJobIds.Count) throw new InvalidDataException(index);
        foreach (var file in files.Values) ReadJob(archive,"etc/"+file);
        if (_jobs.Count != NativeJobIds.Count) throw new InvalidDataException(index);
    }

    private void ReadJob(NativePvfArchive archive, string path)
    {
        var tokens = archive.Tokens(path);
        SortedDictionary<int,AvatarCompoundGrade>? grades = null;
        AvatarCompoundGrade? current = null;
        int at = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        bool HasNumber() => at < tokens.Count && tokens[at].Type is 2 or 3 or 4;
        AvatarCompoundRow Row()
        {
            int item = Number(), value = Number();
            if (item < 0 || value < 0) throw new InvalidDataException(path);
            return new(item,value);
        }
        AvatarCompoundRow[] Counted()
        {
            int count = Number();
            if (count < 0 || count > (tokens.Count-at)/2) throw new InvalidDataException(path);
            var rows = new AvatarCompoundRow[count];
            for (int i=0; i<count; i++) rows[i] = Row();
            return rows;
        }
        AvatarCompoundRow[] ToNextTag()
        {
            var rows = new List<AvatarCompoundRow>();
            while (HasNumber()) rows.Add(Row());
            return rows.ToArray();
        }
        while (at < tokens.Count)
        {
            if (tokens[at++] is not { Type:5, Text: { } tag } || tag.StartsWith("[/")) continue;
            if (tag == "[character type]")
            {
                if (at == tokens.Count || tokens[at++] is not { Type:7, Text:{ } name }) throw new InvalidDataException(path);
                int job = NativeJobIds.FromTag(name);
                if (job >= NativeJobIds.Count || !_jobs.TryAdd(job,grades = new())) throw new InvalidDataException(path);
                continue;
            }
            if (tag == "[grade]")
            {
                int grade = Number();
                if (grades == null || grade < 1) throw new InvalidDataException(path);
                current = grades[grade] = new(grade);
                continue;
            }
            if (current == null) throw new InvalidDataException(path);
            switch (tag)
            {
                case "[upper grade]": current.UpperGrade = Number(); continue;
                case "[rare rate]":
                case "[upper rare rate]":
                case "[clone rare avatar info]":
                    while (at < tokens.Count && tokens[at] is { Type:7, Text:{ } partName })
                    {
                        at++;
                        int slot = Array.IndexOf(Parts,partName);
                        if (slot < 0) throw new InvalidDataException(path);
                        int rate = Number();
                        if (tag == "[rare rate]") current.Parts[slot].RareRate = rate;
                        else if(tag=="[upper rare rate]") current.Parts[slot].UpperRate = rate;
                        else current.Parts[slot].Clone = rate;
                    }
                    continue;
            }
            int kind = tag switch { "[material]" => 0, "[material_upper]" => 1, "[material_master]" => 2,
                "[material_lower]" => 3, "[material_ancient]" => 4, _ => -1 };
            if (kind >= 0)
            {
                _ = Number();
                var rows = ToNextTag();
                if (rows.Any(r => r.Value != 1)) throw new InvalidDataException(path);
                current.Materials[kind] = rows;
                continue;
            }
            for (int i=0; i<Parts.Length; i++)
            {
                var part = current.Parts[i];
                if (tag == $"[{Parts[i]} avatar]")
                {
                    // The TW importer (0x80A2DD0) stores pools at +124, +404 and +244.
                    part.Rare = Counted();
                    part.Normal = Counted();
                    part.Upper = ToNextTag();
                    break;
                }
                if (tag == $"[{Parts[i]} rare avatar]") { part.Ancient = ToNextTag(); break; }
            }
        }
    }
}
