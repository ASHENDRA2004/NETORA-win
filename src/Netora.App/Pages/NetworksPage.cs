using System.Windows;
using System.Windows.Controls;
using Netora.App.Charts;
using Netora.App.Views;
using Netora.Core;

namespace Netora.App.Pages;

public sealed class NetworksPage : PageBase
{
    public NetworksPage(AppModel model, App app) : base(model, app) { }

    protected override void Build()
    {
        Root.Children.Clear();
        Header("Networks", null, "Every Wi-Fi, Ethernet and cellular network NETORA has seen, with its own history.");
        var now = DateTimeOffset.Now;
        var nets = Model.Store.Networks();
        if (nets.Count == 0)
        {
            Add(Ui.Card(Ui.Sub("No networks recorded yet. They appear here as soon as NETORA sees traffic.", 13)));
            return;
        }
        var fd = Model.Settings.FirstDayOfWeek;
        var today = Periods.Range(PeriodKind.Today, now, Zone, fd);
        var week = Periods.Range(PeriodKind.ThisWeek, now, Zone, fd);
        var month = Periods.Range(PeriodKind.ThisMonth, now, Zone, fd);
        var last30 = Periods.Range(PeriodKind.Last30Days, now, Zone, fd);
        var plans = Model.Store.Plans();
        foreach (var n in nets)
        {
            var keys = new[] { n.Key };
            bool connected = n.Key == Model.Network.Key;
            var chart = new BarChart { Height = 90, ShowAxis = false, Units = Units };
            chart.SetBars(Aggregation.ByDay(Model.Store.BucketTotals(last30, keys), last30, Zone)
                .Select(d => (d.Day.ToString("d MMM"), d.Day.ToString("D"), d.Traffic)).ToList());
            var linked = plans.Where(p => p.NetworkKeys.Contains(n.Key)).Select(p => p.Name).ToList();

            var title = Ui.H(10, Ui.Icon(Ui.NetworkGlyph(n.Kind), 18), Ui.Text(n.DisplayName, 16, FontWeights.SemiBold),
                             connected ? Ui.Text("Connected", 12, brush: Theme.Ok) : null);
            var meta = Ui.Sub($"{n.Kind} · last connected {(connected ? "now" : n.LastSeen.ToLocalTime().ToString("g"))}" +
                              (n.CustomName is null ? "" : $" · Windows name: {n.Name}") +
                              (linked.Count > 0 ? $" · plans: {string.Join(", ", linked)}" : ""), 12.5);
            var buttons = Ui.H(8,
                Ui.Button("Rename", () => Rename(n), glyph: Ui.Glyphs.Edit),
                Ui.Button("Remove", () => Remove(n), glyph: Ui.Glyphs.Delete));
            var totals = Ui.Tiles(3,
                Mini("Today", Model.Store.Total(today, keys)),
                Mini("This week", Model.Store.Total(week, keys)),
                Mini("This month", Model.Store.Total(month, keys)));
            Add(Ui.Card(Ui.V(12,
                Ui.Row((Ui.Star(), Ui.V(4, title, meta)), (Ui.Auto, buttons)),
                totals,
                Ui.Sub("Last 30 days", 12),
                chart)));
        }
    }

    private UIElement Mini(string caption, Traffic t) =>
        Ui.V(2, Ui.Sub(caption), Ui.Text(Ui.Fmt(t.Total, Units), 18, FontWeights.SemiBold), Ui.Sub($"↓ {Ui.Fmt(t.Received, Units)}  ↑ {Ui.Fmt(t.Sent, Units)}", 11.5));

    private void Rename(NetworkRecord n)
    {
        var name = InputDialog.Ask(Window.GetWindow(this), "Rename network", $"A name for “{n.Name}” (leave empty to use the Windows name):", n.CustomName ?? "");
        if (name is null) return;
        Model.Store.RenameNetwork(n.Key, name);
        Build();
    }

    private void Remove(NetworkRecord n)
    {
        if (!Confirm($"Remove “{n.DisplayName}” and all of its history? This cannot be undone.")) return;
        Model.Store.DeleteNetwork(n.Key);
        Model.Refresh();
        Build();
    }
}
