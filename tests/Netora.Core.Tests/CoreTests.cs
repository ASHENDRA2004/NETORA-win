using System.Globalization;
using Netora.Core;

namespace Netora.Core.Tests;

// All fixtures here are synthetic: counters, timestamps and traffic are made up to exercise the logic.

internal static class Zones
{
    public static TimeZoneInfo Kolkata => TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
    public static TimeZoneInfo NewYork => TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    public static TimeZoneInfo London => TimeZoneInfo.FindSystemTimeZoneById("Europe/London");
    public static DateTimeOffset At(int y, int mo, int d, int h, int mi, TimeZoneInfo tz) => Periods.ToInstant(new DateTime(y, mo, d, h, mi, 0), tz);
}

public class ByteFormatterTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(999, "999 B")]
    [InlineData(1000, "1.00 KB")]
    [InlineData(1_500_000, "1.50 MB")]
    [InlineData(25_300_000, "25.3 MB")]
    [InlineData(999_600, "1.00 MB")]
    [InlineData(4_820_000_000, "4.82 GB")]
    [InlineData(123_000_000_000, "123 GB")]
    public void FormatsDecimal(long bytes, string expected) => Assert.Equal(expected, ByteFormatter.Format(bytes, UnitStyle.Decimal, Inv));

    [Fact]
    public void FormatsBinary()
    {
        Assert.Equal("1.00 KiB", ByteFormatter.Format(1024, UnitStyle.Binary, Inv));
        Assert.Equal("1.00 GiB", ByteFormatter.Format(1L << 30, UnitStyle.Binary, Inv));
    }

    [Fact]
    public void FormatsRate() => Assert.Equal("2.40 MB/s", ByteFormatter.Rate(2_400_000, UnitStyle.Decimal, Inv));

    [Fact]
    public void NegativeRateClampsToZero() => Assert.Equal("0 B/s", ByteFormatter.Rate(-5, UnitStyle.Decimal, Inv));

    [Theory]
    [InlineData("5 GB", 5_000_000_000)]
    [InlineData("500MB", 500_000_000)]
    [InlineData("1.5 GiB", 1_610_612_736)]
    [InlineData("750 kb", 750_000)]
    [InlineData("20", 20_000_000_000)]
    [InlineData("2,5 GB", 2_500_000_000)]
    [InlineData("100 B", 100)]
    public void Parses(string text, long expected)
    {
        Assert.True(ByteFormatter.TryParse(text, out var v));
        Assert.Equal(expected, v);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("5 XB")]
    [InlineData("-3 GB")]
    public void RejectsGarbage(string text) => Assert.False(ByteFormatter.TryParse(text, out _));
}

public class CounterTests
{
    private static InterfaceSample S(string id, long rx, long tx, InterfaceRole role = InterfaceRole.Physical) => new(id, id, id, role, rx, tx);

    [Fact]
    public void DeltaOfIncreasingCounter() => Assert.Equal(500, CounterMath.Delta(1000, 1500));

    [Fact]
    public void CounterResetCountsBytesSinceReset() => Assert.Equal(200, CounterMath.Delta(1_000_000, 200));

    [Fact]
    public void FirstSampleIsBaselineOnly()
    {
        var acc = new InterfaceAccountant();
        var r = acc.Account(new[] { S("wifi", 9_000_000_000, 1_000_000_000) }, 1);
        Assert.Equal(Traffic.Zero, r.Physical);
    }

    [Fact]
    public void SumsPhysicalAndSeparatesTunnel()
    {
        var acc = new InterfaceAccountant();
        acc.Account(new[] { S("wifi", 1000, 100), S("eth", 0, 0), S("vpn", 50, 5, InterfaceRole.Tunnel) }, 1);
        var r = acc.Account(new[] { S("wifi", 3000, 300), S("eth", 500, 50), S("vpn", 1050, 105, InterfaceRole.Tunnel) }, 1);
        Assert.Equal(new Traffic(2500, 250), r.Physical);
        Assert.Equal(new Traffic(1000, 100), r.Tunnel);
    }

