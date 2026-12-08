using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Netora.App.Charts;
using Netora.Core;

namespace Netora.App.Views;

/// <summary>The panel that opens from the tray icon: live speed, today, plan, top apps and the last 7 days.
/// It is created on open and destroyed on close.</summary>
public sealed class FlyoutWindow : Window
{
    private readonly AppModel _model;
    private readonly Action<string> _openPage;
    private readonly Action _quit;
    private readonly TextBlock _down = Ui.Text("", 22, FontWeights.SemiBold, Theme.Down);
    private readonly TextBlock _up = Ui.Text("", 22, FontWeights.SemiBold, Theme.Up);
    private readonly LineChart _spark = new() { Height = 56, ShowAxis = false, Capacity = 60 };
    private readonly StackPanel _body = new();
    private readonly StackPanel _header = new() { Orientation = Orientation.Horizontal };

    public static DateTime LastClosed { get; private set; }

    public FlyoutWindow(AppModel model, Action<string> openPage, Action quit)
    {
        _model = model;
        _openPage = openPage;
        _quit = quit;
        Style = new Style(typeof(Window)); // plain window: no Fluent chrome on this borderless panel
        Title = "NETORA";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        _spark.Units = model.Settings.Units;

        var live = Ui.Columns(12,
            Ui.V(2, Ui.Sub("Download"), Ui.H(6, Ui.Icon(Ui.Glyphs.Down, 16, Theme.Down), _down)),
            Ui.V(2, Ui.Sub("Upload"), Ui.H(6, Ui.Icon(Ui.Glyphs.Up, 16, Theme.Up), _up)));

        var buttons = Ui.Row(
            (Ui.Star(), Ui.Button("Open dashboard", () => Open("overview"), accent: true)),
            (Ui.Auto, Ui.Button("Settings", () => Open("settings")).Also(b => b.Margin = new Thickness(8, 0, 0, 0))),
            (Ui.Auto, Ui.Button("Quit", () => { Close(); _quit(); }).Also(b => b.Margin = new Thickness(8, 0, 0, 0))));
        ((Button)buttons.Children[0]).HorizontalAlignment = HorizontalAlignment.Stretch;

        var content = Ui.V(14, _header, live, _spark, _body, buttons);
        var frame = new Border
        {
            Child = content,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(18),
            Margin = new Thickness(14),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.35 }
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Netora.Window");
        frame.SetResourceReference(Border.BorderBrushProperty, "Netora.CardStroke");
        Content = frame;

        Deactivated += (_, _) => { if (IsVisible) Close(); };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        Loaded += (_, _) => { _model.Live += OnLive; _model.DataChanged += Rebuild; Theme.Changed += Rebuild; Rebuild(); OnLive(); Place(); };
        Closed += (_, _) => { _model.Live -= OnLive; _model.DataChanged -= Rebuild; Theme.Changed -= Rebuild; LastClosed = DateTime.UtcNow; };
        SizeChanged += (_, _) => Place();
    }

    private void Open(string page)
    {
        Close();
        _openPage(page);
    }

