using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Netora.App.Pages;

namespace Netora.App.Views;

/// <summary>The main window: a navigation rail and one page at a time. Pages are built when selected and released when
/// left, and the whole window is released when closed.</summary>
public sealed class DashboardWindow : Window
{
    private readonly AppModel _model;
    private readonly App _app;
    private readonly ListBox _nav = new() { BorderThickness = new Thickness(0), Background = Brushes.Transparent };
    private readonly ContentControl _host = new();

    public static readonly (string Key, string Title, string Glyph)[] PagesList =
    {
        ("overview", "Overview", Ui.Glyphs.Overview),
        ("live", "Live monitor", Ui.Glyphs.Live),
        ("apps", "Applications", Ui.Glyphs.Apps),
        ("networks", "Networks", Ui.Glyphs.Networks),
        ("plans", "Data plans", Ui.Glyphs.Plans),
        ("reports", "Reports", Ui.Glyphs.Reports),
        ("settings", "Settings", Ui.Glyphs.Settings),
    };

    public string CurrentPage { get; private set; } = "overview";

    public DashboardWindow(AppModel model, App app)
    {
        _model = model;
        _app = app;
        Title = "NETORA";
        Width = 1120;
        Height = 760;
        MinWidth = 880;
        MinHeight = 580;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/netora-256.png"));

        foreach (var (key, title, glyph) in PagesList)
        {
            var item = new ListBoxItem
            {
                Tag = key,
                Padding = new Thickness(12, 9, 12, 9),
                Content = Ui.H(12, Ui.Icon(glyph, 16), new TextBlock { Text = title, FontSize = 14, VerticalAlignment = VerticalAlignment.Center })
            };
            _nav.Items.Add(item);
        }
        _nav.SelectionChanged += (_, _) =>
        {
            if (_nav.SelectedItem is ListBoxItem { Tag: string k }) Show(k);
        };

        var brand = Ui.H(10,
            new System.Windows.Controls.Image { Source = Icon, Width = 28, Height = 28 },
            Ui.Text("NETORA", 18, FontWeights.SemiBold));
        brand.Margin = new Thickness(16, 18, 16, 18);

        var footer = Ui.Sub(_model.DemoMode ? "Demo data" : "Data stays on this PC", 11);
        footer.Margin = new Thickness(18, 0, 0, 16);

        var rail = new DockPanel { Width = 230, LastChildFill = true };
        DockPanel.SetDock(brand, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        rail.Children.Add(brand);
        rail.Children.Add(footer);
        rail.Children.Add(_nav);
        _nav.Margin = new Thickness(8, 0, 8, 0);

        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(rail, 0);
        Grid.SetColumn(_host, 1);
        root.Children.Add(rail);
        root.Children.Add(_host);
        Content = root;
        Theme.Changed += OnThemeChanged;
        Closed += (_, _) => { Theme.Changed -= OnThemeChanged; _host.Content = null; };
    }

    private void OnThemeChanged() => Show(CurrentPage);

    public void Select(string key)
    {
        int i = Array.FindIndex(PagesList, p => p.Key == key);
        if (i < 0) i = 0;
        if (_nav.SelectedIndex == i) Show(PagesList[i].Key);
        else _nav.SelectedIndex = i;
    }

    private void Show(string key)
    {
        CurrentPage = key;
        PageBase page = key switch
        {
            "live" => new LivePage(_model, _app),
            "apps" => new AppsPage(_model, _app),
            "networks" => new NetworksPage(_model, _app),
            "plans" => new PlansPage(_model, _app),
            "reports" => new ReportsPage(_model, _app),
            "settings" => new SettingsPage(_model, _app),
            _ => new OverviewPage(_model, _app),
        };
        _host.Content = page;
    }
}
