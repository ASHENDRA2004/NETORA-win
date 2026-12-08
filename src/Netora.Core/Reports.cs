using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Netora.Core;

public sealed record UsageReport(
    string Title,
    DateRange Range,
    Traffic Total,
    Traffic PreviousTotal,
    IReadOnlyList<DayTotal> Days,
    IReadOnlyList<AppTotal> Apps,
    IReadOnlyList<NetworkTotal> Networks,
    Traffic[]? Hours)
{
    /// <summary>Change against the previous period of the same length, or null when there is nothing to compare.</summary>
    public double? ChangePercent => PreviousTotal.Total > 0 ? (Total.Total - PreviousTotal.Total) * 100.0 / PreviousTotal.Total : null;
    public DayTotal? BusiestDay => Days.Where(d => d.Traffic.Total > 0).OrderByDescending(d => d.Traffic.Total).FirstOrDefault();
    public long AveragePerDay => Days.Count == 0 ? 0 : Total.Total / Days.Count;
}

public sealed class ReportBuilder
{
    private readonly UsageStore _store;
    private readonly TimeZoneInfo _tz;

    public ReportBuilder(UsageStore store, TimeZoneInfo tz) { _store = store; _tz = tz; }

    public UsageReport Build(string title, DateRange range, DateRange previous)
    {
        var buckets = _store.BucketTotals(range);
        var total = buckets.Aggregate(Traffic.Zero, (a, b) => a + b.Traffic);
        var days = Aggregation.ByDay(buckets, range, _tz);
        var hours = days.Count == 1 ? Aggregation.ByHour(buckets, _tz) : null;
        return new UsageReport(title, range, total, _store.Total(previous), days, _store.AppTotals(range), _store.NetworkTotals(range), hours);
    }

    public UsageReport ForPeriod(PeriodKind kind, DateTimeOffset now, DayOfWeek firstDay = DayOfWeek.Monday) =>
        Build(Periods.Title(kind), Periods.Range(kind, now, _tz, firstDay), Periods.Previous(kind, now, _tz, firstDay));

    /// <summary>Weekly report for the 7 days starting at local midnight of <paramref name="weekStart"/>.</summary>
    public UsageReport Weekly(DateOnly weekStart)
    {
        var start = weekStart.ToDateTime(TimeOnly.MinValue);
        var range = new DateRange(Periods.ToInstant(start, _tz), Periods.ToInstant(start.AddDays(7), _tz));
        var prev = new DateRange(Periods.ToInstant(start.AddDays(-7), _tz), range.Start);
        return Build($"Week of {weekStart.ToString("d MMM yyyy", CultureInfo.CurrentCulture)}", range, prev);
    }

    public UsageReport Monthly(int year, int month)
    {
        var start = new DateTime(year, month, 1);
        var range = new DateRange(Periods.ToInstant(start, _tz), Periods.ToInstant(start.AddMonths(1), _tz));
        var prev = new DateRange(Periods.ToInstant(start.AddMonths(-1), _tz), range.Start);
        return Build(start.ToString("MMMM yyyy", CultureInfo.CurrentCulture), range, prev);
    }

    public UsageReport Custom(DateOnly from, DateOnly toInclusive)
    {
        if (toInclusive < from) (from, toInclusive) = (toInclusive, from);
        var start = from.ToDateTime(TimeOnly.MinValue);
        var end = toInclusive.ToDateTime(TimeOnly.MinValue).AddDays(1);
        var range = new DateRange(Periods.ToInstant(start, _tz), Periods.ToInstant(end, _tz));
        var prev = new DateRange(Periods.ToInstant(start - (end - start), _tz), range.Start);
        return Build($"{from:d MMM yyyy} – {toInclusive:d MMM yyyy}", range, prev);
    }
}

