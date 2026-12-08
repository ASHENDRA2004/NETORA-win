using System.Windows.Threading;
using Netora.App.Services;
using Netora.Core;

namespace Netora.App;

/// <summary>State shared by every window. Lives on the UI thread; the sampler's events are marshalled here.
/// Windows subscribe to <see cref="Live"/> / <see cref="DataChanged"/> only while open, so a closed dashboard costs nothing.</summary>
public sealed class AppModel
{
    public Settings Settings { get; }
    public UsageStore Store { get; }
    public MonitorService? Monitor { get; }
    public TimeZoneInfo Zone => TimeZoneInfo.Local;
    public bool DemoMode { get; }

    private readonly Dispatcher _ui;
    private readonly List<(DateTimeOffset Time, double Down, double Up)> _history = new();
    public const int HistoryCapacity = 600;

    public event Action? Live;
    public event Action? DataChanged;
    public event Action<Alert>? AlertRaised;

    public LiveSample? Last { get; private set; }
    public IReadOnlyList<(DateTimeOffset Time, double Down, double Up)> History => _history;
    public Traffic Session { get; private set; }
    public Traffic TodayStored { get; private set; }
    public Traffic Today => TodayStored + (Monitor?.Pending ?? Traffic.Zero);
    public IReadOnlyList<AppTotal> TopAppsToday { get; private set; } = Array.Empty<AppTotal>();
    public IReadOnlyList<DayTotal> Last7Days { get; private set; } = Array.Empty<DayTotal>();
    public IReadOnlyList<PlanStatus> Plans { get; private set; } = Array.Empty<PlanStatus>();
    public NetworkInfo Network => Last?.Network ?? Monitor?.Network ?? (DemoMode ? DemoData.HomeWiFi : NetworkInfo.Offline);
    public bool PerAppActive => DemoMode || (Monitor?.PerAppActive ?? false);
    public string? PerAppError => Monitor?.PerAppError;
    public bool IsElevated => ProcessTrafficMonitor.IsElevated;

    /// <summary>Set when a report notification is clicked; the Reports page opens that week.</summary>
    public DateOnly? PendingReportWeek { get; set; }

    public AppModel(Settings settings, UsageStore store, MonitorService? monitor, bool demoMode = false)
    {
        Settings = settings;
        Store = store;
        Monitor = monitor;
        DemoMode = demoMode;
        _ui = Dispatcher.CurrentDispatcher;
        if (monitor is not null)
        {
            monitor.Sampled += s => _ui.InvokeAsync(() => OnSample(s));
            monitor.Flushed += () => _ui.InvokeAsync(() => { Refresh(); EvaluateAlerts(); });
            monitor.NetworkChanged += _ => _ui.InvokeAsync(() => DataChanged?.Invoke());
        }
        Refresh();
    }

    private DateOnly _lastDay;

    private void OnSample(LiveSample s)
    {
        Last = s;
        Session += s.Interval;
        _history.Add((s.Time, s.Down, s.Up));
        if (_history.Count > HistoryCapacity) _history.RemoveRange(0, _history.Count - HistoryCapacity);
        var day = Periods.LocalDate(s.Time, Zone);
        if (day != _lastDay) { _lastDay = day; Refresh(); }
        Live?.Invoke();
        foreach (var app in s.BackgroundDownloaders)
        {
            if (!Settings.BackgroundDownloadAlerts) break;
            var a = AlertEngine.BackgroundDownload(app.Key, app.Name, s.Time, Zone, k => Store.TryMarkSent(k, s.Time));
            if (a is not null) AlertRaised?.Invoke(a);
        }
    }

    public void Refresh()
    {
        var now = DateTimeOffset.Now;
        var today = Periods.Range(PeriodKind.Today, now, Zone, Settings.FirstDayOfWeek);
        TodayStored = Store.Total(today);
        TopAppsToday = Store.AppTotals(today);
        var week = Periods.Range(PeriodKind.Last7Days, now, Zone);
        Last7Days = Aggregation.ByDay(Store.BucketTotals(week), week, Zone);
        var pending = Monitor?.Pending ?? Traffic.Zero;
        var current = Network.Key;
        Plans = Store.Plans().Select(p => PlanStatus.Compute(p, Store, now, Zone,
                    p.NetworkKeys.Count == 0 || p.NetworkKeys.Contains(current) ? pending : Traffic.Zero)).ToList();
        DataChanged?.Invoke();
    }

