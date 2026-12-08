namespace Netora.Core;

public static class Aggregation
{
    /// <summary>Groups buckets into local calendar days, including days with no traffic, over [range).</summary>
    public static IReadOnlyList<DayTotal> ByDay(IEnumerable<(long Bucket, Traffic Traffic)> buckets, DateRange range, TimeZoneInfo tz)
    {
        var map = new Dictionary<DateOnly, Traffic>();
        foreach (var (b, t) in buckets)
        {
            var day = Periods.LocalDate(Buckets.ToInstant(b), tz);
            map[day] = map.GetValueOrDefault(day) + t;
        }
        var result = new List<DayTotal>();
        var first = Periods.LocalDate(range.Start, tz);
        var last = Periods.LocalDate(range.End.AddSeconds(-1), tz);
        if (range.Start.ToUnixTimeSeconds() == 0) // "all time": start at the first recorded day
        {
            if (map.Count == 0) return result;
            first = map.Keys.Min();
        }
        for (var d = first; d <= last; d = d.AddDays(1))
            result.Add(new DayTotal(d, map.GetValueOrDefault(d)));
        return result;
    }

    /// <summary>24 local hours for one day (a DST day still yields 24 slots; the repeated hour is merged).</summary>
    public static Traffic[] ByHour(IEnumerable<(long Bucket, Traffic Traffic)> buckets, TimeZoneInfo tz)
    {
        var hours = new Traffic[24];
        foreach (var (b, t) in buckets)
        {
            int h = Periods.LocalNow(Buckets.ToInstant(b), tz).Hour;
            hours[h] += t;
        }
        return hours;
    }

    /// <summary>7×24 grid of average-free totals: [day-of-week index starting at <paramref name="firstDay"/>, hour].</summary>
    public static long[,] Heatmap(IEnumerable<(long Bucket, Traffic Traffic)> buckets, TimeZoneInfo tz, DayOfWeek firstDay = DayOfWeek.Monday)
    {
        var grid = new long[7, 24];
        foreach (var (b, t) in buckets)
        {
            var local = Periods.LocalNow(Buckets.ToInstant(b), tz);
            int row = ((int)local.DayOfWeek - (int)firstDay + 7) % 7;
            grid[row, local.Hour] += t.Total;
        }
        return grid;
    }

    /// <summary>Per-month totals for the months touched by the buckets.</summary>
    public static IReadOnlyList<(int Year, int Month, Traffic Traffic)> ByMonth(IEnumerable<(long Bucket, Traffic Traffic)> buckets, TimeZoneInfo tz)
    {
        var map = new SortedDictionary<(int, int), Traffic>();
        foreach (var (b, t) in buckets)
        {
            var local = Periods.LocalNow(Buckets.ToInstant(b), tz);
            var k = (local.Year, local.Month);
            map[k] = map.GetValueOrDefault(k) + t;
        }
        return map.Select(p => (p.Key.Item1, p.Key.Item2, p.Value)).ToList();
    }
}