    [Fact]
    public void IgnoredInterfacesNeverCount()
    {
        var acc = new InterfaceAccountant();
        acc.Account(new[] { S("lo", 0, 0, InterfaceRole.Ignored) }, 1);
        var r = acc.Account(new[] { S("lo", 1_000_000, 1_000_000, InterfaceRole.Ignored) }, 1);
        Assert.Equal(Traffic.Zero, r.Physical);
        Assert.Equal(0, acc.TrackedInterfaces);
    }

    [Fact]
    public void ImplausibleJumpIsDropped()
    {
        var acc = new InterfaceAccountant { MaxBytesPerSecond = 1_000_000 };
        acc.Account(new[] { S("wifi", 0, 0) }, 1);
        var r = acc.Account(new[] { S("wifi", 50_000_000, 0) }, 1);
        Assert.Equal(Traffic.Zero, r.Physical);
        var next = acc.Account(new[] { S("wifi", 50_000_500, 0) }, 1); // re-baselined at the glitch
        Assert.Equal(500, next.Physical.Received);
    }

    [Fact]
    public void RecreatedInterfaceStartsFromNewBaseline()
    {
        var acc = new InterfaceAccountant();
        acc.Account(new[] { S("usb", 1000, 0) }, 1);
        acc.Account(Array.Empty<InterfaceSample>(), 1); // unplugged
        var r = acc.Account(new[] { S("usb", 80_000, 0) }, 1); // plugged back in with different counters
        Assert.Equal(Traffic.Zero, r.Physical);
    }

    [Fact]
    public void AdapterResetMidSession()
    {
        var acc = new InterfaceAccountant();
        acc.Account(new[] { S("wifi", 5_000_000, 0) }, 1);
        var r = acc.Account(new[] { S("wifi", 300, 0) }, 1);
        Assert.Equal(300, r.Physical.Received);
    }

    [Theory]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 6E AX211 160MHz", false, false, InterfaceRole.Physical)]
    [InlineData("Ethernet", "Realtek PCIe GbE Family Controller", false, false, InterfaceRole.Physical)]
    [InlineData("Loopback Pseudo-Interface 1", "Software Loopback Interface 1", true, false, InterfaceRole.Ignored)]
    [InlineData("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", false, false, InterfaceRole.Ignored)]
    [InlineData("Teredo", "Teredo Tunneling Pseudo-Interface", false, true, InterfaceRole.Ignored)]
    [InlineData("wg0", "WireGuard Tunnel", false, false, InterfaceRole.Tunnel)]
    [InlineData("Tailscale", "Tailscale Tunnel", false, false, InterfaceRole.Tunnel)]
    [InlineData("Work VPN", "WAN Miniport (IKEv2)", false, true, InterfaceRole.Ignored)]
    [InlineData("Office VPN", "Office", false, true, InterfaceRole.Tunnel)]
    [InlineData("Cellular", "Qualcomm Snapdragon X55 5G", false, false, InterfaceRole.Physical)]
    [InlineData("Ethernet 3", "Microsoft Hyper-V Network Adapter #3", false, false, InterfaceRole.Physical)]
    [InlineData("Ethernet 3-WFP Native MAC Layer LightWeight Filter-0000", "Microsoft Hyper-V Network Adapter #3-WFP Native MAC Layer LightWeight Filter-0000", false, false, InterfaceRole.Ignored)]
    [InlineData("Ethernet 3-QoS Packet Scheduler-0000", "Microsoft Hyper-V Network Adapter #3-QoS Packet Scheduler-0000", false, false, InterfaceRole.Ignored)]
    [InlineData("Wi-Fi-Npcap Packet Driver (NPCAP)-0000", "Intel(R) Wi-Fi 6 AX201 160MHz-Npcap Packet Driver (NPCAP)-0000", false, false, InterfaceRole.Ignored)]
    [InlineData("Wi-Fi-Virtual WiFi Filter Driver-0000", "Intel(R) Wi-Fi 6 AX201 160MHz-Virtual WiFi Filter Driver-0000", false, false, InterfaceRole.Ignored)]
    public void ClassifiesAdapters(string name, string desc, bool loopback, bool tunnel, InterfaceRole expected) =>
        Assert.Equal(expected, InterfaceClassifier.Classify(name, desc, loopback, tunnel));

