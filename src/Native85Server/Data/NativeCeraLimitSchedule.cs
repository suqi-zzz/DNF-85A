namespace Native85Server.Data;

internal readonly record struct NativeCeraLimitPeriod(long ActivityBeginUtc, long WindowBeginUtc,
    int IntervalDays, int ResetHour)
{
    internal bool Recurring => IntervalDays > 0;
}

/// <summary>Stable calendar periods for the local checkout counter.</summary>
internal static class NativeCeraLimitSchedule
{
    internal static bool TryResolve(NativeCeraBuyLimit rule, long now, int? resetHour,
        out NativeCeraLimitPeriod period)
    {
        period = default;
        if (rule.IntervalDays < 0 || rule.Limit < 0 || resetHour is < 0 or > 23) return false;
        long begin = ToUtc(rule.Begin), end = ToUtc(rule.End);
        if (end < begin || now < begin || now > end) return false;
        if (rule.IntervalDays == 0)
        {
            period = new(begin, begin, 0, -1);
            return true;
        }
        if (resetHour == null) return false; // explicit deployment policy is required

        // UTC+8 has no daylight-saving offset. Calculate with integral seconds
        // instead of host-local DateTime or a loop dependent on event age.
        // The first period begins at the actual activity start, and its end is
        // the begin calendar date + N days at the configured reset hour.
        long days = checked((long)rule.IntervalDays * 86400);
        long midnight = checked(begin - rule.Begin.TimeOfDay.Ticks / TimeSpan.TicksPerSecond);
        long firstReset = checked(midnight + days + (long)resetHour.Value * 3600);
        long windowBegin = now < firstReset ? begin : checked(firstReset + (now - firstReset) / days * days);
        period = new(begin, windowBegin, rule.IntervalDays, resetHour.Value);
        return true;
    }

    internal static long ToUtc(DateTime value) =>
        new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Unspecified), TimeSpan.FromHours(8)).ToUnixTimeSeconds();
}
