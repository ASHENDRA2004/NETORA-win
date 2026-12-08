namespace Netora.Core;

/// <summary>Buffers per-interval deltas in memory and writes them to the store in batches, so the disk is touched
/// every few seconds rather than every sample.</summary>
public sealed class UsageRecorder
{
    private readonly UsageStore _store;
    private readonly object _gate = new();
    private Dictionary<(long, string), Traffic> _network = new();
    private Dictionary<(long, string, string), Traffic> _apps = new();
    private readonly HashSet<string> _knownApps = new();

    public UsageRecorder(UsageStore store) => _store = store;

    /// <summary>Traffic recorded since the last flush (not yet in the database).</summary>
    public Traffic Pending { get; private set; }

    public void AddNetwork(DateTimeOffset at, string networkKey, Traffic delta)
    {
        if (delta.IsZero) return;
        lock (_gate)
        {
            var k = (Buckets.Start(at), networkKey);
            _network[k] = _network.GetValueOrDefault(k) + delta;
            Pending += delta;
        }
    }

    public void AddApp(DateTimeOffset at, AppIdentity app, string networkKey, Traffic delta)
    {
        if (delta.IsZero) return;
        lock (_gate)
        {
            if (_knownApps.Add(app.Key + "|" + app.Name)) _store.UpsertApp(app);
            var k = (Buckets.Start(at), app.Key, networkKey);
            _apps[k] = _apps.GetValueOrDefault(k) + delta;
        }
    }

    public void Flush()
    {
        Dictionary<(long, string), Traffic> net;
        Dictionary<(long, string, string), Traffic> apps;
        lock (_gate)
        {
            if (_network.Count == 0 && _apps.Count == 0) return;
            net = _network; apps = _apps;
            _network = new(); _apps = new();
            Pending = Traffic.Zero;
        }
        _store.Accumulate(
            net.Select(p => new UsageStore.NetworkDelta(p.Key.Item1, p.Key.Item2, p.Value)).ToList(),
            apps.Select(p => new UsageStore.AppDelta(p.Key.Item1, p.Key.Item2, p.Key.Item3, p.Value)).ToList());
    }
}
