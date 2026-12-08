using System.Windows;
using System.Windows.Controls;
using Netora.Core;

namespace Netora.App.Pages;

/// <summary>A dashboard page. It listens to the model only while it is on screen.</summary>
public abstract class PageBase : UserControl
{
    protected readonly AppModel Model;
    protected readonly App AppHost;
    protected readonly StackPanel Root = new() { Margin = new Thickness(28, 22, 28, 28) };
    protected UnitStyle Units => Model.Settings.Units;
    protected TimeZoneInfo Zone => Model.Zone;

    protected PageBase(AppModel model, App app)
    {
        Model = model;
        AppHost = app;
        Content = new ScrollViewer
        {
            Content = Root,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Loaded += (_, _) =>
        {
            Model.Live += OnLive;
            Model.DataChanged += OnData;
            Build();
            OnLive();
        };
        Unloaded += (_, _) =>
        {
            Model.Live -= OnLive;
            Model.DataChanged -= OnData;
        };
    }

    /// <summary>Builds (or rebuilds) the page from the database.</summary>
    protected abstract void Build();

    /// <summary>Called on every live sample (once per second). Keep it cheap.</summary>
    protected virtual void OnLive() { }

    /// <summary>Called after new data is flushed (every 15 s). Defaults to a full rebuild.</summary>
    protected virtual void OnData() => Build();

    protected void Add(UIElement e, double gapAfter = 16)
    {
        if (e is FrameworkElement fe) fe.Margin = new Thickness(fe.Margin.Left, fe.Margin.Top, fe.Margin.Right, gapAfter);
        Root.Children.Add(e);
    }

    protected void Header(string title, UIElement? right = null, string? subtitle = null)
    {
        var left = Ui.V(2, Ui.Header(title), subtitle is null ? null : Ui.Sub(subtitle, 13));
        Add(right is null ? left : (UIElement)Ui.Row((Ui.Star(), left), (Ui.Auto, right)), 20);
    }

    protected static ComboBox PeriodPicker(PeriodKind selected, Action<PeriodKind> changed) =>
        Ui.Combo(Enum.GetValues<PeriodKind>().Select(k => (Periods.Title(k), k)), selected, changed);

    /// <summary>Bars sized for the range: hours for one day, days up to ~2 months, otherwise months.</summary>
    protected IReadOnlyList<(string, string, Traffic)> BarsFor(DateRange range, IReadOnlyList<(long Bucket, Traffic Traffic)> buckets)
    {
        var days = Aggregation.ByDay(buckets, range, Zone);
        if (days.Count <= 1)
        {
            var hours = Aggregation.ByHour(buckets, Zone);
            return hours.Select((t, h) => (h % 3 == 0 ? h.ToString("00") : "", $"{h:00}:00–{(h + 1) % 24:00}:00", t)).ToList();
        }
        if (days.Count <= 62)
            return days.Select(d => (days.Count <= 8 ? d.Day.ToString("ddd d") : d.Day.ToString("d MMM"), d.Day.ToString("D"), d.Traffic)).ToList();
        return Aggregation.ByMonth(buckets, Zone)
            .Select(m => (new DateTime(m.Year, m.Month, 1).ToString("MMM yy"), new DateTime(m.Year, m.Month, 1).ToString("MMMM yyyy"), m.Traffic)).ToList();
    }

    protected static bool Confirm(string message, string title = "NETORA") =>
        MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
}
