using Netora.Core;

namespace Netora.Core.Tests;

public class StoreTests
{
    private static readonly NetworkInfo Home = new("wifi:Home", "Home", ConnectionKind.WiFi, false);
    private static readonly NetworkInfo Phone = new("wifi:Phone", "Phone", ConnectionKind.WiFi, true);

    [Fact]
    public void AccumulatesIntoBuckets()
    {
        using var s = new UsageStore(":memory:");
        var t = new DateTimeOffset(2026, 5, 10, 12, 3, 0, TimeSpan.Zero);
        var b = Buckets.Start(t);
        s.Accumulate(new[] { new UsageStore.NetworkDelta(b, Home.Key, new Traffic(100, 10)) }, Array.Empty<UsageStore.AppDelta>());
        s.Accumulate(new[] { new UsageStore.NetworkDelta(b, Home.Key, new Traffic(50, 5)) }, Array.Empty<UsageStore.AppDelta>());
        var day = Periods.Range(PeriodKind.Today, t, TimeZoneInfo.Utc);
        Assert.Equal(new Traffic(150, 15), s.Total(day));
        Assert.Single(s.BucketTotals(day));
    }

    [Fact]
    public void PersistsAcrossReopen()
    {
        var path = Path.Combine(Path.GetTempPath(), $"netora-test-{Guid.NewGuid():N}.db");
        try
        {
            var t = DateTimeOffset.UtcNow;
            using (var s = new UsageStore(path))
            {
                s.UpsertNetwork(Home, t);
                s.Accumulate(new[] { new UsageStore.NetworkDelta(Buckets.Start(t), Home.Key, new Traffic(7, 3)) }, Array.Empty<UsageStore.AppDelta>());
                s.SavePlan(new DataPlan { Name = "P", LimitBytes = 123 });
            }
            using (var s = new UsageStore(path))
            {
                Assert.Equal(10, s.Total(Periods.Range(PeriodKind.AllTime, t, TimeZoneInfo.Utc)).Total);
                Assert.Equal(123, s.Plans().Single().LimitBytes);
                Assert.Equal("Home", s.Networks().Single().Name);
            }
        }
        finally
        {
            foreach (var f in new[] { path, path + "-wal", path + "-shm" }) if (File.Exists(f)) File.Delete(f);
        }
    }

    [Fact]
    public void FiltersByNetwork()
    {
        using var s = new UsageStore(":memory:");
        var t = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        s.Accumulate(new[]
        {
            new UsageStore.NetworkDelta(Buckets.Start(t), Home.Key, new Traffic(100, 0)),
            new UsageStore.NetworkDelta(Buckets.Start(t), Phone.Key, new Traffic(30, 0)),
        }, Array.Empty<UsageStore.AppDelta>());
        var r = Periods.Range(PeriodKind.Today, t, TimeZoneInfo.Utc);
        Assert.Equal(130, s.Total(r).Total);
        Assert.Equal(30, s.Total(r, new[] { Phone.Key }).Total);
        Assert.Equal(130, s.Total(r, new[] { Phone.Key, Home.Key }).Total);
    }

    [Fact]
    public void AppTotalsGroupAndSort()
    {
        using var s = new UsageStore(":memory:");
        var t = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        long b = Buckets.Start(t);
        s.UpsertApp(new AppIdentity("msedge", "Microsoft Edge", null));
        s.Accumulate(Array.Empty<UsageStore.NetworkDelta>(), new[]
        {
            new UsageStore.AppDelta(b, "msedge", Home.Key, new Traffic(500, 50)),
            new UsageStore.AppDelta(b + 900, "msedge", Phone.Key, new Traffic(100, 0)),
            new UsageStore.AppDelta(b, "steam", Home.Key, new Traffic(200, 0)),
        });
        var apps = s.AppTotals(Periods.Range(PeriodKind.Today, t, TimeZoneInfo.Utc));
        Assert.Equal(new[] { "Microsoft Edge", "steam" }, apps.Select(a => a.Name));
        Assert.Equal(650, apps[0].Traffic.Total);
        var onlyPhone = s.AppTotals(Periods.Range(PeriodKind.Today, t, TimeZoneInfo.Utc), new[] { Phone.Key });
        Assert.Equal(100, onlyPhone.Single().Traffic.Total);
    }