    [Theory]
    // Azure accelerated networking / SR-IOV VF: no IP bound, traffic is also counted on the synthetic adapter.
    [InlineData("Ethernet 4", "Mellanox ConnectX-5 Ex Virtual Adapter", false, false, InterfaceRole.Ignored)]
    // Physical NIC under a Hyper-V external switch: no IP bound; the host's traffic is on vEthernet.
    [InlineData("Ethernet", "Intel(R) Ethernet Connection I219-V", false, false, InterfaceRole.Ignored)]
    [InlineData("vEthernet (External)", "Hyper-V Virtual Ethernet Adapter #2", true, true, InterfaceRole.Physical)]
    [InlineData("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", true, true, InterfaceRole.Ignored)]
    [InlineData("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter #3", true, false, InterfaceRole.Ignored)]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 6 AX201 160MHz", true, true, InterfaceRole.Physical)]
    public void ClassifiesBoundAdapters(string name, string desc, bool hasIp, bool hasGateway, InterfaceRole expected) =>
        Assert.Equal(expected, InterfaceClassifier.Classify(name, desc, false, false, hasIp, hasGateway));
}

public class PeriodTests
{
    [Fact]
    public void BucketsAlignToQuarterHours()
    {
        var t = DateTimeOffset.FromUnixTimeSeconds(1_800_000_123);
        Assert.Equal(0, Buckets.Start(t) % 900);
        Assert.True(Buckets.Start(t) <= t.ToUnixTimeSeconds());
        Assert.Equal(-900, Buckets.Floor(-1));
    }

    [Fact]
    public void TodayInKolkataStartsAtLocalMidnight()
    {
        var tz = Zones.Kolkata;
        var now = Zones.At(2026, 12, 9, 3, 15, tz);
        var r = Periods.Range(PeriodKind.Today, now, tz);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 18, 30, 0, TimeSpan.Zero), r.Start.ToUniversalTime());
        Assert.Equal(TimeSpan.FromHours(24), r.Length);
        Assert.Equal(0, r.StartUnix % 900); // +05:30 still on a bucket edge
    }

    [Fact]
    public void WeekStartsMonday()
    {
        var tz = Zones.London;
        var wed = Zones.At(2026, 12, 9, 12, 0, tz); // Wednesday
        var r = Periods.Range(PeriodKind.ThisWeek, wed, tz);
        Assert.Equal(new DateTime(2026, 12, 7), TimeZoneInfo.ConvertTime(r.Start, tz).DateTime);
        var last = Periods.Range(PeriodKind.LastWeek, wed, tz);
        Assert.Equal(r.Start, last.End);
        Assert.Equal(new DateTime(2026, 11, 30), TimeZoneInfo.ConvertTime(last.Start, tz).DateTime);
    }

    [Fact]
    public void SundayFirstWeek()
    {
        var tz = Zones.London;
        var wed = Zones.At(2026, 12, 9, 12, 0, tz);
        var r = Periods.Range(PeriodKind.ThisWeek, wed, tz, DayOfWeek.Sunday);
        Assert.Equal(new DateTime(2026, 12, 6), TimeZoneInfo.ConvertTime(r.Start, tz).DateTime);
    }

    [Fact]
    public void DstSpringForwardDayIs23Hours()
    {
        var tz = Zones.NewYork;
        var now = Zones.At(2026, 3, 8, 12, 0, tz); // US DST starts 8 Mar 2026
        Assert.Equal(TimeSpan.FromHours(23), Periods.Range(PeriodKind.Today, now, tz).Length);
    }

    [Fact]
    public void DstFallBackDayIs25Hours()
    {
        var tz = Zones.NewYork;
        var now = Zones.At(2026, 11, 1, 12, 0, tz); // US DST ends 1 Nov 2026
        Assert.Equal(TimeSpan.FromHours(25), Periods.Range(PeriodKind.Today, now, tz).Length);
    }

    [Fact]
    public void LastMonthAndPrevious()
    {
        var tz = Zones.Kolkata;
        var now = Zones.At(2026, 3, 15, 10, 0, tz);
        var r = Periods.Range(PeriodKind.LastMonth, now, tz);
        Assert.Equal(new DateTime(2026, 2, 1), TimeZoneInfo.ConvertTime(r.Start, tz).DateTime);
        Assert.Equal(28, r.Length.TotalDays);
        var prev = Periods.Previous(PeriodKind.LastMonth, now, tz);
        Assert.Equal(new DateTime(2026, 1, 1), TimeZoneInfo.ConvertTime(prev.Start, tz).DateTime);
        Assert.Equal(r.Start, prev.End);
    }

    [Fact]
    public void PreviousOfLast7DaysIsTheSevenBefore()
    {
        var tz = Zones.London;
        var now = Zones.At(2026, 6, 20, 9, 0, tz);
        var r = Periods.Range(PeriodKind.Last7Days, now, tz);
        var p = Periods.Previous(PeriodKind.Last7Days, now, tz);
        Assert.Equal(r.Start, p.End);
        Assert.Equal(7, p.Length.TotalDays);
    }
}

