namespace Native85Server.Data;

internal sealed class NativeQuestRewardRules
{
    private readonly Dictionary<string, int> _weights;
    private readonly int[] _experience;
    private readonly int[] _gold;
    private readonly NativeGoldLimits _moneyLimits;
    private readonly int _green, _grey;
    private NativeQuestRewardRules(Dictionary<string, int> weights, int[] experience, int[] gold,
        NativeGoldLimits moneyLimits, int green, int grey)
    { _weights = weights; _experience = experience; _gold = gold; _moneyLimits = moneyLimits; _green = green; _grey = grey; }
    internal static NativeQuestRewardRules Load(NativePvfArchive archive)
    {
        var tokens = archive.Tokens("n_quest/questparameter.etc");
        ScriptToken[] Row(string tag)
        {
            int at = Enumerable.Range(0, tokens.Count).Single(i => tokens[i].Type == 5 && tokens[i].Text == tag);
            int end = at + 1; while (end < tokens.Count && tokens[end].Type != 5) end++;
            return tokens.Skip(at + 1).Take(end - at - 1).ToArray();
        }
        int[] Ints(string tag) => Row(tag).Select(token => token.Type == 2 ? token.Integer
            : throw new InvalidDataException($"任务参数 {tag} 类型错误。")).ToArray();
        var weights = new Dictionary<string, int>(); var difficulty = Row("[difficulty]");
        if (difficulty.Length % 2 != 0) throw new InvalidDataException("任务难度权重截断。");
        for (int at = 0; at < difficulty.Length; at += 2)
        {
            if (difficulty[at].Type != 7 || difficulty[at + 1].Type != 2 || difficulty[at].Text?.Length != 1)
                throw new InvalidDataException("任务难度权重类型错误。");
            weights.Add(difficulty[at].Text!, difficulty[at + 1].Integer);
        }
        var experience = Ints("[exp reward table]"); var gold = Ints("[gold reward table]");
        var green = Ints("[green level penalty]"); var grey = Ints("[grey level penalty]");
        if (experience.Length < 86 || gold.Length < 86 || green.Length != 1 || grey.Length != 1
            || experience.Any(value => value < 0) || gold.Any(value => value < 0))
            throw new InvalidDataException("任务原生经验或金钱表不完整。");
        return new(weights, experience, gold, NativeGoldLimits.Load(archive), green[0], grey[0]);
    }
    internal (int Experience, int Gold) Calculate(NativeQuestDefinition quest, int level)
    {
        int difference = level - quest.MinimumLevel;
        int penalty = quest.IgnoreLevelPenalty ? 100 : difference > 11 ? _grey : difference > 6 ? _green : 100;
        int expLevel = quest.Event || quest.IgnoreLevelPenalty ? level : quest.MinimumLevel;
        int goldLevel = quest.IgnoreLevelPenalty ? level : quest.MinimumLevel;
        if (expLevel < 0 || expLevel >= _experience.Length || goldLevel < 0 || goldLevel >= _gold.Length)
            throw new InvalidDataException("任务奖励等级超出原生表范围。");
        int weight = _weights.GetValueOrDefault(quest.Difficulty, 100); // native getRewardWeight fallback
        int exp = quest.Grade == 4 ? 0 : checked((int)(penalty * (weight * (long)_experience[expLevel] / 100) / 100));
        bool hasMoney = quest.RewardItems.Any(item => item.ItemId == 0);
        int gold = hasMoney ? checked((int)(quest.GoldMultiple * (penalty * (long)_gold[goldLevel] / 100) / 100)) : 0;
        return (exp, gold);
    }
    internal int MoneyLimit(int level) => _moneyLimits.AtLevel(level);
}