    /// <summary>Runs after each flush: plan thresholds, daily limits, unusual usage and scheduled reports.</summary>
    public void EvaluateAlerts()
    {
        if (DemoMode) return;
        var now = DateTimeOffset.Now;
        bool Mark(string key) => Store.TryMarkSent(key, now);
        var alerts = new List<Alert>();
        foreach (var s in Plans)
        {
            alerts.AddRange(AlertEngine.ForPlan(s, Settings.Units, Mark));
            if (AlertEngine.DailyLimit(s, Periods.LocalDate(now, Zone), Settings.Units, Mark) is { } d) alerts.Add(d);
        }
        if (Settings.UnusualUsageAlerts)
        {
            var prev = Last7Days.Take(Math.Max(0, Last7Days.Count - 1)).Select(d => d.Traffic.Total).ToList();
            if (AlertEngine.UnusualUsage(Today.Total, prev, Periods.LocalDate(now, Zone), Settings.Units, Mark) is { } u) alerts.Add(u);
        }
        if (Settings.WeeklyReport && ReportScheduler.DueWeekly(now, Zone, Settings.FirstDayOfWeek, 8, Settings.FirstDayOfWeek) is DateOnly week)
        {
            string key = ReportScheduler.WeeklyKey(week);
            // Only announce a report if NETORA was already recording during that week.
            var first = Store.FirstRecord();
            if (first is not null && first.Value < Periods.ToInstant(week.ToDateTime(TimeOnly.MinValue).AddDays(7), Zone) && Mark(key))
            {
                var r = new ReportBuilder(Store, Zone).Weekly(week);
                alerts.Add(new Alert(key, AlertKind.ReportReady, "Your weekly report is ready",
                    $"{r.Title}: {Ui.Fmt(r.Total.Total, Settings.Units)} used" +
                    (r.ChangePercent is double c ? $" ({(c >= 0 ? "+" : "")}{c:0}% vs the week before)." : ".")));
                PendingReportWeek = week;
            }
            else if (first is null) Mark(key);
        }
        if (Settings.MonthlyReport && ReportScheduler.DueMonthly(now, Zone) is (int y, int m))
        {
            string key = ReportScheduler.MonthlyKey(y, m);
            var first = Store.FirstRecord();
            if (first is not null && first.Value < Periods.ToInstant(new DateTime(y, m, 1).AddMonths(1), Zone) && Mark(key))
            {
                var r = new ReportBuilder(Store, Zone).Monthly(y, m);
                alerts.Add(new Alert(key, AlertKind.ReportReady, "Your monthly report is ready", $"{r.Title}: {Ui.Fmt(r.Total.Total, Settings.Units)} used."));
            }
            else if (first is null) Mark(key);
        }
        foreach (var a in alerts) AlertRaised?.Invoke(a);
    }

    public void ApplyRetention()
    {
        if (Settings.RetentionDays > 0) Store.Prune(DateTimeOffset.Now.AddDays(-Settings.RetentionDays));
    }

    /// <summary>Screenshot mode: fills the live history with a synthetic, clearly fake signal.</summary>
    public void InjectDemoLive()
    {
        var now = DateTimeOffset.Now;
        var rng = new Random(3);
        for (int i = HistoryCapacity; i > 0; i--)
        {
            double t = i / 60.0;
            double down = Math.Max(0, 2_400_000 + 1_800_000 * Math.Sin(t * 1.7) + 900_000 * Math.Sin(t * 5.3) + rng.NextDouble() * 500_000);
            double up = Math.Max(0, 180_000 + 120_000 * Math.Sin(t * 2.3 + 1) + rng.NextDouble() * 60_000);
            _history.Add((now.AddSeconds(-i), down, up));
        }
        var apps = new List<AppRate>
        {
            new(new AppIdentity("msedge", "Microsoft Edge", null), new Traffic(1_450_000, 62_000), default),
            new(new AppIdentity("steam", "Steam", null), new Traffic(820_000, 9_000), default),
            new(new AppIdentity("teams", "Microsoft Teams", null), new Traffic(210_000, 160_000), default),
            new(new AppIdentity("spotify", "Spotify", null), new Traffic(140_000, 4_000), default),
            new(new AppIdentity("onedrive", "Microsoft OneDrive", null), new Traffic(12_000, 95_000), default),
        };
        Last = new LiveSample(now, _history[^1].Down, _history[^1].Up, 0, 0, default, DemoData.HomeWiFi, apps, Array.Empty<AppIdentity>());
        Session = new Traffic(1_830_000_000, 142_000_000);
        Live?.Invoke();
    }
}
