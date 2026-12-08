using System.Windows;
using System.Windows.Controls;
using Netora.App.Charts;
using Netora.Core;

namespace Netora.App.Pages;

public sealed class OverviewPage : PageBase
{
    private PeriodKind _period = PeriodKind.Today;
    private TextBlock? _liveDown, _liveUp;

    public OverviewPage(AppModel model, App app) : base(model, app) { }

    protected override void Build()
    {
        Root.Children.Clear();
        var now = DateTimeOffset.Now;
        var range = Periods.Range(_period, now, Zone, Model.Settings.FirstDayOfWeek);
        var prevRange = Periods.Previous(_period, now, Zone, Model.Settings.FirstDayOfWeek);
        var buckets = Model.Store.BucketTotals(range);
        var total = buckets.Aggregate(Traffic.Zero, (a, b) => a + b.Traffic);
        if (_period == PeriodKind.Today) total = Model.Today;
        var prev = Model.Store.Total(prevRange);
        var days = Aggregation.ByDay(buckets, range, Zone);

        Header("Overview", PeriodPicker(_period, p => { _period = p; Build(); }),
               $"{Model.Network.Name}{(Model.Network.IsMetered ? " · metered" : "")} · {range.Start.ToLocalTime():d MMM} – {range.End.AddSeconds(-1).ToLocalTime():d MMM yyyy}");

        string change = prev.Total > 0 && _period != PeriodKind.AllTime
            ? $"{(total.Total >= prev.Total ? "▲" : "▼")} {Math.Abs((total.Total - prev.Total) * 100.0 / prev.Total):0}% vs previous"
            : "No earlier data to compare";
        int dayCount = Math.Max(1, days.Count(d => Periods.Day(d.Day, Zone).Start <= now));
        _liveDown = Ui.Text("", 15, FontWeights.SemiBold, Theme.Down);
        _liveUp = Ui.Text("", 15, FontWeights.SemiBold, Theme.Up);
        Add(Ui.Tiles(4,
            Ui.Stat("Total", Ui.Fmt(total.Total, Units), change),
            Ui.Stat("Downloaded", Ui.Fmt(total.Received, Units), Ui.Percent(total.Total > 0 ? total.Received * 100.0 / total.Total : 0) + " of total", Theme.Down, Ui.Glyphs.Down),
            Ui.Stat("Uploaded", Ui.Fmt(total.Sent, Units), Ui.Percent(total.Total > 0 ? total.Sent * 100.0 / total.Total : 0) + " of total", Theme.Up, Ui.Glyphs.Up),
            Ui.Card(Ui.V(4, Ui.Sub("Right now"), Ui.H(6, Ui.Icon(Ui.Glyphs.Down, 13, Theme.Down), _liveDown), Ui.H(6, Ui.Icon(Ui.Glyphs.Up, 13, Theme.Up), _liveUp),
                         Ui.Sub(days.Count > 1 ? $"Average {Ui.Fmt(total.Total / dayCount, Units)}/day" : $"Session {Ui.Fmt(Model.Session.Total, Units)}")))));

        var chart = new BarChart { Height = 240, Units = Units };
        chart.SetBars(BarsFor(range, buckets));
        Add(Ui.Card(Ui.V(12,
            Ui.Row((Ui.Star(), Ui.Section(days.Count <= 1 ? "By hour" : days.Count <= 62 ? "By day" : "By month")),
                   (Ui.Auto, Ui.H(14, Legend("Download", Theme.Down), Legend("Upload", Theme.Up)))),
            chart)));

        // Top apps and networks side by side.
        var apps = Model.Store.AppTotals(range);
        var appList = Ui.V(10, Ui.Section("Top applications"));
        if (!Model.PerAppActive && apps.Count == 0)
            appList.Children.Add(Ui.Sub("Per-app usage is recorded while NETORA runs with administrator rights. Turn it on in Settings › Per-app usage.", 13, wrap: true));
        else if (apps.Count == 0)
            appList.Children.Add(Ui.Sub("No app traffic in this period."));
        long appMax = apps.Count > 0 ? Math.Max(1, apps[0].Traffic.Total) : 1;
        int i = 0;
        foreach (var a in apps.Take(7))
        {
            var brush = Theme.MakeBrush(Theme.Palette[i++ % Theme.Palette.Length]);
            appList.Children.Add(Ui.V(4,
                Ui.Row((Ui.Star(), Ui.Text(a.Name, 13.5)), (Ui.Auto, Ui.Sub($"{Ui.Fmt(a.Traffic.Total, Units)} · {Ui.Percent(total.Total > 0 ? a.Traffic.Total * 100.0 / total.Total : 0)}", 12.5))),
                Ui.Bar(a.Traffic.Total / (double)appMax, brush, 5)).Also(r => r.Margin = new Thickness(0, 8, 0, 0)));
        }

        var nets = Model.Store.NetworkTotals(range);
        var netList = Ui.V(10, Ui.Section("Networks"));
        if (nets.Count == 0) netList.Children.Add(Ui.Sub("No traffic in this period."));
        foreach (var n in nets.Take(5))
        {
            netList.Children.Add(Ui.Row(
                (Ui.Auto, Ui.Icon(Ui.NetworkGlyph(n.Kind), 15, Theme.SubText)),
                (Ui.Star(), Ui.Text(n.Name, 13.5).Also(t => t.Margin = new Thickness(10, 0, 0, 0))),
                (Ui.Auto, Ui.Sub(Ui.Fmt(n.Traffic.Total, Units), 12.5))).Also(r => r.Margin = new Thickness(0, 8, 0, 0)));
        }
        var planList = Ui.V(10, Ui.Section("Data plans"));
        if (Model.Plans.Count == 0)
            planList.Children.Add(Ui.Row((Ui.Star(), Ui.Sub("No plan yet. Add your monthly allowance to get alerts and forecasts.", 13, wrap: true)),
                                         (Ui.Auto, Ui.Button("Add plan", () => AppHost.OpenDashboard("plans")))));
        foreach (var p in Model.Plans)
        {
            planList.Children.Add(Ui.V(4,
                Ui.Row((Ui.Star(), Ui.Text(p.Plan.Name, 13.5)), (Ui.Auto, Ui.Sub($"{Ui.Fmt(p.Remaining, Units)} left · {p.WholeDaysLeft} days", 12.5))),
                Ui.Bar(p.Percent / 100, Theme.ForPercent(p.Percent, p.Plan.WarningPercent, p.Plan.CriticalPercent), 6)).Also(r => r.Margin = new Thickness(0, 8, 0, 0)));
        }
        Add(Ui.Columns(16, Ui.Card(appList), Ui.Card(Ui.V(24, netList, planList))));

        if (days.Count >= 7 || _period is PeriodKind.Last7Days or PeriodKind.ThisWeek or PeriodKind.LastWeek)
        {
            var heat = new HeatmapChart { Height = 190, Units = Units };
            heat.SetGrid(Aggregation.Heatmap(buckets, Zone, Model.Settings.FirstDayOfWeek), Model.Settings.FirstDayOfWeek);
            Add(Ui.Card(Ui.V(12, Ui.Section("When you use data"), heat)));
        }
    }

    protected override void OnLive()
    {
        if (_liveDown is null || _liveUp is null) return;
        _liveDown.Text = Ui.Rate(Model.Last?.Down ?? 0, Units);
        _liveUp.Text = Ui.Rate(Model.Last?.Up ?? 0, Units);
    }

    internal static UIElement Legend(string text, System.Windows.Media.Brush brush) =>
        Ui.H(6, new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = brush }, Ui.Sub(text));
}
