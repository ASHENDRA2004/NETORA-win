using System.Diagnostics;
using Netora.Core;

namespace Netora.App.Services;

public sealed record AppRate(AppIdentity App, Traffic PerSecond, Traffic Interval);

public sealed record LiveSample(
    DateTimeOffset Time,
    double Down,
    double Up,
    double TunnelDown,
    double TunnelUp,
    Traffic Interval,
    NetworkInfo Network,
    IReadOnlyList<AppRate> Apps,
    IReadOnlyList<AppIdentity> BackgroundDownloaders);

/// <summary>Samples adapter counters (and, when elevated, per-process traffic) on a background thread, buffers the
/// deltas and flushes them to SQLite every 15 seconds. Events are raised on the sampler thread.</summary>
public sealed class MonitorService : IDisposable
{
    private readonly UsageStore _store;
    private readonly UsageRecorder _recorder;
    private readonly InterfaceAccountant _accountant = new();
    private readonly ProcessTrafficMonitor _etw = new();
    private readonly ProcessResolver _resolver = new();
    private readonly BackgroundDownloadDetector _background = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _stop;
    private volatile bool _networkDirty = true;
    private volatile int _intervalMs;

    public event Action<LiveSample>? Sampled;
    public event Action? Flushed;
    public event Action<NetworkInfo>? NetworkChanged;

    public NetworkInfo Network { get; private set; } = NetworkInfo.Offline;
    public bool PerAppActive => _etw.IsRunning;
    public string? PerAppError => _etw.Error;
    public Traffic Pending => _recorder.Pending;
    public static TimeSpan FlushInterval { get; } = TimeSpan.FromSeconds(15);

    public MonitorService(UsageStore store, int sampleSeconds)
    {
        _store = store;
        _recorder = new UsageRecorder(store);
        _intervalMs = Math.Clamp(sampleSeconds, 1, 10) * 1000;
    }

    public int SampleSeconds
    {
        get => _intervalMs / 1000;
        set { _intervalMs = Math.Clamp(value, 1, 10) * 1000; _wake.Set(); }
    }

    public void Start(bool perApp = true)
    {
        if (_thread is not null) return;
        if (perApp) _etw.Start();
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += OnAddressChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _thread = new Thread(Loop) { IsBackground = true, Name = "NETORA sampler", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    private void OnAddressChanged(object? sender, EventArgs e) { _networkDirty = true; _wake.Set(); }

    private void OnPowerModeChanged(object? sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume) { _networkDirty = true; _wake.Set(); }
        if (e.Mode == Microsoft.Win32.PowerModes.Suspend) FlushNow();
    }

    public void FlushNow()
    {
        try { _recorder.Flush(); } catch { /* disk errors retry on the next flush */ }
    }

    private void RefreshNetwork(DateTimeOffset now)
    {
        _networkDirty = false;
        var net = NetworkIdentity.Current();
        if (net.IsConnected) _store.UpsertNetwork(net, now);
        if (net != Network)
        {
            Network = net;
            NetworkChanged?.Invoke(net);
        }
    }

    private void Loop()
    {
        var clock = Stopwatch.StartNew();
        RefreshNetwork(DateTimeOffset.Now);
        _accountant.Account(InterfaceReader.Read(), 0); // baseline
        _etw.Drain();
        double last = clock.Elapsed.TotalSeconds;
        double lastFlush = last;
        int tick = 0;
        while (!_stop)
        {
            _wake.WaitOne(_intervalMs);
            if (_stop) break;
            try
            {
                var now = DateTimeOffset.Now;
                double t = clock.Elapsed.TotalSeconds;
                double elapsed = Math.Max(0.05, t - last);
                if (elapsed < 0.5 && !_networkDirty) continue; // woken early with nothing to do
                last = t;
                if (_networkDirty || tick % 15 == 0) RefreshNetwork(now);
                tick++;

                var result = _accountant.Account(InterfaceReader.Read(), elapsed);
                var network = Network;
                string networkKey = network.IsConnected ? network.Key : "local:Local network";
                _recorder.AddNetwork(now, networkKey, result.Physical);

                var apps = new List<AppRate>();
                var flagged = new List<AppIdentity>();
                if (_etw.IsRunning)
                {
                    var byApp = new Dictionary<string, (AppIdentity App, Traffic Traffic)>();
                    foreach (var (pid, bytes) in _etw.Drain())
                    {
                        var app = _resolver.Resolve(pid);
                        var cur = byApp.GetValueOrDefault(app.Key, (app, Traffic.Zero));
                        byApp[app.Key] = (cur.App, cur.Traffic + new Traffic(bytes.Rx, bytes.Tx));
                    }
                    foreach (var (_, (app, traffic)) in byApp)
                    {
                        _recorder.AddApp(now, app, networkKey, traffic);
                        apps.Add(new AppRate(app, new Traffic((long)(traffic.Received / elapsed), (long)(traffic.Sent / elapsed)), traffic));
                    }
                    apps.Sort((a, b) => b.PerSecond.Total.CompareTo(a.PerSecond.Total));
                    string? foreground = null;
                    int fg = Native.ForegroundProcessId();
                    if (fg > 0) foreground = _resolver.Resolve(fg).Key;
                    var keys = _background.Add(now, byApp.ToDictionary(p => p.Key, p => p.Value.Traffic.Received), foreground);
                    foreach (var k in keys)
                        if (byApp.TryGetValue(k, out var hit)) flagged.Add(hit.App);
                    if (tick % 600 == 0) _resolver.Trim();
                }

                Sampled?.Invoke(new LiveSample(now,
                    result.Physical.Received / elapsed, result.Physical.Sent / elapsed,
                    result.Tunnel.Received / elapsed, result.Tunnel.Sent / elapsed,
                    result.Physical, network, apps, flagged));

                if (t - lastFlush >= FlushInterval.TotalSeconds)
                {
                    lastFlush = t;
                    FlushNow();
                    Flushed?.Invoke();
                }
            }
            catch (Exception e)
            {
                Trace.WriteLine("NETORA sampler error: " + e);
            }
        }
        FlushNow();
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= OnAddressChanged;
        Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _thread?.Join(TimeSpan.FromSeconds(3));
        _etw.Dispose();
        FlushNow();
    }
}