    [Fact]
    public void AlertsAreSentOnce()
    {
        using var s = new UsageStore(":memory:");
        var now = DateTimeOffset.UtcNow;
        Assert.True(s.TryMarkSent("plan:x:1:50", now));
        Assert.False(s.TryMarkSent("plan:x:1:50", now));
        Assert.True(s.WasSent("plan:x:1:50"));
    }

    [Fact]
    public void RenameAndDeleteNetwork()
    {
        using var s = new UsageStore(":memory:");
        var t = DateTimeOffset.UtcNow;
        s.UpsertNetwork(Home, t);
        s.UpsertNetwork(Phone, t);
        s.RenameNetwork(Home.Key, "My house");
        Assert.Equal("My house", s.Networks().First(n => n.Key == Home.Key).DisplayName);
        s.Accumulate(new[] { new UsageStore.NetworkDelta(Buckets.Start(t), Phone.Key, new Traffic(5, 5)) },
                     new[] { new UsageStore.AppDelta(Buckets.Start(t), "x", Phone.Key, new Traffic(5, 5)) });
        s.DeleteNetwork(Phone.Key);
        Assert.Single(s.Networks());
        Assert.Equal(0, s.Total(Periods.Range(PeriodKind.AllTime, t, TimeZoneInfo.Utc)).Total);
    }

    [Fact]
    public void PruneAndDeleteAll()
    {
        using var s = new UsageStore(":memory:");
        var now = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        s.Accumulate(new[]
        {
            new UsageStore.NetworkDelta(Buckets.Start(now.AddDays(-100)), Home.Key, new Traffic(1, 1)),
            new UsageStore.NetworkDelta(Buckets.Start(now), Home.Key, new Traffic(2, 2)),
        }, Array.Empty<UsageStore.AppDelta>());
        Assert.Equal(1, s.Prune(now.AddDays(-90)));
        Assert.Equal(4, s.Total(Periods.Range(PeriodKind.AllTime, now, TimeZoneInfo.Utc)).Total);
        s.DeleteAll();
        Assert.Equal(0, s.Total(Periods.Range(PeriodKind.AllTime, now, TimeZoneInfo.Utc)).Total);
        Assert.Null(s.FirstRecord());
    }

    [Fact]
    public void RecorderBuffersUntilFlush()
    {
        using var s = new UsageStore(":memory:");
        var rec = new UsageRecorder(s);
        var t = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        rec.AddNetwork(t, Home.Key, new Traffic(10, 1));
        rec.AddNetwork(t.AddSeconds(5), Home.Key, new Traffic(10, 1));
        rec.AddApp(t, new AppIdentity("chrome", "Google Chrome", null), Home.Key, new Traffic(8, 0));
        var day = Periods.Range(PeriodKind.Today, t, TimeZoneInfo.Utc);
        Assert.Equal(0, s.Total(day).Total);
        Assert.Equal(22, rec.Pending.Total);
        rec.Flush();
        Assert.Equal(22, s.Total(day).Total);
        Assert.Equal(0, rec.Pending.Total);
        Assert.Equal("Google Chrome", s.AppTotals(day).Single().Name);
        rec.Flush(); // nothing pending: no-op
        Assert.Equal(22, s.Total(day).Total);
    }

    [Fact]
    public void RecorderSplitsAcrossBucketBoundary()
    {
        using var s = new UsageStore(":memory:");
        var rec = new UsageRecorder(s);
        var t = new DateTimeOffset(2026, 5, 10, 12, 14, 59, TimeSpan.Zero);
        rec.AddNetwork(t, Home.Key, new Traffic(1, 0));
        rec.AddNetwork(t.AddSeconds(2), Home.Key, new Traffic(1, 0));
        rec.Flush();
        Assert.Equal(2, s.BucketTotals(Periods.Range(PeriodKind.Today, t, TimeZoneInfo.Utc)).Count);
    }