public class BillingTests
{
    [Fact]
    public void CycleStartsOnResetDay()
    {
        var tz = Zones.Kolkata;
        var c = BillingCycle.Current(15, Zones.At(2026, 12, 9, 10, 0, tz), tz);
        Assert.Equal(new DateTime(2026, 11, 15), TimeZoneInfo.ConvertTime(c.Start, tz).DateTime);
        Assert.Equal(new DateTime(2026, 12, 15), TimeZoneInfo.ConvertTime(c.End, tz).DateTime);
    }

    [Fact]
    public void ResetDay31ClampsInFebruary()
    {
        var tz = Zones.London;
        var c = BillingCycle.Current(31, Zones.At(2026, 2, 28, 10, 0, tz), tz);
        Assert.Equal(new DateTime(2026, 2, 28), TimeZoneInfo.ConvertTime(c.Start, tz).DateTime);
        Assert.Equal(new DateTime(2026, 3, 31), TimeZoneInfo.ConvertTime(c.End, tz).DateTime);
        var before = BillingCycle.Current(31, Zones.At(2026, 2, 27, 23, 59, tz), tz);
        Assert.Equal(new DateTime(2026, 1, 31), TimeZoneInfo.ConvertTime(before.Start, tz).DateTime);
    }

    [Fact]
    public void ResetsExactlyAtMidnight()
    {
        var tz = Zones.London;
        var c = BillingCycle.Current(1, Zones.At(2026, 7, 1, 0, 0, tz), tz);
        Assert.Equal(new DateTime(2026, 7, 1), TimeZoneInfo.ConvertTime(c.Start, tz).DateTime);
    }

