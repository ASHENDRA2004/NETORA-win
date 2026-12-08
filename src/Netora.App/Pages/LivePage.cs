using System.Windows;
using System.Windows.Controls;
using Netora.App.Charts;
using Netora.Core;

namespace Netora.App.Pages;

public sealed class LivePage : PageBase
{
    private readonly LineChart _chart = new() { Height = 300, Capacity = AppModel.HistoryCapacity };
    private readonly TextBlock _down = Ui.Text("", 30, FontWeights.SemiBold, Theme.Down);
    private readonly TextBlock _up = Ui.Text("", 30, FontWeights.SemiBold, Theme.Up);
    private readonly TextBlock _session = Ui.Text("", 26, FontWeights.SemiBold);
    private readonly TextBlock _sessionDetail = Ui.Sub("");
    private readonly TextBlock _vpn = Ui.Sub("", 12.5, wrap: true);
    private readonly StackPanel _apps = new();

    public LivePage(AppModel model, App app) : base(model, app) { }

    protected override void Build()
    {
        Root.Children.Clear();
        _chart.Units = Units;
        var net = Model.Network;
        Header("Live monitor", null, $"Sampling every {Model.Settings.SampleSeconds} s · {net.Name} ({net.Kind}){(net.IsMetered ? " · metered" : "")}");
        Add(Ui.Tiles(3,
            Ui.Card(Ui.V(4, Ui.H(6, Ui.Icon(Ui.Glyphs.Down, 13, Theme.Down), Ui.Sub("Download")), _down)),
            Ui.Card(Ui.V(4, Ui.H(6, Ui.Icon(Ui.Glyphs.Up, 13, Theme.Up), Ui.Sub("Upload")), _up)),
            Ui.Card(Ui.V(4, Ui.Sub("This session"), _session, _sessionDetail))));
        Add(Ui.Card(Ui.V(12,
            Ui.Row((Ui.Star(), Ui.Section("Last 10 minutes")),
                   (Ui.Auto, Ui.H(14, OverviewPage.Legend("Download", Theme.Down), OverviewPage.Legend("Upload", Theme.Up)))),
            _chart, _vpn)));

        if (!Model.PerAppActive)
            Add(Ui.Banner("Live per-app speeds need administrator rights (Windows only lets administrators read per-process network activity).",
                          Model.IsElevated ? null : "Restart as administrator", Model.IsElevated ? null : (Action)AppHost.RestartElevated));
        Add(Ui.Card(Ui.V(10, Ui.Section("Applications right now"), _apps)));
    }

    protected override void OnData() { } // the live page is driven by OnLive

    protected override void OnLive()
    {
        var s = Model.Last;
        _down.Text = Ui.Rate(s?.Down ?? 0, Units);
        _up.Text = Ui.Rate(s?.Up ?? 0, Units);
        _session.Text = Ui.Fmt(Model.Session.Total, Units);
        _sessionDetail.Text = $"↓ {Ui.Fmt(Model.Session.Received, Units)}   ↑ {Ui.Fmt(Model.Session.Sent, Units)}";
        _chart.SetPoints(Model.History.ToList());
        _vpn.Text = s is { TunnelDown: > 0 } or { TunnelUp: > 0 }
            ? $"VPN tunnel: ↓ {Ui.Rate(s!.TunnelDown, Units)}  ↑ {Ui.Rate(s.TunnelUp, Units)} — shown for information; this traffic is already counted on your physical adapter."
            : "";
        _vpn.Visibility = _vpn.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        _apps.Children.Clear();
        var apps = s?.Apps.Where(a => a.PerSecond.Total > 0).Take(10).ToList() ?? new List<Services.AppRate>();
        if (apps.Count == 0)
        {
            _apps.Children.Add(Ui.Sub(Model.PerAppActive ? "No app is using the network right now." : "Not available without administrator rights."));
            return;
        }
        _apps.Children.Add(Ui.Row((Ui.Star(), Ui.Sub("Application")), (Ui.Px(130), Ui.Sub("Download")), (Ui.Px(130), Ui.Sub("Upload")))
            .Also(r => r.Margin = new Thickness(0, 4, 0, 0)));
        foreach (var a in apps)
        {
            _apps.Children.Add(Ui.Row(
                (Ui.Star(), Ui.Text(a.App.Name, 13.5)),
                (Ui.Px(130), Ui.Text(Ui.Rate(a.PerSecond.Received, Units), 13.5, brush: Theme.Down)),
                (Ui.Px(130), Ui.Text(Ui.Rate(a.PerSecond.Sent, Units), 13.5, brush: Theme.Up))).Also(r => r.Margin = new Thickness(0, 6, 0, 0)));
        }
    }
}
