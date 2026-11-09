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
        var script = archive.Tokens("etc/serverparameter.etc");
        var rows = new Dictionary<uint, List<TutorialRewardItem>>();
        int start = script.Select((token, at) => (token, at))
            .Where(pair => pair.token.Text == "[escalade tutorial reward]")
            .Select(pair => pair.at).SingleOrDefault(-1);
        if (start < 0) throw new InvalidDataException("原生 PVF 缺少教程奖励表。");
        for (int at = start + 1; at < script.Count && script[at].Type == 2; at += 3)
        {
            if (at + 2 >= script.Count || script[at + 1].Type != 2 || script[at + 2].Type != 2)
                throw new InvalidDataException("原生教程奖励三整数记录截断。");
            int flag = script[at].Integer, item = script[at + 1].Integer, count = script[at + 2].Integer;
            if (flag is < 0 or > 77 || count <= 0)
                throw new InvalidDataException("当前教程奖励使用了不支持或缺失的物品。");
            var definition = item == 0 ? null : NativeItemCatalog.For(archive).Get(item);
            string path = definition?.Resource ?? "currency:gold"; int limit = definition?.StackLimit ?? int.MaxValue;
            if (!rows.TryGetValue((uint)flag, out var list)) rows.Add((uint)flag, list = []);
            list.Add(new TutorialRewardItem(item, count, limit, path));
        }
        return new NativeTutorialRewards(rows.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()), NativeItemCatalog.For(archive), NativeGoldLimits.Load(archive));
    }
}
