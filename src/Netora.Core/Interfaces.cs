namespace Netora.Core;

/// <summary>How an adapter's counters are used. Physical adapters are summed into usage; tunnels (VPNs) are shown
/// separately because their traffic is already counted, encrypted, on the physical adapter; ignored adapters
/// (loopback, virtual switches, IPv6 transition tunnels) never count.</summary>
public enum InterfaceRole { Physical, Tunnel, Ignored }

public sealed record InterfaceSample(string Id, string Name, string Description, InterfaceRole Role, long Received, long Sent);

public static class InterfaceClassifier
{
    private static readonly string[] VpnMarkers =
    {
        "vpn", "wireguard", "wintun", "tap-windows", "tap-", "openvpn", "tailscale", "zerotier", "nordlynx",
        "fortinet", "anyconnect", "globalprotect", "pangp", "juniper", "pulse secure", "sonicwall", "cloudflare warp",
        "cloudflarewarp", "mullvad", "proton", "surfshark", "expressvpn", "hamachi", "softether"
    };

    private static readonly string[] IgnoredMarkers =
    {
        "loopback", "hyper-v virtual", "vethernet", "virtualbox", "vmware", "wsl", "docker", "npcap",
        "wi-fi direct virtual", "wifi direct virtual", "microsoft kernel debug", "teredo", "isatap", "6to4",
        "ip-https", "wan miniport", "pseudo-interface",
        // NDIS filter layers that Windows lists as extra interfaces on top of a real adapter. They see the same
        // packets as the adapter itself, so counting them multiplies usage.
        "lightweight filter", "packet scheduler", "native mac layer", "wfp 802.3", "-wfp ", "kernel debug", "filter driver"
    };

    /// <summary>NDIS filter instances are named "<adapter>-<filter name>-0000".</summary>
    private static readonly System.Text.RegularExpressions.Regex FilterInstance = new(@"-\d{4}$", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <param name="hasIpAddress">False when no IP stack is bound to the adapter (for example the physical NIC under a
    /// Hyper-V external switch, or an SR-IOV "accelerated networking" virtual function). Its packets are delivered through
    /// another adapter that has the address, so counting both doubles usage.</param>
    /// <param name="hasGateway">True when the adapter has a default gateway. A Hyper-V vEthernet adapter with a gateway is
    /// the host's real connection (external switch); without one it is an internal switch such as WSL or Default Switch.</param>
    public static InterfaceRole Classify(string name, string description, bool isLoopback, bool isTunnelOrPpp,
                                         bool hasIpAddress = true, bool hasGateway = false)
    {
        if (isLoopback) return InterfaceRole.Ignored;
        if (FilterInstance.IsMatch(name.Trim()) || FilterInstance.IsMatch(description.Trim())) return InterfaceRole.Ignored;
        if (!hasIpAddress) return InterfaceRole.Ignored;
        string text = (name + " " + description).ToLowerInvariant();
        if (hasGateway && (text.Contains("vethernet") || text.Contains("hyper-v virtual ethernet"))
            && !text.Contains("wsl") && !text.Contains("default switch"))
            return InterfaceRole.Physical;
        foreach (var m in IgnoredMarkers) if (text.Contains(m)) return InterfaceRole.Ignored;
        foreach (var m in VpnMarkers) if (text.Contains(m)) return InterfaceRole.Tunnel;
        return isTunnelOrPpp ? InterfaceRole.Tunnel : InterfaceRole.Physical;
    }
}

public static class CounterMath
{
    /// <summary>Bytes transferred between two readings of a monotonically increasing 64-bit counter. A lower
    /// reading means the adapter was reset (disabled, driver reload), so the new value is what moved since then.</summary>
    public static long Delta(long previous, long current) => current >= previous ? current - previous : Math.Max(0, current);
}

public readonly record struct AccountingResult(Traffic Physical, Traffic Tunnel, int ActiveInterfaces);

/// <summary>Turns cumulative adapter counters into per-interval deltas.</summary>
public sealed class InterfaceAccountant
{
    private readonly Dictionary<string, (long Rx, long Tx)> _last = new();

    /// <summary>Deltas above this rate (default 25 Gbit/s) are treated as counter glitches and dropped.</summary>
    public double MaxBytesPerSecond { get; init; } = 3_125_000_000;

    public int TrackedInterfaces => _last.Count;

    public AccountingResult Account(IReadOnlyList<InterfaceSample> samples, double elapsedSeconds)
    {
        var physical = Traffic.Zero;
        var tunnel = Traffic.Zero;
        var seen = new HashSet<string>();
        double limit = MaxBytesPerSecond * Math.Max(elapsedSeconds, 1.0);
        foreach (var s in samples)
        {
            if (s.Role == InterfaceRole.Ignored) continue;
            seen.Add(s.Id);
            if (!_last.TryGetValue(s.Id, out var prev))
            {
                _last[s.Id] = (s.Received, s.Sent); // first sighting: baseline only, never count history
                continue;
            }
            long rx = CounterMath.Delta(prev.Rx, s.Received);
            long tx = CounterMath.Delta(prev.Tx, s.Sent);
            _last[s.Id] = (s.Received, s.Sent);
            if (rx > limit || tx > limit) continue;
            var d = new Traffic(rx, tx);
            if (s.Role == InterfaceRole.Tunnel) tunnel += d; else physical += d;
        }
        foreach (var gone in _last.Keys.Where(k => !seen.Contains(k)).ToList()) _last.Remove(gone);
        return new AccountingResult(physical, tunnel, seen.Count);
    }

    /// <summary>Forget all baselines (e.g. after the PC wakes from sleep).</summary>
    public void Reset() => _last.Clear();
}