    [Fact]
    public void PlanStatusUsesOnlyScopedNetworks()
    {
        using var s = new UsageStore(":memory:");
        var now = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        s.Accumulate(new[]
        {
            new UsageStore.NetworkDelta(Buckets.Start(now), Home.Key, new Traffic(1_000, 0)),
            new UsageStore.NetworkDelta(Buckets.Start(now), Phone.Key, new Traffic(300, 0)),
        }, Array.Empty<UsageStore.AppDelta>());
        var plan = new DataPlan { LimitBytes = 1_000, NetworkKeys = { Phone.Key } };
        var st = PlanStatus.Compute(plan, s, now, TimeZoneInfo.Utc);
        Assert.Equal(300, st.Used);
        Assert.Equal(300, st.UsedToday);
        Assert.Equal(1_300, PlanStatus.Compute(new DataPlan { LimitBytes = 2_000 }, s, now, TimeZoneInfo.Utc).Used);
    }
}

public class ReportTests
{
    [Fact]
    public void DailyAggregationInKolkata()
    {
        var tz = Zones.Kolkata;
        using var s = new UsageStore(":memory:");
        // 23:50 IST on 9 Dec and 00:10 IST on 10 Dec fall on different local days.
        var late = Zones.At(2026, 12, 9, 23, 50, tz);
        var early = Zones.At(2026, 12, 10, 0, 10, tz);
        s.Accumulate(new[]
        {
            new UsageStore.NetworkDelta(Buckets.Start(late), "n", new Traffic(100, 0)),
            new UsageStore.NetworkDelta(Buckets.Start(early), "n", new Traffic(7, 0)),
        }, Array.Empty<UsageStore.AppDelta>());
        var range = new DateRange(Zones.At(2026, 12, 9, 0, 0, tz), Zones.At(2026, 12, 11, 0, 0, tz));
        var days = Aggregation.ByDay(s.BucketTotals(range), range, tz);
        Assert.Equal(2, days.Count);
        Assert.Equal(100, days[0].Traffic.Received);
        Assert.Equal(7, days[1].Traffic.Received);
    }