public static class ReportScheduler
{
    /// <summary>If the weekly report for the previous week is due (on or after <paramref name="day"/> at
    /// <paramref name="hour"/>:00 local time), returns that week's first day. Missed reports are produced late,
    /// never skipped; the caller dedupes with <see cref="WeeklyKey"/>.</summary>
    public static DateOnly? DueWeekly(DateTimeOffset now, TimeZoneInfo tz, DayOfWeek day = DayOfWeek.Monday, int hour = 8,
                                       DayOfWeek firstDayOfWeek = DayOfWeek.Monday)
    {
        var local = Periods.LocalNow(now, tz);
        var thisWeek = Periods.StartOfWeek(local.Date, firstDayOfWeek);
        int offset = ((int)day - (int)firstDayOfWeek + 7) % 7;
        var dueAt = thisWeek.AddDays(offset).AddHours(hour);
        if (local < dueAt) return null;
        return DateOnly.FromDateTime(thisWeek.AddDays(-7));
    }

    public static string WeeklyKey(DateOnly weekStart) => $"report:weekly:{weekStart:yyyy-MM-dd}";

    /// <summary>The monthly report for the previous month is due from the 1st at <paramref name="hour"/>:00.</summary>
    public static (int Year, int Month)? DueMonthly(DateTimeOffset now, TimeZoneInfo tz, int hour = 8)
    {
        var local = Periods.LocalNow(now, tz);
        if (local < new DateTime(local.Year, local.Month, 1).AddHours(hour)) return null;
        var prev = new DateTime(local.Year, local.Month, 1).AddMonths(-1);
        return (prev.Year, prev.Month);
    }

    public static string MonthlyKey(int year, int month) => $"report:monthly:{year:0000}-{month:00}";
}

public static class ReportExporter
{
    private static string Esc(string s) => s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public static string Csv(UsageReport r)
    {
        var sb = new StringBuilder();
        sb.AppendLine("section,name,downloaded_bytes,uploaded_bytes,total_bytes");
        foreach (var d in r.Days)
            sb.AppendLine($"day,{d.Day:yyyy-MM-dd},{d.Traffic.Received},{d.Traffic.Sent},{d.Traffic.Total}");
        foreach (var a in r.Apps)
            sb.AppendLine($"app,{Esc(a.Name)},{a.Traffic.Received},{a.Traffic.Sent},{a.Traffic.Total}");
        foreach (var n in r.Networks)
            sb.AppendLine($"network,{Esc(n.Name)},{n.Traffic.Received},{n.Traffic.Sent},{n.Traffic.Total}");
        sb.AppendLine($"total,{Esc(r.Title)},{r.Total.Received},{r.Total.Sent},{r.Total.Total}");
        return sb.ToString();
    }

    public static string Json(UsageReport r)
    {
        var doc = new
        {
            title = r.Title,
            start = r.Range.Start.ToString("o"),
            end = r.Range.End.ToString("o"),
            total = new { downloaded = r.Total.Received, uploaded = r.Total.Sent, total = r.Total.Total },
            previousTotal = r.PreviousTotal.Total,
            changePercent = r.ChangePercent,
            averagePerDay = r.AveragePerDay,
            days = r.Days.Select(d => new { date = d.Day.ToString("yyyy-MM-dd"), downloaded = d.Traffic.Received, uploaded = d.Traffic.Sent }),
            apps = r.Apps.Select(a => new { key = a.Key, name = a.Name, downloaded = a.Traffic.Received, uploaded = a.Traffic.Sent }),
            networks = r.Networks.Select(n => new { key = n.Key, name = n.Name, kind = n.Kind.ToString(), downloaded = n.Traffic.Received, uploaded = n.Traffic.Sent })
        };
        return JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Full history, one row per local day and network.</summary>
    public static string HistoryCsv(UsageStore store, TimeZoneInfo tz)
    {
        var sb = new StringBuilder("date,network,downloaded_bytes,uploaded_bytes\n");
        var names = store.Networks().ToDictionary(n => n.Key, n => n.DisplayName);
        var range = new DateRange(DateTimeOffset.FromUnixTimeSeconds(0), DateTimeOffset.UtcNow.AddDays(1));
        foreach (var net in names.Keys)
        {
            var days = Aggregation.ByDay(store.BucketTotals(range, new[] { net }), range, tz).Where(d => !d.Traffic.IsZero);
            foreach (var d in days)
                sb.Append($"{d.Day:yyyy-MM-dd},{Esc(names[net])},{d.Traffic.Received},{d.Traffic.Sent}\n");
        }
        return sb.ToString();
    }
}
