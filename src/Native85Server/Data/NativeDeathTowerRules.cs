namespace Native85Server.Data;

internal sealed class NativeDeathTowerRules
{
    internal int[] ItemProbability { get; }
    internal float GoldWeight { get; }
    internal float[] RewardExperience { get; }
    internal float[] IllusionExperience { get; }
    internal int[] RewardCards { get; }
    internal int[] IllusionCards { get; }
    internal float ApcExperienceWeight { get; }
    internal float MonsterExperienceWeight { get; }

    internal int CardCount(NativeDungeonDefinition dungeon, int stage, int recordBonus)
    {
        if (recordBonus < 0) throw new ArgumentOutOfRangeException(nameof(recordBonus));
        var cards = dungeon.IsBossTower || dungeon.LimitsTowerConsumables ? RewardCards : IllusionCards;
        return (int)Math.Min(Math.Min(10, dungeon.TowerMaxRewardCards), (long)AtStage(cards,stage) + recordBonus);
    }

    internal float ExperienceWeight(NativeDungeonDefinition dungeon, int stage) =>
        AtStage(dungeon.IsBossTower || dungeon.LimitsTowerConsumables ? RewardExperience : IllusionExperience, stage);

    internal uint BaseClearExperience(NativeDungeonDefinition dungeon, int stage, uint levelReward)
    {
        float experience = checked(levelReward * (uint)stage) * ExperienceWeight(dungeon, stage);
        return checked((uint)experience);
    }

    internal (int Gold, int Item) ProbabilityThresholds(int stage)
    {
        if (stage <= 0) throw new ArgumentOutOfRangeException(nameof(stage));
        int scale = Math.Min(10, stage);
        return (checked(scale * ItemProbability[0]), checked(scale * ItemProbability[1]));
    }

    private static T AtStage<T>(T[] table, int stage) =>
        stage > 0 && stage <= table.Length ? table[stage - 1] : throw new InvalidDataException($"塔奖励缺少第 {stage} 层。");

    internal NativeDeathTowerRules(NativePvfArchive archive,string file="etc/deathtower.etc")
    {
        var tokens = archive.Tokens(file);

        int Find(string tag)
        {
            return NativePvfSections.FindUnique(tokens,file,tag) + 1;
        }
        float Scalar(string tag)
        {
            int at = Find(tag);
            float value = tokens[at].ScanFloat(file);
            if (value < 0) throw new InvalidDataException($"死亡之塔倍率为负：{tag}");
            return value;
        }
        float[] Floats(string tag)
        {
            int at = Find(tag);
            var values = new List<float>();
            while (at < tokens.Count && !(tokens[at].Type == 5 && tokens[at].Text == "[/" + tag[1..]))
            {
                float value = tokens[at++].ScanFloat(tag);
                if (value < 0) throw new InvalidDataException($"死亡之塔倍率为负：{tag}");
                values.Add(value);
            }
            if (at >= tokens.Count || values.Count == 0) throw new InvalidDataException($"死亡之塔表长度无效：{tag}");
            return values.ToArray();
        }
        int[] Integers(string tag)
        {
            int at = Find(tag);
            var values = new List<int>();
            while (at < tokens.Count && !(tokens[at].Type == 5 && tokens[at].Text == "[/" + tag[1..]))
            {
                int value = tokens[at++].ScanInt(tag);
                if (value < 0) throw new InvalidDataException($"死亡之塔卡牌数量为负：{tag}");
                values.Add(value);
            }
            if (at >= tokens.Count || values.Count == 0) throw new InvalidDataException($"死亡之塔表长度无效：{tag}");
            return values.ToArray();
        }
        int prob = Find("[reward item prob]");
        if (prob + 2 >= tokens.Count) throw new InvalidDataException(file);
        int first = tokens[prob].ScanInt(file), second = tokens[prob+1].ScanInt(file), third = tokens[prob+2].ScanInt(file);
        if (first < 0 || second < 0 || third < 0 || (long)first + second + third > int.MaxValue)
            throw new InvalidDataException("死亡之塔奖励概率累计溢出。");
        ItemProbability = [first, first+second, first+second+third];
        GoldWeight = Scalar("[reward gold weight]");
        RewardExperience = Floats("[reward exp weight]");
        IllusionExperience = file=="etc/deathtower.etc" ? Floats("[illusion reward exp weight]") : [];
        RewardCards = Integers("[reward card num]");
        IllusionCards = file=="etc/deathtower.etc" ? Integers("[illusion reward card num]") : [];
        ApcExperienceWeight = Scalar("[apc exp weight]");
        MonsterExperienceWeight = Scalar("[monster exp weight]");
    }
}
