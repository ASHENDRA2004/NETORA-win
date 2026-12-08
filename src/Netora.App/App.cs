using System.Windows;
using System.Windows.Threading;
using Netora.App.Services;
using Netora.App.Views;
using Netora.Core;

namespace Netora.App;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        int Arg(string name) => Array.IndexOf(args, name);

        if (Arg("--selftest") is int st and >= 0)
            return SelfTest.Run(st + 1 < args.Length ? args[st + 1] : "selftest.json");

        if (Arg("--wait-for") is int wf and >= 0 && wf + 1 < args.Length && int.TryParse(args[wf + 1], out var pid))
        {
            // Restarted elevated: let the previous copy exit first.
            try { using var p = System.Diagnostics.Process.GetProcessById(pid); p.WaitForExit(10_000); } catch { }
        }

        if (Arg("--screenshots") is int ss and >= 0)
        {
            var dir = ss + 1 < args.Length ? args[ss + 1] : "shots";
            var shotApp = new App(screenshotDir: dir);
            return shotApp.Run();
        }

        using var instance = SingleInstance.TryAcquire(TimeSpan.FromSeconds(Arg("--wait-for") >= 0 ? 10 : 0));
        if (instance is null) return 0; // the running copy will open its dashboard

        var app = new App(background: Arg("--background") >= 0, instance: instance);
        return app.Run();
    }
}

public sealed class App : Application
{
    private readonly bool _background;
    private readonly string? _screenshotDir;
    private readonly SingleInstance? _instance;
    private Settings _settings = null!;
    private UsageStore _store = null!;
    private MonitorService? _monitor;
    private AppModel _model = null!;
    private TrayIcon? _tray;
    private DashboardWindow? _dashboard;
    private FlyoutWindow? _flyout;
    private SpeedMeterWindow? _meter;
    private DispatcherTimer? _housekeeping;

    public App(bool background = false, string? screenshotDir = null, SingleInstance? instance = null)
    {
        _background = background;
        _screenshotDir = screenshotDir;
        _instance = instance;
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnUnhandled;
    }

    public AppModel Model => _model;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (_screenshotDir is not null)
        {
            _ = Screenshots.RunAsync(this, _screenshotDir);
            return;
        }

        _settings = Settings.Load();
        Theme.Apply(this, _settings.Theme);
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _store = new UsageStore(System.IO.Path.Combine(Settings.DataDirectory, "netora.db"));
        _monitor = new MonitorService(_store, _settings.SampleSeconds);
        _model = new AppModel(_settings, _store, _monitor);
        _monitor.Start();

        _tray = new TrayIcon(_model, ToggleFlyout, OpenDashboard, ToggleSpeedMeter, Quit);
        _model.Live += () => _tray?.Update();
        _model.AlertRaised += OnAlert;
        _instance?.OnShowRequested(() => Dispatcher.InvokeAsync(() => OpenDashboard("overview")));

        _housekeeping = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        _housekeeping.Tick += (_, _) => _model.ApplyRetention();
        _housekeeping.Start();
        _model.ApplyRetention();

        if (_settings.ShowSpeedMeter) ShowSpeedMeter(true);
        if (!_settings.OnboardingDone)
        {
            _settings.OnboardingDone = true;
            _settings.Save();
            OpenDashboard("overview");
            _tray.Notify("NETORA is running", "Find it in the notification area (click ^ on the taskbar if it's hidden). Drag the icon onto the taskbar to keep it visible.");
        }
        else if (!_background)
        {
            OpenDashboard("overview");
        }
    }

    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
            Dispatcher.InvokeAsync(() => { if (_settings.Theme == ThemeChoice.System) Theme.Apply(this, ThemeChoice.System); _tray?.Update(); });
    }

    private void OnAlert(Alert a)
    {
        if (!_settings.Notifications || _tray is null) return;
        Action? click = a.Kind switch
        {
            AlertKind.ReportReady => () => OpenDashboard("reports"),
            AlertKind.PlanThreshold or AlertKind.PlanExceeded or AlertKind.DailyLimit => () => OpenDashboard("plans"),
            AlertKind.BackgroundDownload => () => OpenDashboard("live"),
            _ => () => OpenDashboard("overview")
        };
        _tray.Notify(a.Title, a.Message, click);
    }

    public void Notify(string title, string message) => _tray?.Notify(title, message);

    private void ToggleFlyout()
    {
        if (_flyout is not null) { _flyout.Close(); return; }
        // Clicking the tray icon while the flyout is open first deactivates (closes) it; don't reopen immediately.
        if (DateTime.UtcNow - FlyoutWindow.LastClosed < TimeSpan.FromMilliseconds(350)) return;
        _model.Refresh();
        _flyout = new FlyoutWindow(_model, OpenDashboard, Quit);
        _flyout.Closed += (_, _) => _flyout = null;
        _flyout.Show();
        _flyout.Activate();
    }

    public void OpenDashboard(string page)
    {
        if (_dashboard is null)
        {
            _dashboard = new DashboardWindow(_model, this);
            _dashboard.Closed += (_, _) => _dashboard = null;
            _dashboard.Show();
        }
        if (_dashboard.WindowState == WindowState.Minimized) _dashboard.WindowState = WindowState.Normal;
        _dashboard.Select(page);
        _dashboard.Activate();
    }

    private void ToggleSpeedMeter()
    {
        _settings.ShowSpeedMeter = !_settings.ShowSpeedMeter;
        _settings.Save();
        ShowSpeedMeter(_settings.ShowSpeedMeter);
    }

    private void ShowSpeedMeter(bool show)
    {
        if (show && _meter is null)
        {
            _meter = new SpeedMeterWindow(_model, OpenDashboard, () => { _settings.ShowSpeedMeter = false; _settings.Save(); ShowSpeedMeter(false); });
            _meter.Closed += (_, _) => _meter = null;
            _meter.Show();
        }
        else if (!show) _meter?.Close();
    }

    /// <summary>Called by the Settings page after any change.</summary>
    public void SettingsChanged()
    {
        Theme.Apply(this, _settings.Theme);
        if (_monitor is not null) _monitor.SampleSeconds = _settings.SampleSeconds;
        ShowSpeedMeter(_settings.ShowSpeedMeter);
        _model.Refresh();
        _tray?.Update();
    }

    public void RestartElevated()
    {
        if (!StartupManager.RestartElevated()) return; // UAC prompt declined
        Quit();
    }

    public void Quit()
    {
        _flyout?.Close();
        _meter?.Close();
        _dashboard?.Close();
        _housekeeping?.Stop();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _monitor?.Dispose();
        _tray?.Dispose();
        _store?.Dispose();
        Shutdown();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _monitor?.FlushNow();
        base.OnSessionEnding(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Settings.DataDirectory);
            File.AppendAllText(System.IO.Path.Combine(Settings.DataDirectory, "error.log"), $"{DateTime.Now:o} {e.Exception}\n\n");
        }
        catch { }
        if (_screenshotDir is not null) { e.Handled = false; return; }
        e.Handled = true; // keep monitoring; the error is logged
    }

    // Used by screenshot mode.
    internal void InitDemo(Settings settings, UsageStore store)
    {
        _settings = settings;
        _store = store;
        _model = new AppModel(settings, store, null, demoMode: true);
    }
}
