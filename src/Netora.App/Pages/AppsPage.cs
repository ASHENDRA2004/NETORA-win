using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Netora.App.Charts;
using Netora.Core;

namespace Netora.App.Pages;

public sealed class AppsPage : PageBase
{
    private enum Sort { Total, Downloaded, Uploaded, Name }

    private PeriodKind _period = PeriodKind.Today;
    private Sort _sort = Sort.Total;
    private string _search = "";
    private string? _selected;
    private readonly TextBox _searchBox = new() { MinWidth = 220 };
    private readonly StackPanel _list = new();
    private readonly StackPanel _detail = new();

    public AppsPage(AppModel model, App app) : base(model, app)
    {
        _searchBox.TextChanged += (_, _) => { _search = _searchBox.Text.Trim(); FillList(); };
    }

    private IReadOnlyList<AppTotal> _apps = Array.Empty<AppTotal>();
    private Traffic _total;
    private DateRange _range;

    protected override void Build()
    {
        Root.Children.Clear();
        Detach(_searchBox);
        Detach(_list);
        Detach(_detail);
        _range = Periods.Range(_period, DateTimeOffset.Now, Zone, Model.Settings.FirstDayOfWeek);
        _apps = Model.Store.AppTotals(_range);
        _total = Model.Store.Total(_range);

        var sort = Ui.Combo(new[] { ("Sort by total", Sort.Total), ("Sort by download", Sort.Downloaded), ("Sort by upload", Sort.Uploaded), ("Sort by name", Sort.Name) },
                            _sort, s => { _sort = s; FillList(); }, 160);
        Header("Applications", Ui.H(10, PeriodPicker(_period, p => { _period = p; _selected = null; Build(); }), sort),
               "Grouped by program: every Edge or Chrome process counts towards one row.");

        if (!Model.PerAppActive)
            Add(Ui.Banner(Model.IsElevated
                    ? $"Per-app monitoring could not start: {Model.PerAppError}"
                    : "Per-app usage is recorded only while NETORA runs with administrator rights. Totals are always recorded.",
                Model.IsElevated ? null : "Restart as administrator", Model.IsElevated ? null : (Action)AppHost.RestartElevated));

        var donut = new DonutChart { Width = 220, Height = 220, Units = Units, CenterTitle = Periods.Title(_period), CenterValue = Ui.Fmt(_total.Total, Units) };
        var slices = new List<(string, long, Color)>();
        int i = 0;
        foreach (var a in _apps.Take(6)) slices.Add((a.Name, a.Traffic.Total, Theme.Palette[i++ % Theme.Palette.Length]));
        long other = _total.Total - slices.Sum(s => s.Item2);
        if (other > 0) slices.Add(("Other", other, Theme.Palette[^1]));
        donut.SetSlices(slices);
        var legend = Ui.V(8);
        foreach (var (name, value, color) in slices)
            legend.Children.Add(Ui.Row((Ui.Auto, new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = Theme.MakeBrush(color) }),
                                       (Ui.Star(), Ui.Text(name, 13).Also(t => t.Margin = new Thickness(8, 0, 8, 0))),
                                       (Ui.Auto, Ui.Sub(_total.Total > 0 ? Ui.Percent(value * 100.0 / _total.Total) : "", 12.5))));
        Add(Ui.Card(Ui.Row((Ui.Auto, donut), (Ui.Star(), Ui.V(12, Ui.Section("Share of usage"), legend).Also(v => v.Margin = new Thickness(32, 0, 0, 0))))));

