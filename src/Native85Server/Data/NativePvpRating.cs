namespace Native85Server.Data;

// PvpUserTable::Calculate takes its roster at battle start, including players who later leave.
internal sealed class NativePvpRating(int[] sides, byte[] grades)
{
    private static int Filter(int grade) => grade switch { > 34 => -1, > 20 => 20, > 9 => grade - 9, _ => 0 };

    private static float Expect(int a, int b, int? comparison)
    {
        int left = Filter(a), right = Filter(b);
        bool original = ((left == 1 && right == 0) || (left == 0 && right == 1)) && (comparison == null || comparison > 9);
        if (original) { left = a; right = b; }
        if (left is < 0 or > 20 || right is < 0 or > 20) return -1;
        if (left == right || original || (left != 0 && right != 0)) return (float)((left - right) * 0.024 + 0.5);
        return left == 0 ? 0 : 1;
    }

    internal int[] Changes(int winner, bool teamMode)
    {
        var groups = Enumerable.Range(0, sides.Length).Where(i => sides[i] >= 0).GroupBy(i => sides[i])
            .ToDictionary(g => g.Key, g => g.Select(i => (int)grades[i]).ToArray());
        var changes = new int[sides.Length];
        if (!groups.TryGetValue(winner, out var winners)) return changes;
        var points = new Dictionary<int, float> { [winner] = 0 };
        foreach (var (opponent, opponents) in groups.OrderBy(g => g.Key))
        {
            if (opponent == winner) continue;
            float a = 0, b = 0;
            for (int slot = 0; slot < Math.Max(winners.Length, opponents.Length); slot++)
            {
                int? comparison = slot < winners.Length ? winners[slot] : null;
                if (comparison.HasValue)
                    foreach (int grade in opponents) a += Expect(comparison.Value, grade, comparison);
                if (slot < opponents.Length)
                    foreach (int grade in winners) b += Expect(opponents[slot], grade, comparison);
            }
            for (int ghost = opponents.Length; ghost < winners.Length; ghost++)
                foreach (int grade in winners) a += Expect(grade, 0, null);
            if (a + b == 0) { points[opponent] = 0; continue; }
            float ratio = (winners.Length + opponents.Length) * (b / (a + b));
            points[winner] += ratio / winners.Length;
            points[opponent] = -ratio / opponents.Length;
        }
        for (int i = 0; i < changes.Length; i++)
        {
            if (sides[i] < 0) continue;
            if (teamMode && sides[i] == winner && grades[i] > 10 &&
                !groups.Where(g => g.Key != winner).SelectMany(g => g.Value).Any(g => g > 9)) continue;
            changes[i] = (int)(points[sides[i]] * 1000f);
        }
        return changes;
    }
}
