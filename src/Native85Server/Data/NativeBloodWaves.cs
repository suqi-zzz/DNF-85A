namespace Native85Server.Data;

internal sealed record NativeBloodMonster(int Id, int SpawnType, int X, int Y, int Range, int Duration,
    int Interval, int InitialCount, int CountIncrement, int Spawns)
{
    internal int CountAt(int phase) => checked(InitialCount + CountIncrement * phase);
}

internal sealed record NativeBloodPhase(int Round, NativeBloodMonster Monster, int Delay, float Rate,
    int Order, int TimerCount, byte Difficulty);

internal sealed record NativeBloodWaves(bool Ultimate, NativeBloodPhase[] Phases)
{
    internal static NativeBloodWaves Read(IReadOnlyList<ScriptToken> tokens, int first, string path)
    {
        bool ultimate = tokens[first].Text == "[ultimate monster]";
        int at = first + 1;
        int Number() => at < tokens.Count ? tokens[at++].ScanInt(path) : throw new InvalidDataException(path);
        void End(string tag)
        {
            if (at >= tokens.Count || tokens[at] is not {Type:5} || tokens[at++].Text != tag)
                throw new InvalidDataException($"{path} {tag}");
        }
        var monsters = new List<NativeBloodMonster>();
        while (at < tokens.Count && tokens[at].Type != 5)
        {
            var m = new NativeBloodMonster(Number(),Number(),Number(),Number(),Number(),Number(),Number(),Number(),Number(),Number());
            if (m.Id <= 0 || m.Spawns < 1 || m.Interval < 0 || m.Duration-500L <= (long)m.Interval*m.Spawns ||
                m.InitialCount < 0 || m.CountAt(m.Spawns-1) < 0)
                throw new InvalidDataException($"祭坛怪物的阶段或时间无效：{path} {m.Id}");
            monsters.Add(m);
        }
        End(ultimate ? "[/ultimate monster]" : "[/blood monster]");
        string phaseTag = ultimate ? "[ultimate phase time]" : "[blood phase time]";
        at = NativePvfSections.FindUnique(tokens,path,phaseTag) + 1;
        var phases = new List<NativeBloodPhase>();
        int expected = 0, registered = 0;
        while (at < tokens.Count && tokens[at].Type != 5)
        {
            int round=Number(), index=Number(), delay=Number();
            if (at >= tokens.Count) throw new InvalidDataException(path);
            float rate=tokens[at++].ScanFloat(path);
            int order=Number(), count=Number();
            byte difficulty=0;
            if (ultimate)
            {
                if (at >= tokens.Count || tokens[at++].Text is not { Length:1 } letter || letter[0] is < 'A' or > 'E')
                    throw new InvalidDataException($"极限祭坛难度分组无效：{path}");
                difficulty=(byte)(letter[0]-'A'+1);
            }
            if ((uint)index >= monsters.Count || count is < 0 or > 10 || delay <= 0 || !float.IsFinite(rate) ||
                (phases.Count == 0 && (round != 0 || order != 0)))
                throw new InvalidDataException($"祭坛刷怪轮次无效：{path} {phases.Count}");
            if (phases.LastOrDefault() is { } last)
            {
                if (round != last.Round && order != 0 || !ultimate && round == last.Round &&
                    (order < last.Order || order == last.Order && (last.TimerCount == 0 || count == 0 ||
                     count > last.TimerCount || order == 0 && delay < last.Delay)))
                    throw new InvalidDataException($"祭坛刷怪序号无效：{path} {phases.Count}");
                if (expected != 0 && count > last.TimerCount || count == 0 && registered != 0)
                {
                    if (registered != expected) throw new InvalidDataException($"祭坛计时组未完整：{path}");
                    registered=expected=0;
                }
            }
            if (count > 0)
            {
                if (count != 1) expected=count;
                registered++;
            }
            phases.Add(new(round,monsters[index],delay,rate,order,count,difficulty));
        }
        End("[/"+phaseTag[1..]);
        if (phases.Count < 2 || phases[^1].Round == phases[^2].Round && phases[^1].TimerCount != 0)
            throw new InvalidDataException($"祭坛末轮无效：{path}");
        for (int i=0;i<phases.Count;)
        {
            int end=i+Math.Max(1,phases[i].TimerCount);
            if (end>phases.Count || phases.GetRange(i,end-i).Any(p=>p.Round!=phases[i].Round || p.Difficulty!=phases[i].Difficulty))
                throw new InvalidDataException($"祭坛并行刷怪组跨越轮次：{path} {i}");
            i=end;
        }
        return new(ultimate,phases.ToArray());
    }
}
