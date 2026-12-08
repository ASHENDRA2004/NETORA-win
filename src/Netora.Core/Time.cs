namespace Netora.Core;

/// <summary>A half-open interval of instants [Start, End).</summary>
public readonly record struct DateRange(DateTimeOffset Start, DateTimeOffset End)
{
    public long StartUnix => Start.ToUnixTimeSeconds();
    public long EndUnix => End.ToUnixTimeSeconds();
    public TimeSpan Length => End - Start;
    public bool Contains(DateTimeOffset t) => t >= Start && t < End;
}

/// <summary>Usage is stored in 15-minute buckets keyed by their UTC start (Unix seconds). Every real-world
/// UTC offset is a multiple of 15 minutes, so local day and hour boundaries always fall on bucket edges.</summary>
public static class Buckets
{
    public const int Seconds = 900;
    public static long Start(DateTimeOffset t) => Floor(t.ToUnixTimeSeconds());
    public static long Floor(long unix) => unix - (((unix % Seconds) + Seconds) % Seconds);
    public static DateTimeOffset ToInstant(long bucket) => DateTimeOffset.FromUnixTimeSeconds(bucket);
}

public enum PeriodKind { Today, Yesterday, Last7Days, ThisWeek, LastWeek, Last30Days, ThisMonth, LastMonth, ThisYear, AllTime }

public static class Periods
{
    public static string Title(PeriodKind kind) => kind switch
    {
        PeriodKind.Today => "Today",
        PeriodKind.Yesterday => "Yesterday",
        PeriodKind.Last7Days => "Last 7 days",
        PeriodKind.ThisWeek => "This week",
        PeriodKind.LastWeek => "Last week",
        PeriodKind.Last30Days => "Last 30 days",
        PeriodKind.ThisMonth => "This month",
        PeriodKind.LastMonth => "Last month",
        PeriodKind.ThisYear => "This year",
        PeriodKind.AllTime => "All time",
        _ => kind.ToString()
    };

    /// <summary>Converts a local wall-clock time in <paramref name="tz"/> to an instant. Times inside a DST gap
    /// are moved forward past the gap.</summary>
    public static DateTimeOffset ToInstant(DateTime local, TimeZoneInfo tz)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        int guard = 0;
        while (tz.IsInvalidTime(local) && guard++ < 8) local = local.AddMinutes(30);
        return new DateTimeOffset(local, tz.GetUtcOffset(local));
    }

    public static DateTime LocalNow(DateTimeOffset now, TimeZoneInfo tz) => TimeZoneInfo.ConvertTime(now, tz).DateTime;

    public static DateOnly LocalDate(DateTimeOffset t, TimeZoneInfo tz) => DateOnly.FromDateTime(LocalNow(t, tz));

    public static DateTime StartOfWeek(DateTime localDate, DayOfWeek firstDay)
    {
        int diff = ((int)localDate.DayOfWeek - (int)firstDay + 7) % 7;
        return localDate.Date.AddDays(-diff);
    }

    public static DateRange Day(DateOnly day, TimeZoneInfo tz)
    {
        var start = day.ToDateTime(TimeOnly.MinValue);
        return new DateRange(ToInstant(start, tz), ToInstant(start.AddDays(1), tz));
    }

    public static DateRange Range(PeriodKind kind, DateTimeOffset now, TimeZoneInfo tz, DayOfWeek firstDay = DayOfWeek.Monday)
    {
        var today = LocalNow(now, tz).Date;
        DateTime start, end;
        switch (kind)
        {
            case PeriodKind.Today: start = today; end = today.AddDays(1); break;
            case PeriodKind.Yesterday: start = today.AddDays(-1); end = today; break;
            case PeriodKind.Last7Days: start = today.AddDays(-6); end = today.AddDays(1); break;
            case PeriodKind.ThisWeek: start = StartOfWeek(today, firstDay); end = start.AddDays(7); break;
            case PeriodKind.LastWeek: end = StartOfWeek(today, firstDay); start = end.AddDays(-7); break;
            case PeriodKind.Last30Days: start = today.AddDays(-29); end = today.AddDays(1); break;
            case PeriodKind.ThisMonth: start = new DateTime(today.Year, today.Month, 1); end = start.AddMonths(1); break;
            case PeriodKind.LastMonth: end = new DateTime(today.Year, today.Month, 1); start = end.AddMonths(-1); break;
            case PeriodKind.ThisYear: start = new DateTime(today.Year, 1, 1); end = start.AddYears(1); break;
            case PeriodKind.AllTime:
                return new DateRange(DateTimeOffset.FromUnixTimeSeconds(0), ToInstant(today.AddDays(1), tz));
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
        return new DateRange(ToInstant(start, tz), ToInstant(end, tz));
    }

    /// <summary>The range of equal length immediately before <paramref name="kind"/>'s range, for comparisons.</summary>
    public static DateRange Previous(PeriodKind kind, DateTimeOffset now, TimeZoneInfo tz, DayOfWeek firstDay = DayOfWeek.Monday)
    {
        var r = Range(kind, now, tz, firstDay);
        var startLocal = TimeZoneInfo.ConvertTime(r.Start, tz).DateTime;
        var endLocal = TimeZoneInfo.ConvertTime(r.End, tz).DateTime;
        switch (kind)
        {
            case PeriodKind.ThisMonth:
            case PeriodKind.LastMonth:
                return new DateRange(ToInstant(startLocal.AddMonths(-1), tz), r.Start);
            case PeriodKind.ThisYear:
                return new DateRange(ToInstant(startLocal.AddYears(-1), tz), r.Start);
            case PeriodKind.AllTime:
                return new DateRange(r.Start, r.Start);
            default:
                int days = (int)Math.Round((endLocal.Date - startLocal.Date).TotalDays);
                return new DateRange(ToInstant(startLocal.AddDays(-days), tz), r.Start);
        }
    }
}
