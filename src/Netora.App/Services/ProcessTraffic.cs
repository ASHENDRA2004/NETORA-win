using System.Diagnostics;
using System.Net;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Session;
using Netora.Core;

namespace Netora.App.Services;

/// <summary>Per-process TCP/UDP byte counts from the Windows kernel network trace provider (ETW). This is the same
/// source Resource Monitor uses. Windows only allows it for administrators, so it runs only when NETORA is elevated.
/// Only sizes and process IDs are read — never packet contents or addresses beyond the loopback check.</summary>
public sealed class ProcessTrafficMonitor : IDisposable
{
    private const string SessionName = "NETORA-Network-Trace";
    private readonly object _gate = new();
    private Dictionary<int, (long Rx, long Tx)> _pending = new();
    private TraceEventSession? _session;
    private Thread? _thread;

    public bool IsRunning { get; private set; }
    public string? Error { get; private set; }

    public static bool IsElevated
    {
        get
        {
            try { return TraceEventSession.IsElevated() ?? false; }
            catch { return false; }
        }
    }

    public bool Start()
    {
        if (IsRunning) return true;
        if (!IsElevated)
        {
            Error = "Per-app usage needs administrator rights.";
            return false;
        }
        try
        {
            var session = new TraceEventSession(SessionName) { StopOnDispose = true };
            session.EnableKernelProvider(KernelTraceEventParser.Keywords.NetworkTCPIP);
            var k = session.Source.Kernel;
            k.TcpIpRecv += d => Add(d.ProcessID, d.size, 0, d.saddr, d.daddr);
            k.TcpIpSend += d => Add(d.ProcessID, 0, d.size, d.saddr, d.daddr);
            k.TcpIpRecvIPV6 += d => Add(d.ProcessID, d.size, 0, d.saddr, d.daddr);
            k.TcpIpSendIPV6 += d => Add(d.ProcessID, 0, d.size, d.saddr, d.daddr);
            k.UdpIpRecv += d => Add(d.ProcessID, d.size, 0, d.saddr, d.daddr);
            k.UdpIpSend += d => Add(d.ProcessID, 0, d.size, d.saddr, d.daddr);
            k.UdpIpRecvIPV6 += d => Add(d.ProcessID, d.size, 0, d.saddr, d.daddr);
            k.UdpIpSendIPV6 += d => Add(d.ProcessID, 0, d.size, d.saddr, d.daddr);
            _session = session;
            _thread = new Thread(() =>
            {
                try { session.Source.Process(); }
                catch (Exception e) { Error = e.Message; }
                IsRunning = false;
            }) { IsBackground = true, Name = "NETORA ETW" };
            _thread.Start();
            IsRunning = true;
            Error = null;
            return true;
        }
        catch (Exception e)
        {
            Error = e.Message;
            _session?.Dispose();
            _session = null;
            return false;
        }
    }

    private void Add(int pid, int size, int sent, IPAddress? source, IPAddress? destination)
    {
        if (size <= 0 && sent <= 0) return;
        if ((source is not null && IPAddress.IsLoopback(source)) || (destination is not null && IPAddress.IsLoopback(destination))) return;
        lock (_gate)
        {
            var cur = _pending.GetValueOrDefault(pid);
            _pending[pid] = (cur.Rx + Math.Max(0, size), cur.Tx + Math.Max(0, sent));
        }
    }

    /// <summary>Returns bytes per process since the previous call.</summary>
    public Dictionary<int, (long Rx, long Tx)> Drain()
    {
        lock (_gate)
        {
            var d = _pending;
            _pending = new Dictionary<int, (long, long)>();
            return d;
        }
    }

    public void Dispose()
    {
        try { _session?.Dispose(); } catch { }
        _session = null;
        IsRunning = false;
    }
}

/// <summary>Maps process IDs to apps, caching by PID and process start time so a reused PID is not misattributed.</summary>
public sealed class ProcessResolver
{
    private readonly Dictionary<int, (DateTime Start, AppIdentity App, DateTime Checked)> _cache = new();
    private readonly Dictionary<string, (string? Description, string? Product)> _versionInfo = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan Recheck = TimeSpan.FromSeconds(30);

    public AppIdentity Resolve(int pid)
    {
        if (pid <= 4) return AppGrouping.Identify(pid, null, null, null, null);
        var now = DateTime.UtcNow;
        if (_cache.TryGetValue(pid, out var c) && now - c.Checked < Recheck) return c.App;
        try
        {
            using var p = Process.GetProcessById(pid);
            DateTime start;
            try { start = p.StartTime; } catch { start = DateTime.MinValue; }
            if (_cache.TryGetValue(pid, out c) && c.Start == start)
            {
                _cache[pid] = (start, c.App, now);
                return c.App;
            }
            string? path = Native.ProcessImagePath(pid);
            string? name = null;
            try { name = p.ProcessName; } catch { }
            var (desc, product) = path is null ? (null, null) : VersionInfo(path);
            var app = AppGrouping.Identify(pid, path, name, desc, product);
            _cache[pid] = (start, app, now);
            return app;
        }
        catch (ArgumentException)
        {
            // The process has already exited. If we saw it before, keep its last identity.
            if (_cache.TryGetValue(pid, out c)) { _cache.Remove(pid); return c.App; }
            return AppGrouping.Identify(pid, null, null, null, null);
        }
        catch (InvalidOperationException)
        {
            return AppGrouping.Identify(pid, null, null, null, null);
        }
    }

    private (string?, string?) VersionInfo(string path)
    {
        if (_versionInfo.TryGetValue(path, out var v)) return v;
        try
        {
            var fi = FileVersionInfo.GetVersionInfo(path);
            v = (fi.FileDescription, fi.ProductName);
        }
        catch { v = (null, null); }
        _versionInfo[path] = v;
        return v;
    }

    /// <summary>Drops cache entries not used for a while.</summary>
    public void Trim()
    {
        var cutoff = DateTime.UtcNow - TimeSpan.FromMinutes(10);
        foreach (var pid in _cache.Where(p => p.Value.Checked < cutoff).Select(p => p.Key).ToList()) _cache.Remove(pid);
    }
}
