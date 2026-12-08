namespace Netora.Core;

public enum AlertKind { PlanThreshold, PlanExceeded, DailyLimit, UnusualUsage, BackgroundDownload, ReportReady, CycleReset }

public sealed record Alert(string Key, AlertKind Kind, string Title, string Message);

/// <summary>Decides which notifications to send. Every alert has a dedupe key; <c>tryMark</c> must return true only the
/// first time a key is seen (see <see cref="UsageStore.TryMarkSent"/>), so each alert is delivered once.</summary>
public static class AlertEngine
{
    public static readonly int[] StandardThresholds = { 50, 75, 90, 100 };

    public static IReadOnlyList<int> Thresholds(DataPlan plan) =>
        StandardThresholds.Concat(new[] { plan.WarningPercent, plan.CriticalPercent })
            .Where(t => t is > 0 and <= 100).Distinct().OrderBy(t => t).ToList();

    public static string ThresholdKey(PlanStatus s, int threshold) =>
        $"plan:{s.Plan.Id:N}:{s.Cycle.StartUnix}:{threshold}";

    /// <summary>Plan threshold alerts. When several thresholds are crossed at once only the highest is shown;
    /// the lower ones are marked as sent so they never appear later.</summary>
    public static IEnumerable<Alert> ForPlan(PlanStatus s, UnitStyle units, Func<string, bool> tryMark)
    {
        if (!s.Plan.Enabled || s.Plan.LimitBytes <= 0) yield break;
        int? highestNew = null;
        foreach (var t in Thresholds(s.Plan))
        {
            if (s.Percent < t) break;
            if (tryMark(ThresholdKey(s, t))) highestNew = t;
        }
        if (highestNew is int h)
        {
            string used = ByteFormatter.Format(s.Used, units);
            string limit = ByteFormatter.Format(s.Plan.LimitBytes, units);
            if (h >= 100)
                yield return new Alert(ThresholdKey(s, h), AlertKind.PlanExceeded, $"{s.Plan.Name}: allowance used up",
                    $"You have used {used} of {limit}. Further usage may be charged or slowed.");
            else
                yield return new Alert(ThresholdKey(s, h), AlertKind.PlanThreshold, $"{s.Plan.Name}: {h}% used",
                    $"{used} of {limit} used · {ByteFormatter.Format(s.Remaining, units)} left for {s.WholeDaysLeft} day(s).");
        }
    }

    public static Alert? DailyLimit(PlanStatus s, DateOnly today, UnitStyle units, Func<string, bool> tryMark)
    {
        if (!s.Plan.Enabled || !s.DailyLimitExceeded) return null;
        string key = $"daily:{s.Plan.Id:N}:{today:yyyy-MM-dd}";
        if (!tryMark(key)) return null;
        return new Alert(key, AlertKind.DailyLimit, $"{s.Plan.Name}: daily limit reached",
            $"Today you used {ByteFormatter.Format(s.UsedToday, units)} (limit {ByteFormatter.Format(s.Plan.DailyLimitBytes ?? 0, units)}).");
    }

    /// <summary>Today is unusual when it exceeds 3× the average of the previous 7 days and at least 1 GB.</summary>
    public static Alert? UnusualUsage(long today, IReadOnlyList<long> previous7Days, DateOnly date, UnitStyle units, Func<string, bool> tryMark,
                                      double factor = 3.0, long minimumBytes = 1_000_000_000)
    {
        var history = previous7Days.Where(v => v > 0).ToList();
        if (history.Count < 3 || today < minimumBytes) return null;
        double avg = history.Average();
        if (today < avg * factor) return null;
        string key = $"unusual:{date:yyyy-MM-dd}";
        if (!tryMark(key)) return null;
        return new Alert(key, AlertKind.UnusualUsage, "Unusually high usage today",
            $"{ByteFormatter.Format(today, units)} so far, about {today / avg:0.#}× your recent daily average.");
    }

    public static Alert? BackgroundDownload(string appKey, string appName, DateTimeOffset now, TimeZoneInfo tz, Func<string, bool> tryMark)
    {
        var local = Periods.LocalNow(now, tz);
        string key = $"bg:{appKey}:{local:yyyy-MM-dd-HH}";
        if (!tryMark(key)) return null;
        return new Alert(key, AlertKind.BackgroundDownload, $"{appName} is downloading in the background",
            "It downloaded more than 100 MB in the last minute while you were using another app.");
    }
}