    [Fact]
    public void ForecastNumbers()
    {
        var tz = TimeZoneInfo.Utc;
        var plan = new DataPlan { LimitBytes = 30_000_000_000, ResetDay = 1 };
        var cycle = BillingCycle.Current(1, new DateTimeOffset(2026, 4, 11, 0, 0, 0, TimeSpan.Zero), tz); // April: 30 days
        var s = new PlanStatus(plan, cycle, 10_000_000_000, 0, new DateTimeOffset(2026, 4, 11, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(10, s.DaysElapsed, 3);
        Assert.Equal(20, s.WholeDaysLeft);
        Assert.Equal(1_000_000_000, s.AveragePerDay);
        Assert.Equal(1_000_000_000, s.RecommendedPerDay);
        Assert.Equal(30_000_000_000, s.ProjectedTotal);
        Assert.Null(s.EstimatedExhaustion); // runs out exactly at cycle end, not before
    }

    [Fact]
    public void ExhaustionPredictedWhenAhead()
    {
        var plan = new DataPlan { LimitBytes = 10_000_000_000, ResetDay = 1 };
        var now = new DateTimeOffset(2026, 4, 6, 0, 0, 0, TimeSpan.Zero);
        var cycle = BillingCycle.Current(1, now, TimeZoneInfo.Utc);
        var s = new PlanStatus(plan, cycle, 5_000_000_000, 0, now); // 1 GB/day for 5 days
        Assert.Equal(new DateTimeOffset(2026, 4, 11, 0, 0, 0, TimeSpan.Zero), s.EstimatedExhaustion);
    }

    [Fact]
    public void FirstHourOfCycleDoesNotExplodeAverage()
    {
        var plan = new DataPlan { LimitBytes = 10_000_000_000 };
        var now = new DateTimeOffset(2026, 4, 1, 1, 0, 0, TimeSpan.Zero);
        var s = new PlanStatus(plan, BillingCycle.Current(1, now, TimeZoneInfo.Utc), 100_000_000, 0, now);
        Assert.Equal(100_000_000, s.AveragePerDay);
    }
}

public class AlertTests
{
    private static PlanStatus Status(double percent, DataPlan? plan = null)
    {
        plan ??= new DataPlan { LimitBytes = 1_000_000_000 };
        var now = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        return new PlanStatus(plan, BillingCycle.Current(plan.ResetDay, now, TimeZoneInfo.Utc), (long)(plan.LimitBytes * percent / 100), 0, now);
    }

    [Fact]
    public void EachThresholdOnce()
    {
        var sent = new HashSet<string>();
        var plan = new DataPlan { LimitBytes = 1_000_000_000 };
        Assert.Empty(AlertEngine.ForPlan(Status(40, plan), UnitStyle.Decimal, sent.Add).ToList());
        var a = AlertEngine.ForPlan(Status(55, plan), UnitStyle.Decimal, sent.Add).ToList();
        Assert.Single(a);
        Assert.Contains("50%", a[0].Title);
        Assert.Empty(AlertEngine.ForPlan(Status(58, plan), UnitStyle.Decimal, sent.Add).ToList());
    }

    [Fact]
    public void JumpShowsOnlyHighest()
    {
        var sent = new HashSet<string>();
        var a = AlertEngine.ForPlan(Status(95), UnitStyle.Decimal, sent.Add).ToList();
        Assert.Single(a);
        Assert.Contains("90%", a[0].Title);
        Assert.Equal(3, sent.Count); // 50, 75 and 90 all marked
    }

    [Fact]
    public void ExceededAlert()
    {
        var a = AlertEngine.ForPlan(Status(101), UnitStyle.Decimal, new HashSet<string>().Add).Single();
        Assert.Equal(AlertKind.PlanExceeded, a.Kind);
    }

    [Fact]
    public void CustomThresholdsIncluded()
    {
        var plan = new DataPlan { LimitBytes = 1_000_000_000, WarningPercent = 60, CriticalPercent = 85 };
        Assert.Equal(new[] { 50, 60, 75, 85, 90, 100 }, AlertEngine.Thresholds(plan));
        var a = AlertEngine.ForPlan(Status(62, plan), UnitStyle.Decimal, new HashSet<string>().Add).Single();
        Assert.Contains("60%", a.Title);
    }

    [Fact]
    public void ThresholdsRearmEachCycle()
    {
        var plan = new DataPlan { LimitBytes = 1_000_000_000 };
        var sent = new HashSet<string>();
        var may = new DateTimeOffset(2026, 5, 10, 0, 0, 0, TimeSpan.Zero);
        var june = new DateTimeOffset(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        var s1 = new PlanStatus(plan, BillingCycle.Current(1, may, TimeZoneInfo.Utc), 600_000_000, 0, may);
        var s2 = new PlanStatus(plan, BillingCycle.Current(1, june, TimeZoneInfo.Utc), 600_000_000, 0, june);
        Assert.Single(AlertEngine.ForPlan(s1, UnitStyle.Decimal, sent.Add).ToList());
        Assert.Single(AlertEngine.ForPlan(s2, UnitStyle.Decimal, sent.Add).ToList());
    }

    [Fact]
    public void DisabledPlanIsSilent() =>
        Assert.Empty(AlertEngine.ForPlan(Status(99, new DataPlan { LimitBytes = 1000, Enabled = false }), UnitStyle.Decimal, _ => true).ToList());

    [Fact]
    public void DailyLimitOncePerDay()
    {
        var plan = new DataPlan { LimitBytes = 10_000_000_000, DailyLimitBytes = 1_000_000_000 };
        var now = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        var s = new PlanStatus(plan, BillingCycle.Current(1, now, TimeZoneInfo.Utc), 2_000_000_000, 1_200_000_000, now);
        var sent = new HashSet<string>();
        Assert.NotNull(AlertEngine.DailyLimit(s, new DateOnly(2026, 5, 10), UnitStyle.Decimal, sent.Add));
        Assert.Null(AlertEngine.DailyLimit(s, new DateOnly(2026, 5, 10), UnitStyle.Decimal, sent.Add));
        Assert.NotNull(AlertEngine.DailyLimit(s, new DateOnly(2026, 5, 11), UnitStyle.Decimal, sent.Add));
    }

    [Fact]
    public void UnusualUsage()
    {
        var hist = new long[] { 1_000_000_000, 900_000_000, 1_100_000_000, 1_000_000_000, 950_000_000, 1_050_000_000, 1_000_000_000 };
        var d = new DateOnly(2026, 5, 10);
        Assert.Null(AlertEngine.UnusualUsage(2_000_000_000, hist, d, UnitStyle.Decimal, _ => true));
        Assert.NotNull(AlertEngine.UnusualUsage(3_500_000_000, hist, d, UnitStyle.Decimal, _ => true));
        Assert.Null(AlertEngine.UnusualUsage(900_000_000, new long[] { 10, 10, 10 }, d, UnitStyle.Decimal, _ => true)); // below 1 GB floor
        Assert.Null(AlertEngine.UnusualUsage(5_000_000_000, new long[] { 1_000_000_000 }, d, UnitStyle.Decimal, _ => true)); // not enough history
    }

    [Fact]
    public void BackgroundDownloadDetection()
    {
        var det = new BackgroundDownloadDetector { ThresholdBytes = 100, Window = TimeSpan.FromSeconds(60) };
        var t0 = new DateTimeOffset(2026, 5, 10, 12, 0, 0, TimeSpan.Zero);
        Assert.Empty(det.Add(t0, new Dictionary<string, long> { ["steam"] = 60 }, "chrome"));
        Assert.Equal(new[] { "steam" }, det.Add(t0.AddSeconds(10), new Dictionary<string, long> { ["steam"] = 60 }, "chrome"));
        Assert.Empty(det.Add(t0.AddSeconds(20), new Dictionary<string, long> { ["steam"] = 60 }, "steam")); // foreground
        Assert.Empty(det.Add(t0.AddSeconds(200), new Dictionary<string, long> { ["steam"] = 10 }, "chrome")); // window expired
    }
}

public class AppGroupingTests
{
    [Theory]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", "msedge")]
    [InlineData("Chrome.EXE", "chrome")]
    [InlineData("steam", "steam")]
    [InlineData("", "exited")]
    public void Keys(string path, string key) => Assert.Equal(key, AppGrouping.KeyFor(path));

    [Fact]
    public void FriendlyNames()
    {
        Assert.Equal("Microsoft Edge", AppGrouping.Identify(1234, @"C:\x\msedge.exe", "msedge", "Microsoft Edge", "Microsoft Edge").Name);
        Assert.Equal("Steam", AppGrouping.Identify(99, @"C:\x\steam.exe", "steam", null, null).Name);
        Assert.Equal(AppGrouping.SystemKey, AppGrouping.Identify(4, null, "System", null, null).Key);
        Assert.Equal(AppGrouping.ServicesKey, AppGrouping.Identify(800, @"C:\Windows\System32\svchost.exe", "svchost", "Host Process for Windows Services", null).Key);
        Assert.Equal("Product", AppGrouping.Identify(5, @"C:\a\x.exe", "x", " ", "Product").Name);
    }
}