    [Fact]
    public void ByDayFillsEmptyDays()
    {
        var tz = TimeZoneInfo.Utc;
        var range = Periods.Range(PeriodKind.Last7Days, new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero), tz);
        var days = Aggregation.ByDay(Array.Empty<(long, Traffic)>(), range, tz);
        Assert.Equal(7, days.Count);
        Assert.All(days, d => Assert.True(d.Traffic.IsZero));
        Assert.Empty(Aggregation.ByDay(Array.Empty<(long, Traffic)>(), Periods.Range(PeriodKind.AllTime, DateTimeOffset.UtcNow, tz), tz));
    }

    [Fact]
    public void HourlyAndHeatmap()
    {
        var tz = TimeZoneInfo.Utc;
        var mon9 = new DateTimeOffset(2026, 12, 7, 9, 30, 0, TimeSpan.Zero); // Monday
        var buckets = new[] { (Buckets.Start(mon9), new Traffic(10, 5)), (Buckets.Start(mon9.AddMinutes(15)), new Traffic(1, 0)) };
        var hours = Aggregation.ByHour(buckets, tz);
        Assert.Equal(16, hours[9].Total);
        var grid = Aggregation.Heatmap(buckets, tz);
        Assert.Equal(16, grid[0, 9]);
    }

    [Fact]
    public void WeeklyReportContents()
    {
        var tz = TimeZoneInfo.Utc;
        using var s = new UsageStore(":memory:");
        var weekStart = new DateOnly(2026, 11, 30); // Monday
        var t = new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);
        s.UpsertNetwork(new NetworkInfo("wifi:Home", "Home", ConnectionKind.WiFi, false), t);
        s.Accumulate(new[]
        {
            new UsageStore.NetworkDelta(Buckets.Start(t), "wifi:Home", new Traffic(2_000, 200)),
            new UsageStore.NetworkDelta(Buckets.Start(t.AddDays(-7)), "wifi:Home", new Traffic(1_000, 100)),
        }, new[] { new UsageStore.AppDelta(Buckets.Start(t), "chrome", "wifi:Home", new Traffic(1_500, 100)) });
        var r = new ReportBuilder(s, tz).Weekly(weekStart);
        Assert.Equal(2_200, r.Total.Total);
        Assert.Equal(1_100, r.PreviousTotal.Total);
        Assert.Equal(100, r.ChangePercent!.Value, 3);
        Assert.Equal(7, r.Days.Count);
        Assert.Equal(new DateOnly(2026, 12, 2), r.BusiestDay!.Day);
        Assert.Equal("chrome", r.Apps.Single().Key);
        Assert.Equal("Home", r.Networks.Single().Name);
        Assert.Null(r.Hours);

        var csv = ReportExporter.Csv(r);
        Assert.Contains("day,2026-12-02,2000,200,2200", csv);
        Assert.Contains("app,chrome,1500,100,1600", csv);
        var json = ReportExporter.Json(r);
        Assert.Contains("\"changePercent\": 100", json);
    }

    [Fact]
    public void CsvEscapesNames()
    {
        var r = new UsageReport("T", default, Traffic.Zero, Traffic.Zero, Array.Empty<DayTotal>(),
            new[] { new AppTotal("a", "Foo, \"Bar\"", new Traffic(1, 2)) }, Array.Empty<NetworkTotal>(), null);
        Assert.Contains("app,\"Foo, \"\"Bar\"\"\",1,2,3", ReportExporter.Csv(r));
    }

    [Fact]
    public void SingleDayReportHasHours()
    {
        using var s = new UsageStore(":memory:");
        var r = new ReportBuilder(s, TimeZoneInfo.Utc).ForPeriod(PeriodKind.Today, DateTimeOffset.UtcNow);
        Assert.NotNull(r.Hours);
        Assert.Null(r.ChangePercent);
    }

    [Fact]
    public void WeeklyReportDueMondayAt8()
    {
        var tz = Zones.Kolkata;
        Assert.Null(ReportScheduler.DueWeekly(Zones.At(2026, 12, 7, 7, 59, tz), tz));
        Assert.Equal(new DateOnly(2026, 11, 30), ReportScheduler.DueWeekly(Zones.At(2026, 12, 7, 8, 0, tz), tz));
        // Missed (PC was off on Monday): still due on Wednesday for the same week.
        Assert.Equal(new DateOnly(2026, 11, 30), ReportScheduler.DueWeekly(Zones.At(2026, 12, 9, 18, 0, tz), tz));
        Assert.Equal("report:weekly:2026-11-30", ReportScheduler.WeeklyKey(new DateOnly(2026, 11, 30)));
    }

    [Fact]
    public void MonthlyReportDue()
    {
        var tz = TimeZoneInfo.Utc;
        Assert.Null(ReportScheduler.DueMonthly(new DateTimeOffset(2026, 12, 1, 7, 0, 0, TimeSpan.Zero), tz));
        Assert.Equal((2026, 11), ReportScheduler.DueMonthly(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero), tz));
        Assert.Equal((2025, 12), ReportScheduler.DueMonthly(new DateTimeOffset(2026, 1, 20, 8, 0, 0, TimeSpan.Zero), tz));
    }

    [Fact]
    public void DemoDataSeeds()
    {
        using var s = new UsageStore(":memory:");
        var now = DateTimeOffset.UtcNow;
        DemoData.Seed(s, now, TimeZoneInfo.Utc, days: 10);
        Assert.True(s.Total(Periods.Range(PeriodKind.Last7Days, now, TimeZoneInfo.Utc)).Total > 0);
        Assert.Equal(2, s.Plans().Count);
        Assert.Equal(3, s.Networks().Count);
        Assert.True(s.AppTotals(Periods.Range(PeriodKind.Last7Days, now, TimeZoneInfo.Utc)).Count >= 8);
    }
}
