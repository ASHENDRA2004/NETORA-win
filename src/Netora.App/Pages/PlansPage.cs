using System.Windows;
using System.Windows.Controls;
using Netora.App.Charts;
using Netora.App.Views;
using Netora.Core;

namespace Netora.App.Pages;

public sealed class PlansPage : PageBase
{
    public PlansPage(AppModel model, App app) : base(model, app) { }

    protected override void Build()
    {
        Root.Children.Clear();
        Header("Data plans", Ui.Button("Add plan", AddPlan, accent: true, glyph: Ui.Glyphs.Add),
               "Track a monthly allowance, get alerts before you run out, and see if you're on pace.");
        if (Model.Plans.Count == 0)
        {
            Add(Ui.Card(Ui.V(8,
                Ui.Section("No data plans yet"),
                Ui.Sub("Add your internet package (for example 50 GB resetting on the 1st). NETORA warns you at 50, 75, 90 and 100 % " +
                       "and estimates when you will run out. A plan can cover all networks or only some, such as your phone hotspot.", 13, wrap: true))));
            return;
        }
        var names = Model.Store.Networks().ToDictionary(n => n.Key, n => n.DisplayName);
        foreach (var s in Model.Plans) Add(PlanCard(s, names));
        Add(Ui.Sub("Forecasts are estimates based on your average so far in this cycle.", 12));
    }

    private UIElement PlanCard(PlanStatus s, IReadOnlyDictionary<string, string> names)
    {
        var p = s.Plan;
        var u = Units;
        var brush = Theme.ForPercent(s.Percent, p.WarningPercent, p.CriticalPercent);
        var ring = new RingChart { Width = 120, Height = 120, Percent = s.Percent, Fill = brush };
        string scope = p.NetworkKeys.Count == 0 ? "All networks" : string.Join(", ", p.NetworkKeys.Select(k => names.GetValueOrDefault(k, k)));
        string cycle = $"{s.Cycle.Start.ToLocalTime():d MMM} – {s.Cycle.End.AddSeconds(-1).ToLocalTime():d MMM}";

        string pace;
        if (s.IsExceeded) pace = "Allowance used up";
        else if (s.EstimatedExhaustion is DateTimeOffset ex) pace = $"Runs out around {ex.ToLocalTime():d MMM}";
        else pace = "On track to last the cycle";
        var paceBrush = s.IsExceeded || s.EstimatedExhaustion is not null ? Theme.Warn : Theme.Ok;

        var stats = Ui.Tiles(4,
            Stat("Used", $"{Ui.Fmt(s.Used, u)}", $"of {Ui.Fmt(p.LimitBytes, u)}"),
            Stat("Remaining", Ui.Fmt(s.Remaining, u), $"{s.WholeDaysLeft} days left"),
            Stat("Can use per day", Ui.Fmt(s.RecommendedPerDay, u), "to finish on the limit"),
            Stat("Average per day", Ui.Fmt(s.AveragePerDay, u), $"projected {Ui.Fmt(s.ProjectedTotal, u)}"));

        var today = p.DailyLimitBytes is long dl
            ? Ui.V(4, Ui.Row((Ui.Star(), Ui.Sub($"Today {Ui.Fmt(s.UsedToday, u)} of {Ui.Fmt(dl, u)} daily limit")), (Ui.Auto, Ui.Sub(Ui.Percent(s.UsedToday * 100.0 / dl)))),
                       Ui.Bar(s.UsedToday / (double)dl, Theme.ForPercent(s.UsedToday * 100.0 / dl), 6))
            : (UIElement)Ui.Sub($"Today {Ui.Fmt(s.UsedToday, u)}");

        var head = Ui.Row(
            (Ui.Star(), Ui.V(4,
                Ui.H(10, Ui.Text(p.Name, 18, FontWeights.SemiBold), p.Enabled ? null : Ui.Sub("(paused)")),
                Ui.Sub($"{scope} · cycle {cycle} · resets on day {p.ResetDay}", 12.5),
                Ui.H(6, Ui.Icon(Ui.Glyphs.Info, 13, paceBrush), Ui.Text(pace, 13.5, brush: paceBrush)))),
            (Ui.Auto, Ui.H(8,
                Ui.Button("Edit", () => EditPlan(p), glyph: Ui.Glyphs.Edit),
                Ui.Button("Delete", () => DeletePlan(p), glyph: Ui.Glyphs.Delete))));

        return Ui.Card(Ui.Row(
            (Ui.Auto, ring),
            (Ui.Star(), Ui.V(14, head, stats, today).Also(v => v.Margin = new Thickness(24, 0, 0, 0)))));
    }

    private static UIElement Stat(string caption, string value, string detail) =>
        Ui.V(2, Ui.Sub(caption), Ui.Text(value, 17, FontWeights.SemiBold), Ui.Sub(detail, 11.5));

    private void AddPlan()
    {
        var plan = new DataPlan();
        if (!PlanEditorWindow.Edit(Window.GetWindow(this), plan, Model.Store.Networks(), Units)) return;
        Model.Store.SavePlan(plan);
        Model.Refresh();
    }

    private void EditPlan(DataPlan p)
    {
        if (!PlanEditorWindow.Edit(Window.GetWindow(this), p, Model.Store.Networks(), Units)) return;
        Model.Store.SavePlan(p);
        Model.Refresh();
    }

    private void DeletePlan(DataPlan p)
    {
        if (!Confirm($"Delete the plan “{p.Name}”? Your usage history is kept.")) return;
        Model.Store.DeletePlan(p.Id);
        Model.Refresh();
    }
}
