using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Netora.App.Views;

/// <summary>A small always-on-top meter showing live ↓/↑ speed — Windows' stand-in for menu bar text.
/// Drag it anywhere; right-click to hide.</summary>
public sealed class SpeedMeterWindow : Window
{
    private readonly AppModel _model;
    private readonly TextBlock _down = Ui.Text("", 12.5, FontWeights.SemiBold);
    private readonly TextBlock _up = Ui.Text("", 12.5, FontWeights.SemiBold);

    public SpeedMeterWindow(AppModel model, Action<string> openPage, Action hide)
    {
        _model = model;
        Style = new Style(typeof(Window));
        Title = "NETORA speed meter";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        _down.MinWidth = 78;
        _up.MinWidth = 78;

        var row = Ui.H(6, Ui.Icon(Ui.Glyphs.Down, 11, Theme.Down), _down, Ui.Icon(Ui.Glyphs.Up, 11, Theme.Up), _up);
        var frame = new Border
        {
            Child = row,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 4, 10, 4),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.SizeAll,
            ToolTip = "NETORA · drag to move · right-click for options"
        };
        frame.SetResourceReference(Border.BackgroundProperty, "Netora.Window");
        frame.SetResourceReference(Border.BorderBrushProperty, "Netora.CardStroke");
        Content = frame;

        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Open dashboard", () => openPage("overview")));
        menu.Items.Add(MenuItem("Live monitor", () => openPage("live")));
        menu.Items.Add(MenuItem("Hide speed meter", hide));
        frame.ContextMenu = menu;
        frame.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { openPage("live"); return; }
            if (e.ButtonState != MouseButtonState.Pressed) return;
            DragMove(); // returns when the mouse is released
            SavePosition();
        };

        WindowStartupLocation = WindowStartupLocation.Manual;
        var wa = SystemParameters.WorkArea;
        Left = model.Settings.SpeedMeterLeft ?? wa.Right - 220;
        Top = model.Settings.SpeedMeterTop ?? wa.Bottom - 44;
        Loaded += (_, _) => { _model.Live += Update; Update(); KeepOnScreen(); };
        Closed += (_, _) => _model.Live -= Update;
    }

    private static MenuItem MenuItem(string header, Action action)
    {
        var m = new MenuItem { Header = header };
        m.Click += (_, _) => action();
        return m;
    }

    private void Update()
    {
        var s = _model.Last;
        var u = _model.Settings.Units;
        _down.Text = Ui.Rate(s?.Down ?? 0, u);
        _up.Text = Ui.Rate(s?.Up ?? 0, u);
    }

    private void KeepOnScreen()
    {
        double l = SystemParameters.VirtualScreenLeft, t = SystemParameters.VirtualScreenTop;
        double r = l + SystemParameters.VirtualScreenWidth, b = t + SystemParameters.VirtualScreenHeight;
        if (Left < l || Left + ActualWidth > r || Top < t || Top + ActualHeight > b)
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - ActualWidth - 16;
            Top = wa.Bottom - ActualHeight - 16;
        }
    }

    private void SavePosition()
    {
        _model.Settings.SpeedMeterLeft = Left;
        _model.Settings.SpeedMeterTop = Top;
        _model.Settings.Save();
    }
}
