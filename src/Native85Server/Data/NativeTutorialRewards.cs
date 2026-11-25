namespace Native85Server.Data;

internal sealed record TutorialRewardItem(int ItemId, int Count, int StackLimit, string Resource);

internal sealed class NativeTutorialRewards
{
    private readonly IReadOnlyDictionary<uint, TutorialRewardItem[]> _rewards;
    internal NativeItemCatalog Items { get; }
    internal NativeGoldLimits GoldLimits { get; }
    private NativeTutorialRewards(IReadOnlyDictionary<uint, TutorialRewardItem[]> rewards, NativeItemCatalog items, NativeGoldLimits goldLimits)
    { _rewards = rewards; Items = items; GoldLimits = goldLimits; }
    internal IReadOnlyList<TutorialRewardItem> ForFlag(uint flag) =>
        _rewards.TryGetValue(flag, out var items) ? items : [];

    internal static NativeTutorialRewards Load(NativePvfArchive archive)
    {
        const string resource = "etc/serverparameter.etc";
        var script = archive.Tokens(resource);
        var rows = new Dictionary<uint, List<TutorialRewardItem>>();
        int ScanInt(ScriptToken token)
        {
            if (token.Type == 2) return token.Integer;
            if (token.Type == 4 && float.IsFinite(token.Float)
                && (double)token.Float is >= int.MinValue and <= int.MaxValue) return (int)token.Float;
            throw new InvalidDataException($"原生教程奖励 {resource} 含无效 ScanInt 值。");
        }

        for (int section = 0; section < script.Count; section++)
        {
            if (script[section].Type != 5 || script[section].Text != "[escalade tutorial reward]") continue;
            int end = section + 1;
            while (end < script.Count && script[end].Type != 5) end++;
            for (int at = section + 1; at < end;)
            {
                if (script[at].Type is not (2 or 4)) break;
                if (at + 2 >= end || script[at + 1].Type is not (2 or 4)
                    || script[at + 2].Type is not (2 or 4))
                    throw new InvalidDataException("原生教程奖励三整数记录截断。");
                int flag = ScanInt(script[at]), item = ScanInt(script[at + 1]), count = ScanInt(script[at + 2]);
                if (flag is < 0 or > 77 || count <= 0)
                    throw new InvalidDataException("当前教程奖励使用了不支持或缺失的物品。");
                var definition = item == 0 ? null : NativeItemCatalog.For(archive).Get(item);
                string path = definition?.Resource ?? "currency:gold"; int limit = definition?.StackLimit ?? int.MaxValue;
                if (!rows.TryGetValue((uint)flag, out var list)) rows.Add((uint)flag, list = []);
                list.Add(new TutorialRewardItem(item, count, limit, path));
                at += 3;
            }
            section = end - 1;
        }
        return new NativeTutorialRewards(rows.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()), NativeItemCatalog.For(archive), NativeGoldLimits.Load(archive));
    }
}
