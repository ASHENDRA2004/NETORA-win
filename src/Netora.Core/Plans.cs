namespace Netora.Core;

public sealed class DataPlan
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "Monthly plan";
    public long LimitBytes { get; set; } = 50_000_000_000;
    /// <summary>Day of month the allowance resets (1–31; clamped to the month's last day).</summary>
    public int ResetDay { get; set; } = 1;
    public int WarningPercent { get; set; } = 75;
    public int CriticalPercent { get; set; } = 90;
    /// <summary>Networks this plan counts. Empty means every network.</summary>
    public List<string> NetworkKeys { get; set; } = new();
    public long? DailyLimitBytes { get; set; }
    public bool Enabled { get; set; } = true;
}

public static class BillingCycle
{
    private static DateTime ResetDate(int year, int month, int day) =>
        new(year, month, Math.Clamp(day, 1, DateTime.DaysInMonth(year, month)));

    /// <summary>The billing cycle containing <paramref name="now"/>; it starts at local midnight on the reset day.</summary>
    public static DateRange Current(int resetDay, DateTimeOffset now, TimeZoneInfo tz)
    {
        var local = Periods.LocalNow(now, tz);
        var start = ResetDate(local.Year, local.Month, resetDay);
        if (local < start)
        {
            var prev = new DateTime(local.Year, local.Month, 1).AddMonths(-1);
            start = ResetDate(prev.Year, prev.Month, resetDay);
        }
        var next = new DateTime(start.Year, start.Month, 1).AddMonths(1);
        var end = ResetDate(next.Year, next.Month, resetDay);
        return new DateRange(Periods.ToInstant(start, tz), Periods.ToInstant(end, tz));
    }
}

public sealed class PlanStatus
{
    public DataPlan Plan { get; }
    public DateRange Cycle { get; }
    public long Used { get; }
    public long UsedToday { get; }
    public DateTimeOffset Now { get; }

    public PlanStatus(DataPlan plan, DateRange cycle, long used, long usedToday, DateTimeOffset now)
    {
        Plan = plan; Cycle = cycle; Used = used; UsedToday = usedToday; Now = now;
    }

    public long Remaining => Math.Max(0, Plan.LimitBytes - Used);
    public double Percent => Plan.LimitBytes > 0 ? Used * 100.0 / Plan.LimitBytes : 0;
    public bool IsExceeded => Plan.LimitBytes > 0 && Used >= Plan.LimitBytes;
    public double DaysTotal => Cycle.Length.TotalDays;
    public double DaysElapsed => Math.Clamp((Now - Cycle.Start).TotalDays, 0, DaysTotal);
    public double DaysLeft => Math.Max(0, (Cycle.End - Now).TotalDays);
    public int WholeDaysLeft => (int)Math.Ceiling(DaysLeft);

    /// <summary>What can be used per remaining day (including today) to finish exactly at the limit.</summary>
    public long RecommendedPerDay => WholeDaysLeft > 0 ? Remaining / WholeDaysLeft : 0;

    /// <summary>Average per elapsed day. The first day counts as a full day so a busy first hour does not explode.</summary>
    public long AveragePerDay => (long)(Used / Math.Max(1.0, DaysElapsed));

    /// <summary>Estimate: total at cycle end if the average continues.</summary>
    public long ProjectedTotal => (long)(AveragePerDay * DaysTotal);

    /// <summary>Estimate: when the allowance runs out at the current average, if that happens before the cycle ends.</summary>
    public DateTimeOffset? EstimatedExhaustion
    {
        get
        {
            if (IsExceeded) return Now;
            if (AveragePerDay <= 0) return null;
            var t = Now + TimeSpan.FromDays(Remaining / (double)AveragePerDay);
            return t < Cycle.End ? t : null;
        }
    }

    public bool DailyLimitExceeded => Plan.DailyLimitBytes is > 0 && UsedToday >= Plan.DailyLimitBytes;

    public static PlanStatus Compute(DataPlan plan, UsageStore store, DateTimeOffset now, TimeZoneInfo tz, Traffic pending = default)
    {
        var cycle = BillingCycle.Current(plan.ResetDay, now, tz);
        var nets = plan.NetworkKeys.Count == 0 ? null : plan.NetworkKeys;
        long used = store.Total(cycle, nets).Total + pending.Total;
        long today = store.Total(Periods.Range(PeriodKind.Today, now, tz), nets).Total + pending.Total;
        return new PlanStatus(plan, cycle, used, today, now);
    }
}
