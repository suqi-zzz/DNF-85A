namespace Native85Server.Data;

internal sealed record NativeAltarMap(int Id, int BasisLevel);
internal sealed record NativeAltarPrize(int Item, int Count, bool EventOnly);
internal sealed record NativeAltarRoundPrize(int From, int To, NativeAltarPrize[] Items);
internal sealed record NativeAltarStage(int Id, string Resource, bool Survival, int Next,
    NativeAltarMap?[] Maps, NativeAltarPrize[][] Rewards, int[] SurvivalMaps, NativeAltarRoundPrize[] RoundRewards);

internal sealed class NativeAltarStages
{
    internal IReadOnlyDictionary<int,NativeAltarStage> Stages { get; }
    internal int First { get; }

    internal NativeAltarStages(NativePvfArchive archive)
    {
        var ordered = new List<(int Key,int Stage,bool Survival)>();
        foreach (var relative in NativeCharacterInitialData.Index(archive,"stagemap/stagemap.lst").Values)
            ReadOrder(archive,"stagemap/" + relative,ordered);
        var list = ordered.OrderBy(s => s.Key).ToArray();
        var stages = new Dictionary<int,NativeAltarStage>();
        var dungeons = NativeDungeonCatalog.For(archive).Index;
        for (int i = 0; i < list.Length; i++)
        {
            var stage = list[i];
            if (!dungeons.TryGetValue(stage.Stage,out string? resource))
                throw new InvalidDataException($"祭坛关卡 {stage.Stage} 缺少地下城定义。");
            stages.TryAdd(stage.Stage,ReadStage(archive,stage.Stage,"dungeon/"+resource,stage.Survival,
                i+1 == list.Length ? 0 : list[i+1].Stage));
        }
        Stages = stages;
        if (list.Length > 0) First = list[0].Stage;
    }

    private static void ReadOrder(NativePvfArchive archive, string path, List<(int,int,bool)> order)
    {
        var tokens = archive.Tokens(path);
        int area = 0, district = 0, ordinal = 0, survival = 0;
        int at = 0;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        int Key(int districtId, int position) => unchecked(position + 1000 + 100000000 * (area + 100) + 10000 * (districtId + 1000));
        while (at < tokens.Count)
        {
            var token = tokens[at++];
            if (token.Type != 5) continue;
            switch (token.Text)
            {
                case "[area]": area = Number(); district = 0; survival = 0; break;
                case "[district]": district = Number(); ordinal = 0; break;
                case "[stage]":
                    while (at < tokens.Count && tokens[at].Type != 5)
                    {
                        int stage = Number();
                        Number(); Number(); Number(); // map position and slot type are client presentation
                        order.Add((Key(district,ordinal++),stage,false));
                    }
                    break;
                case "[survival]": survival = Number(); break;
                case "[/area]" when survival > 0: order.Add((Key(district+1,0),survival,true)); break;
            }
        }
    }

    private static NativeAltarStage ReadStage(NativePvfArchive archive, int id, string path, bool survival, int next)
    {
        var tokens = archive.Tokens(path);
        NativeAltarMap?[] maps = new NativeAltarMap?[3];
        NativeAltarPrize[][] rewards = [[],[],[]];
        var survivalMaps = new List<int>();
        var rounds = new List<NativeAltarRoundPrize>();
        int at = 0;
        string? Peek() => at < tokens.Count ? tokens[at].Text : null;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        int Difficulty(string? name) => name switch { "easy" or "[easy]" => 0, "medium" or "[medium]" => 1,
            "hard" or "[hard]" => 2, _ => throw new InvalidDataException(path + " " + name) };
        void End(string tag)
        {
            if (at >= tokens.Count || tokens[at++].Text != tag) throw new InvalidDataException(path + " " + tag);
        }
        NativeAltarPrize[] Prizes()
        {
            var items = new List<NativeAltarPrize>();
            while (at < tokens.Count && tokens[at].Type != 5)
            {
                string? kind = tokens[at++].Text;
                if (kind is not ("normal" or "event")) throw new InvalidDataException(path);
                int item = Number(), count = Number();
                if (item <= 0 || count <= 0) throw new InvalidDataException(path);
                items.Add(new(item,count,kind == "event"));
            }
            return items.ToArray();
        }
        while (at < tokens.Count)
        {
            var tag = tokens[at++];
            if (tag.Type != 5) continue;
            switch (tag.Text)
            {
                case "[advance altar type]":
                    if (Peek() != (survival ? "survival" : "normal")) throw new InvalidDataException(path);
                    at++; break;
                case "[advance altar map]":
                    while (at < tokens.Count && tokens[at].Type == 7)
                    {
                        int difficulty = Difficulty(tokens[at++].Text);
                        maps[difficulty] = new(Number(),Number());
                    }
                    End("[/advance altar map]"); break;
                case "[advance altar clear reward]":
                    while (Peek() is "[easy]" or "[medium]" or "[hard]")
                    {
                        string difficulty = tokens[at++].Text!;
                        rewards[Difficulty(difficulty)] = Prizes();
                        End("[/" + difficulty[1..]);
                    }
                    End("[/advance altar clear reward]"); break;
                case "[advance altar survival map]":
                    while (at < tokens.Count && tokens[at].Type != 5) survivalMaps.Add(Number());
                    End("[/advance altar survival map]"); break;
                case "[advance altar survival clear reward]":
                    while (Peek() == "[type]")
                    {
                        at++;
                        int from = 0, to = 0; NativeAltarPrize[] items = [];
                        while (Peek() is "[round]" or "[list]")
                        {
                            if (tokens[at++].Text == "[round]") { from = Number(); to = Number(); End("[/round]"); }
                            else { items = Prizes(); End("[/list]"); }
                        }
                        End("[/type]");
                        rounds.Add(new(from,to,items));
                    }
                    End("[/advance altar survival clear reward]"); break;
            }
        }
        return new(id,path,survival,next,maps,rewards,survivalMaps.ToArray(),rounds.ToArray());
    }
}