    /// <summary>Bottom-right of the work area (above the taskbar), or top-right if the taskbar is at the top.</summary>
    private void Place()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth + 4;
        bool taskbarTop = wa.Top > 0 && wa.Bottom >= SystemParameters.PrimaryScreenHeight - 1;
        Top = taskbarTop ? wa.Top - 4 : wa.Bottom - ActualHeight + 4;
    }

    private void OnLive()
    {
        var s = _model.Last;
        var u = _model.Settings.Units;
        _down.Text = Ui.Rate(s?.Down ?? 0, u);
        _up.Text = Ui.Rate(s?.Up ?? 0, u);
        var h = _model.History;
        _spark.SetPoints(h.Count > 60 ? h.Skip(h.Count - 60).ToList() : h.ToList());
        if (_todayValue is not null) _todayValue.Text = Ui.Fmt(_model.Today.Total, u);
    }

    private TextBlock? _todayValue;

    private void Rebuild()
    {
        var u = _model.Settings.Units;
        var net = _model.Network;
        _header.Children.Clear();
        _header.Children.Add(Ui.Text("NETORA", 15, FontWeights.SemiBold));
        _header.Children.Add(new Border { Width = 12 });
        _header.Children.Add(Ui.Icon(Ui.NetworkGlyph(net.Kind), 14, Theme.SubText));
        _header.Children.Add(Ui.Sub("  " + net.Name, 13).Also(t => t.MaxWidth = 170));
        if (net.IsMetered) _header.Children.Add(Pill("Metered", Theme.Warn));
        if (_model.Last is { TunnelDown: > 0 } or { TunnelUp: > 0 }) _header.Children.Add(Pill("VPN", Theme.Up));

        _body.Children.Clear();
        var today = _model.Today;
        _todayValue = Ui.Text(Ui.Fmt(today.Total, u), 26, FontWeights.SemiBold);
        _body.Children.Add(Ui.Card(Ui.Row(
            (Ui.Star(), Ui.V(2, Ui.Sub("Today"), _todayValue)),
            (Ui.Auto, Ui.V(4,
                Ui.H(6, Ui.Icon(Ui.Glyphs.Down, 12, Theme.Down), Ui.Text(Ui.Fmt(today.Received, u), 13)),
                Ui.H(6, Ui.Icon(Ui.Glyphs.Up, 12, Theme.Up), Ui.Text(Ui.Fmt(today.Sent, u), 13))))), 12));

        if (_model.Plans.FirstOrDefault(p => p.Plan.Enabled) is { } plan)
        {
            _body.Children.Add(Ui.Card(Ui.V(6,
                Ui.Row((Ui.Star(), Ui.Text(plan.Plan.Name, 13, FontWeights.SemiBold)),
                       (Ui.Auto, Ui.Sub($"{Ui.Fmt(plan.Remaining, u)} left · {plan.WholeDaysLeft} d"))),
                Ui.Bar(plan.Percent / 100, Theme.ForPercent(plan.Percent, plan.Plan.WarningPercent, plan.Plan.CriticalPercent), 8),
                Ui.Sub($"{Ui.Fmt(plan.Used, u)} of {Ui.Fmt(plan.Plan.LimitBytes, u)} used ({Ui.Percent(plan.Percent)})")), 12).Gap(0)
                .Also(c => c.Margin = new Thickness(0, 10, 0, 0)));
        }

        var apps = Ui.V(6, Ui.Sub("Top apps today"));
        if (!_model.PerAppActive)
        {
            apps.Children.Add(Ui.Sub("Per-app usage needs administrator mode. Turn it on in Settings.", 12, wrap: true));
        }
        else if (_model.TopAppsToday.Count == 0)
        {
            apps.Children.Add(Ui.Sub("No app traffic recorded yet today."));
        }
        else
        {
            long max = Math.Max(1, _model.TopAppsToday[0].Traffic.Total);
            int i = 0;
            foreach (var a in _model.TopAppsToday.Take(5))
            {
                var color = Theme.MakeBrush(Theme.Palette[i++ % Theme.Palette.Length]);
                apps.Children.Add(Ui.V(3,
                    Ui.Row((Ui.Star(), Ui.Text(a.Name, 13)), (Ui.Auto, Ui.Sub(Ui.Fmt(a.Traffic.Total, u), 12))),
                    Ui.Bar(a.Traffic.Total / (double)max, color, 4)).Also(r => r.Margin = new Thickness(0, 4, 0, 0)));
            }
        }
        _body.Children.Add(apps.Also(a => a.Margin = new Thickness(0, 12, 0, 0)));

        var week = new BarChart { Height = 70, ShowAxis = false, Units = u };
        week.SetBars(_model.Last7Days.Select(d => (d.Day.ToString("ddd"), d.Day.ToString("D"), d.Traffic)).ToList());
        var weekTotal = _model.Last7Days.Aggregate(0L, (s, d) => s + d.Traffic.Total);
        _body.Children.Add(Ui.V(6,
            Ui.Row((Ui.Star(), Ui.Sub("Last 7 days")), (Ui.Auto, Ui.Sub(Ui.Fmt(weekTotal, u)))),
            week).Also(w => w.Margin = new Thickness(0, 12, 0, 0)));
    }

    private static Border Pill(string text, Brush brush) => new()
    {
        Margin = new Thickness(8, 0, 0, 0),
        Padding = new Thickness(6, 1, 6, 1),
        CornerRadius = new CornerRadius(8),
        BorderBrush = brush,
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = Ui.Text(text, 11, brush: brush)
    };
}
