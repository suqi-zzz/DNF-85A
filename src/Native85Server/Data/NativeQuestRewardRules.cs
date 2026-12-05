namespace Native85Server.Data;

internal sealed class NativeQuestRewardRules
{
    private readonly Dictionary<byte, int> _weights;
    private readonly int[] _experience;
    private readonly int[] _gold;
    private readonly NativeGoldLimits _moneyLimits;
    private readonly int _green, _grey, _balKunPenalty;
    private NativeQuestRewardRules(Dictionary<byte, int> weights, int[] experience, int[] gold,
        NativeGoldLimits moneyLimits, int green, int grey, int balKunPenalty)
    { _weights = weights; _experience = experience; _gold = gold; _moneyLimits = moneyLimits; _green = green; _grey = grey; _balKunPenalty = balKunPenalty; }
    internal static NativeQuestRewardRules Load(NativePvfArchive archive)
    {
        const string resource = "n_quest/questparameter.etc";
        var tokens = archive.Tokens(resource);
        var weights = new Dictionary<byte, int>();
        var experience = new List<int>(); var gold = new List<int>();
        int green = 0, grey = 0, balKunPenalty = 0;
        int Number(ref int at, string tag)
        {
            if (++at >= tokens.Count) throw new InvalidDataException($"任务参数 {tag} 缺少数值。");
            return tokens[at].ScanInt(tag);
        }
        for (int at = 0; at < tokens.Count; at++)
        {
            if (tokens[at].Type != 5) continue;
            switch (tokens[at].Text)
            {
                case "[difficulty]":
                    while (++at < tokens.Count && tokens[at] is not { Type: 5, Text: "[/difficulty]" })
                    {
                        if (tokens[at].Type == 5) continue;
                        byte key = NativeScriptStrings.ReadFirstByte(archive, tokens, ref at, resource + " [difficulty]");
                        weights.TryAdd(key, Number(ref at, "[difficulty]"));
                    }
                    if (at == tokens.Count) throw new InvalidDataException("任务参数 [difficulty] 未闭合。");
                    break;
                case "[green level penalty]": green = Number(ref at, "[green level penalty]"); break;
                case "[grey level penalty]": grey = Number(ref at, "[grey level penalty]"); break;
                case "[bal kun penalty]": balKunPenalty = Number(ref at, "[bal kun penalty]"); break;
                case "[exp reward table]":
                case "[gold reward table]":
                    string tag = tokens[at].Text!;
                    var table = tag == "[exp reward table]" ? experience : gold;
                    // The native importer appends up to 200 integers per occurrence.
                    for (int i = 0; i < 200 && at + 1 < tokens.Count && tokens[at + 1].Type is 2 or 3 or 4; i++)
                        table.Add(Number(ref at, tag));
                    break;
            }
        }
        if (experience.Count <= NativeExperience.MaximumLevel || gold.Count <= NativeExperience.MaximumLevel
            || experience.Any(value => value < 0) || gold.Any(value => value < 0))
            throw new InvalidDataException("任务原生经验或金钱表不完整。");
        return new(weights, experience.ToArray(), gold.ToArray(), NativeGoldLimits.Load(archive), green, grey, balKunPenalty);
    }
    internal (int Experience, int Gold) Calculate(NativeQuestDefinition quest, int level, int helpControlRatio = 0)
        => Calculate(quest,level,helpControlRatio,0,out _);

    internal (int Experience, int Gold) Calculate(NativeQuestDefinition quest,int level,int helpControlRatio,
        int premiumRate,out int premiumBonus)
    {
        int difference = level - quest.MinimumLevel;
        int penalty = quest.IgnoreLevelPenalty ? 100 : difference > 11 ? _grey : difference > 6 ? _green : 100;
        int expLevel = quest.Event || quest.IgnoreLevelPenalty ? level : quest.MinimumLevel;
        int goldLevel = quest.IgnoreLevelPenalty ? level : quest.MinimumLevel;
        if (expLevel < 0 || expLevel >= _experience.Length || goldLevel < 0 || goldLevel >= _gold.Length)
            throw new InvalidDataException("任务奖励等级超出原生表范围。");
        int weight = _weights.GetValueOrDefault(quest.Difficulty, 100); // native getRewardWeight fallback
        Int128 exp = quest.Grade == 4 ? 0 : penalty * ((Int128)weight * _experience[expLevel] / 100) / 100;
        premiumBonus = checked((int)(exp*premiumRate/100));
        exp += premiumBonus;
        bool hasMoney = quest.RewardItems.Any(item => item.ItemId == 0);
        Int128 gold = hasMoney ? quest.GoldMultiple * ((Int128)penalty * _gold[goldLevel] / 100) / 100 : 0;
        if (exp < 0 || exp > int.MaxValue || gold < 0 || gold > int.MaxValue)
            throw new InvalidDataException($"任务 {quest.Id} 的 PVF 奖励超出本地保存范围，经验 {exp}，金币 {gold}。");
        int reduction = Math.Min(100, helpControlRatio / 10000);
        if (reduction > _balKunPenalty)
        {
            exp = exp * (100 - reduction) / 100;
            gold = gold * (100 - reduction) / 100;
        }
        return ((int)exp, (int)gold);
    }
    internal int MoneyLimit(int level) => _moneyLimits.AtLevel(level);
}
