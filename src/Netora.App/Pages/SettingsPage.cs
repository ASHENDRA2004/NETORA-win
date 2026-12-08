using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.Win32;
using Netora.App.Services;
using Netora.Core;

namespace Netora.App.Pages;

public sealed class SettingsPage : PageBase
{
    public SettingsPage(AppModel model, App app) : base(model, app) { }

    protected override void OnData() { }

    private Settings S => Model.Settings;

    private void Changed()
    {
        S.Save();
        AppHost.SettingsChanged();
    }

    protected override void Build()
    {
        Root.Children.Clear();
        Header("Settings");

        Add(Section("General",
            Item("Units", "Decimal matches Windows Settings and most providers (1 GB = 1,000,000,000 bytes).",
                Ui.Combo(new[] { ("Decimal (KB, MB, GB)", UnitStyle.Decimal), ("Binary (KiB, MiB, GiB)", UnitStyle.Binary) }, S.Units,
                         v => { S.Units = v; Changed(); }, 220)),
            Item("Theme", null,
                Ui.Combo(new[] { ("Use Windows setting", ThemeChoice.System), ("Light", ThemeChoice.Light), ("Dark", ThemeChoice.Dark) }, S.Theme,
                         v => { S.Theme = v; Changed(); }, 220)),
            Item("Week starts on", null,
                Ui.Combo(new[] { ("Monday", DayOfWeek.Monday), ("Sunday", DayOfWeek.Sunday), ("Saturday", DayOfWeek.Saturday) }, S.FirstDayOfWeek,
                         v => { S.FirstDayOfWeek = v; Changed(); }, 220)),
            Item("Update speed every", "Longer intervals use slightly less energy. Totals are exact either way.",
                Ui.Combo(new[] { ("1 second", 1), ("2 seconds", 2), ("5 seconds", 5) }, S.SampleSeconds,
                         v => { S.SampleSeconds = v; Changed(); }, 220)),
            Item("Floating speed meter", "A small always-on-top ↓/↑ readout you can drag anywhere.",
                Ui.Check("Show", S.ShowSpeedMeter, v => { S.ShowSpeedMeter = v; Changed(); }))));

        bool elevated = Model.IsElevated;
        var perAppStatus = Model.PerAppActive
            ? Ui.Text("On — recording per-app usage", 13.5, brush: Theme.Ok)
            : Ui.Text(elevated ? $"Could not start: {Model.PerAppError}" : "Off — NETORA is running without administrator rights", 13.5, brush: Theme.Warn, wrap: true);
        Add(Section("Per-app usage",
            Ui.Sub("Windows only lets administrators see which program uses the network (the same data Resource Monitor shows). " +
                   "Total usage is always recorded; per-app usage is recorded while NETORA runs as administrator.", 12.5, wrap: true),
            perAppStatus,
            elevated ? null : Ui.Button("Restart as administrator", AppHost.RestartElevated, accent: true).Also(b => b.HorizontalAlignment = HorizontalAlignment.Left)));

        var startup = Ui.Check("Start NETORA when I sign in", StartupManager.IsEnabled, v =>
        {
            if (v) StartupManager.SetRunKey(true);
            else { StartupManager.SetRunKey(false); if (elevated) StartupManager.SetElevatedTask(false); }
            Build();
        });
        UIElement? elevatedStartup = null;
        if (elevated)
            elevatedStartup = Ui.Check("Start with administrator rights (per-app usage from sign-in, no prompt)", StartupManager.ElevatedTaskExists, v =>
            {
                if (v && StartupManager.SetElevatedTask(true)) StartupManager.SetRunKey(false);
                else if (!v) { StartupManager.SetElevatedTask(false); StartupManager.SetRunKey(true); }
                Build();
            });
        Add(Section("Startup", startup, elevatedStartup,
            elevated ? null : Ui.Sub("To start with per-app usage at sign-in, restart as administrator first; this option then appears here.", 12, wrap: true)));

        Add(Section("Notifications",
            Ui.Check("Show notifications", S.Notifications, v => { S.Notifications = v; Changed(); }),
            Ui.Check("Weekly report (Monday 08:00, or at next start if the PC was off)", S.WeeklyReport, v => { S.WeeklyReport = v; Changed(); }),
            Ui.Check("Monthly report (1st of the month)", S.MonthlyReport, v => { S.MonthlyReport = v; Changed(); }),
            Ui.Check("Unusually high daily usage", S.UnusualUsageAlerts, v => { S.UnusualUsageAlerts = v; Changed(); }),
            Ui.Check("Apps downloading heavily in the background", S.BackgroundDownloadAlerts, v => { S.BackgroundDownloadAlerts = v; Changed(); }),
            Ui.Sub("Data plan alerts (50/75/90/100 % and your own thresholds) are set per plan on the Data plans page.", 12, wrap: true),
            Ui.Button("Send a test notification", () => AppHost.Notify("NETORA", "Notifications are working."))
                .Also(b => b.HorizontalAlignment = HorizontalAlignment.Left)));

        var first = Model.Store.FirstRecord();
        Add(Section("Data",
            Item("Keep history for", "Older data is deleted automatically.",
                Ui.Combo(new[] { ("Forever", 0), ("90 days", 90), ("180 days", 180), ("1 year", 365), ("2 years", 730) }, S.RetentionDays,
                         v => { S.RetentionDays = v; Changed(); Model.ApplyRetention(); }, 220)),
            Ui.Sub($"History since {(first is null ? "—" : first.Value.ToLocalTime().ToString("D"))} · stored at {Model.Store.Path}", 12, wrap: true),
            Ui.H(8,
                Ui.Button("Export all history (CSV)", ExportHistory, glyph: Ui.Glyphs.Export),
                Ui.Button("Open data folder", () => StartupManager.OpenFolder(Settings.DataDirectory)),
                Ui.Button("Delete all data…", DeleteAll, glyph: Ui.Glyphs.Delete))));

        var link = new Hyperlink(new Run("github.com/ASHENDRA2004/NETORA-win"));
        link.Click += (_, _) => StartupManager.OpenUrl("https://github.com/ASHENDRA2004/NETORA-win");
        var linkText = new TextBlock(link) { FontSize = 13 };
        string version = typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        Add(Section("About",
            Ui.Text($"NETORA {version} for Windows", 14, FontWeights.SemiBold),
            Ui.Sub("Free and open source (MIT License). NETORA makes no network requests of its own: no account, analytics, ads or telemetry. " +
                   "It reads byte counters only — never packet contents, websites, passwords or messages.", 12.5, wrap: true),
            linkText));
    }

    private static UIElement Section(string title, params UIElement?[] items)
    {
        var all = new List<UIElement?> { Ui.Section(title) };
        all.AddRange(items);
        return Ui.Card(Ui.V(12, all.ToArray()), 20);
    }

    private static UIElement Item(string label, string? hint, UIElement control) =>
        Ui.Row((Ui.Star(), Ui.V(2, Ui.Text(label, 13.5), hint is null ? null : Ui.Sub(hint, 12, wrap: true)).Also(v => v.Margin = new Thickness(0, 0, 24, 0))),
               (Ui.Auto, control));

    private void ExportHistory()
    {
        var dlg = new SaveFileDialog { FileName = "NETORA history", DefaultExt = ".csv", Filter = "CSV file (*.csv)|*.csv" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        File.WriteAllText(dlg.FileName, ReportExporter.HistoryCsv(Model.Store, Zone));
    }

    private void DeleteAll()
    {
        if (!Confirm("Delete all recorded usage, networks and alert history? Data plans and settings are kept. This cannot be undone.")) return;
        Model.Monitor?.FlushNow();
        Model.Store.DeleteAll();
        Model.Refresh();
        Build();
    }
}