        _searchBox.Text = _search;
        var listCard = Ui.Card(Ui.V(10,
            Ui.Row((Ui.Star(), Ui.Section($"{_apps.Count} applications")), (Ui.Auto, Ui.H(8, Ui.Icon("", 14, Theme.SubText), _searchBox))),
            _list));
        Add(listCard);
        Add(_detail);
        FillList();
        ShowDetail();
    }

    private static void Detach(FrameworkElement e)
    {
        if (e.Parent is Panel p) p.Children.Remove(e);
        e.Margin = new Thickness(0); // layout helpers add spacing to margins; start clean on every rebuild
    }

    // Refresh every 15 s, but not while the user is typing a search.
    protected override void OnData()
    {
        if (!_searchBox.IsKeyboardFocusWithin) Build();
    }

    private void FillList()
    {
        _list.Children.Clear();
        IEnumerable<AppTotal> rows = _apps;
        if (_search.Length > 0) rows = rows.Where(a => a.Name.Contains(_search, StringComparison.CurrentCultureIgnoreCase) || a.Key.Contains(_search, StringComparison.OrdinalIgnoreCase));
        rows = _sort switch
        {
            Sort.Downloaded => rows.OrderByDescending(a => a.Traffic.Received),
            Sort.Uploaded => rows.OrderByDescending(a => a.Traffic.Sent),
            Sort.Name => rows.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => rows.OrderByDescending(a => a.Traffic.Total)
        };
        _list.Children.Add(Ui.Row((Ui.Star(), Ui.Sub("Name")), (Ui.Px(110), Ui.Sub("Download")), (Ui.Px(110), Ui.Sub("Upload")),
                                  (Ui.Px(110), Ui.Sub("Total")), (Ui.Px(140), Ui.Sub("Share"))));
        long totalAll = Math.Max(1, _total.Total);
        foreach (var a in rows) _list.Children.Add(RowFor(a.Key, a.Name, a.Traffic, totalAll));
        if (_search.Length == 0)
        {
            var un = _total - _apps.Aggregate(Traffic.Zero, (x, y) => x + y.Traffic);
            if (un.Total > 0)
                _list.Children.Add(RowFor(AppGrouping.UnattributedKey, "Unattributed", new Traffic(Math.Max(0, un.Received), Math.Max(0, un.Sent)), totalAll,
                    "Traffic seen on the adapter but not by the per-app trace: recorded while per-app monitoring was off, network overhead, or other users' processes."));
        }
        if (!rows.Any() && _search.Length > 0) _list.Children.Add(Ui.Sub($"No application matches “{_search}”."));
    }

    private FrameworkElement RowFor(string key, string name, Traffic t, long totalAll, string? tooltip = null)
    {
        var row = Ui.Row(
            (Ui.Star(), Ui.Text(name, 13.5)),
            (Ui.Px(110), Ui.Text(Ui.Fmt(t.Received, Units), 13.5)),
            (Ui.Px(110), Ui.Text(Ui.Fmt(t.Sent, Units), 13.5)),
            (Ui.Px(110), Ui.Text(Ui.Fmt(t.Total, Units), 13.5, FontWeights.SemiBold)),
            (Ui.Px(140), Ui.H(8, Ui.Bar(t.Total / (double)totalAll, Theme.Down, 5).Also(b => b.Width = 80), Ui.Sub(Ui.Percent(t.Total * 100.0 / totalAll)))));
        var border = new Border { Child = row, Padding = new Thickness(6, 7, 6, 7), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        if (tooltip is not null) border.ToolTip = tooltip;
        if (key == _selected) border.SetResourceReference(Border.BackgroundProperty, "Netora.Selection");
        if (key != AppGrouping.UnattributedKey)
            border.MouseLeftButtonUp += (_, _) => { _selected = key == _selected ? null : key; FillList(); ShowDetail(); };
        return border;
    }

    private void ShowDetail()
    {
        _detail.Children.Clear();
        if (_selected is null) return;
        var app = _apps.FirstOrDefault(a => a.Key == _selected);
        if (app is null) return;
        var range = _range;
        // A single day is shown by hour; otherwise at least the last 14 days.
        if (range.Length.TotalDays < 14 && _period != PeriodKind.Today && _period != PeriodKind.Yesterday)
            range = new DateRange(range.End.AddDays(-14), range.End);
        var chart = new BarChart { Height = 200, Units = Units };
        chart.SetBars(BarsFor(range, Model.Store.AppBuckets(app.Key, range)));
        _detail.Children.Add(Ui.Card(Ui.V(12,
            Ui.Row((Ui.Star(), Ui.Section(app.Name)), (Ui.Auto, Ui.Sub($"{Ui.Fmt(app.Traffic.Total, Units)} in {Periods.Title(_period).ToLowerInvariant()}"))),
            chart)));
    }
}
