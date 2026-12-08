using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Netora.App.Charts;
using Netora.Core;

namespace Netora.App.Pages;

public sealed class ReportsPage : PageBase
{
    private enum Kind { Weekly, Monthly, Custom }

    private Kind _kind = Kind.Weekly;
    private DateOnly _week;
    private (int Year, int Month) _month;
    private DateOnly _from, _to;
    private UsageReport? _report;

    public ReportsPage(AppModel model, App app) : base(model, app)
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var thisWeek = DateOnly.FromDateTime(Periods.StartOfWeek(DateTime.Now.Date, model.Settings.FirstDayOfWeek));
        _week = model.PendingReportWeek ?? thisWeek.AddDays(-7);
        model.PendingReportWeek = null;
        var lastMonth = DateTime.Now.AddMonths(-1);
        _month = (lastMonth.Year, lastMonth.Month);
        _from = today.AddDays(-13);
        _to = today;
    }

    protected override void OnData() { } // reports describe the past; refresh on demand only

    protected override void Build()
    {
        Root.Children.Clear();
        var builder = new ReportBuilder(Model.Store, Zone);
        UIElement picker;
        var kindPicker = Ui.Combo(new[] { ("Weekly", Kind.Weekly), ("Monthly", Kind.Monthly), ("Custom range", Kind.Custom) }, _kind,
                                  k => { _kind = k; Build(); }, 140);
        switch (_kind)
        {
            case Kind.Weekly:
                var weekStart = DateOnly.FromDateTime(Periods.StartOfWeek(DateTime.Now.Date, Model.Settings.FirstDayOfWeek));
                var weeks = Enumerable.Range(0, 26).Select(i => weekStart.AddDays(-7 * i))
                    .Select(w => ($"{w:d MMM} – {w.AddDays(6):d MMM yyyy}" + (w == weekStart ? " (this week)" : ""), w));
                picker = Ui.Combo(weeks, _week, w => { _week = w; Build(); }, 240);
                _report = builder.Weekly(_week);
                break;
            case Kind.Monthly:
                var months = Enumerable.Range(0, 24).Select(i => DateTime.Now.AddMonths(-i))
                    .Select(d => (d.ToString("MMMM yyyy", CultureInfo.CurrentCulture), (d.Year, d.Month)));
                picker = Ui.Combo(months, _month, m => { _month = m; Build(); }, 200);
                _report = builder.Monthly(_month.Year, _month.Month);
                break;
            default:
                var from = new DatePicker { SelectedDate = _from.ToDateTime(TimeOnly.MinValue), Width = 140 };
                var to = new DatePicker { SelectedDate = _to.ToDateTime(TimeOnly.MinValue), Width = 140 };
                from.SelectedDateChanged += (_, _) => { if (from.SelectedDate is DateTime d) { _from = DateOnly.FromDateTime(d); Build(); } };
                to.SelectedDateChanged += (_, _) => { if (to.SelectedDate is DateTime d) { _to = DateOnly.FromDateTime(d); Build(); } };
                picker = Ui.H(8, from, Ui.Sub("to"), to);
                _report = builder.Custom(_from, _to);
                break;
        }
        var r = _report;
        Header("Reports", Ui.H(8, kindPicker, picker), r.Title);

        string change = r.ChangePercent is double c ? $"{(c >= 0 ? "▲" : "▼")} {Math.Abs(c):0}% vs previous period" : "No earlier data to compare";
        var busiest = r.BusiestDay;
        Add(Ui.Tiles(4,
            Ui.Stat("Total", Ui.Fmt(r.Total.Total, Units), change),
            Ui.Stat("Downloaded", Ui.Fmt(r.Total.Received, Units), null, Theme.Down, Ui.Glyphs.Down),
            Ui.Stat("Uploaded", Ui.Fmt(r.Total.Sent, Units), null, Theme.Up, Ui.Glyphs.Up),
            Ui.Stat("Average per day", Ui.Fmt(r.AveragePerDay, Units),
                    busiest is null ? "No usage recorded" : $"Busiest: {busiest.Day:ddd d MMM} ({Ui.Fmt(busiest.Traffic.Total, Units)})")));

        var chart = new BarChart { Height = 220, Units = Units };
        chart.SetBars(r.Hours is not null
            ? r.Hours.Select((t, h) => (h % 3 == 0 ? h.ToString("00") : "", $"{h:00}:00", t)).ToList()
            : r.Days.Select(d => (r.Days.Count <= 8 ? d.Day.ToString("ddd d") : d.Day.ToString("d MMM"), d.Day.ToString("D"), d.Traffic)).ToList());
        Add(Ui.Card(Ui.V(12, Ui.Section(r.Hours is not null ? "By hour" : "By day"), chart)));

        Add(Ui.Columns(16, Ui.Card(Table("Top applications", r.Apps.Take(10).Select(a => (a.Name, a.Traffic)), r.Total.Total,
                                         "No per-app data for this period (requires administrator mode).")),
                           Ui.Card(Table("Networks", r.Networks.Select(n => (n.Name, n.Traffic)), r.Total.Total, "No traffic in this period."))));

        Add(Ui.H(8,
            Ui.Button("Export CSV", () => Export("csv"), glyph: Ui.Glyphs.Export),
            Ui.Button("Export JSON", () => Export("json"), glyph: Ui.Glyphs.Export),
            Ui.Button("Print or save as PDF", Print, glyph: Ui.Glyphs.Print)));
    }

    private UIElement Table(string title, IEnumerable<(string Name, Traffic Traffic)> rows, long total, string empty)
    {
        var v = Ui.V(8, Ui.Section(title));
        int n = 0;
        foreach (var (name, t) in rows)
        {
            n++;
            v.Children.Add(Ui.Row((Ui.Star(), Ui.Text(name, 13.5)),
                                  (Ui.Px(70), Ui.Sub(total > 0 ? Ui.Percent(t.Total * 100.0 / total) : "", 12.5)),
                                  (Ui.Px(90), Ui.Text(Ui.Fmt(t.Total, Units), 13.5, FontWeights.SemiBold)))
                .Also(r => r.Margin = new Thickness(0, 6, 0, 0)));
        }
        if (n == 0) v.Children.Add(Ui.Sub(empty, 13, wrap: true));
        return v;
    }

    private void Export(string format)
    {
        if (_report is null) return;
        var dlg = new SaveFileDialog
        {
            FileName = $"NETORA report {_report.Title}".Replace('/', '-').Replace(':', '-'),
            DefaultExt = "." + format,
            Filter = format == "csv" ? "CSV file (*.csv)|*.csv" : "JSON file (*.json)|*.json"
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        File.WriteAllText(dlg.FileName, format == "csv" ? ReportExporter.Csv(_report) : ReportExporter.Json(_report));
    }

    /// <summary>Prints a one-page, black-on-white summary. Choose “Microsoft Print to PDF” to save a PDF.</summary>
    private void Print()
    {
        if (_report is null) return;
        var dlg = new PrintDialog();
        if (dlg.ShowDialog() != true) return;
        var page = BuildPrintPage(_report, dlg.PrintableAreaWidth, dlg.PrintableAreaHeight);
        dlg.PrintVisual(page, "NETORA report");
    }

    internal FrameworkElement BuildPrintPage(UsageReport r, double width, double height)
    {
        var black = Brushes.Black;
        var gray = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55));
        TextBlock T(string s, double size, bool bold = false, Brush? b = null) =>
            new() { Text = s, FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, Foreground = b ?? black, TextWrapping = TextWrapping.Wrap };
        var root = new StackPanel { Margin = new Thickness(48), Background = Brushes.White };
        root.Children.Add(T("NETORA usage report", 22, true));
        root.Children.Add(T(r.Title, 14, b: gray));
        root.Children.Add(T($"{r.Range.Start.ToLocalTime():D} – {r.Range.End.AddSeconds(-1).ToLocalTime():D}", 11, b: gray));
        root.Children.Add(new Border { Height = 18 });
        root.Children.Add(T($"Total {Ui.Fmt(r.Total.Total, Units)}   ·   downloaded {Ui.Fmt(r.Total.Received, Units)}   ·   uploaded {Ui.Fmt(r.Total.Sent, Units)}", 13, true));
        if (r.ChangePercent is double c) root.Children.Add(T($"{(c >= 0 ? "+" : "")}{c:0}% compared with the previous period", 11, b: gray));
        root.Children.Add(T($"Average per day {Ui.Fmt(r.AveragePerDay, Units)}", 11, b: gray));
        root.Children.Add(new Border { Height = 16 });
        var chart = new BarChart { Height = 160, Units = Units, ShowAxis = true };
        chart.SetBars(r.Days.Select(d => (d.Day.ToString("d/M"), d.Day.ToString("D"), d.Traffic)).ToList());
        root.Children.Add(chart);
        root.Children.Add(new Border { Height = 16 });
        root.Children.Add(T("Top applications", 13, true));
        foreach (var a in r.Apps.Take(12)) root.Children.Add(T($"{a.Name} — {Ui.Fmt(a.Traffic.Total, Units)}", 11));
        if (r.Apps.Count == 0) root.Children.Add(T("No per-app data for this period.", 11, b: gray));
        root.Children.Add(new Border { Height = 12 });
        root.Children.Add(T("Networks", 13, true));
        foreach (var n in r.Networks.Take(8)) root.Children.Add(T($"{n.Name} — {Ui.Fmt(n.Traffic.Total, Units)}", 11));
        root.Children.Add(new Border { Height = 16 });
        root.Children.Add(T($"Generated by NETORA on {DateTime.Now:g}. Measured on this PC; your provider may count differently.", 9, b: gray));
        var outer = new Border { Width = width, Height = height, Background = Brushes.White, Child = root };
        outer.Measure(new Size(width, height));
        outer.Arrange(new Rect(0, 0, width, height));
        outer.UpdateLayout();
        return outer;
    }
}
