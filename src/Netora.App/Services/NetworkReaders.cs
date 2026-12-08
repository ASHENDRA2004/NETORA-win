using System.Net.NetworkInformation;
using Netora.Core;
using Windows.Networking.Connectivity;
using NetworkInfo = Netora.Core.NetworkInfo;

namespace Netora.App.Services;

/// <summary>Reads the 64-bit byte counters Windows keeps for every network adapter (GetIfEntry2 under the hood).</summary>
public static class InterfaceReader
{
    public static IReadOnlyList<InterfaceSample> Read()
    {
        var list = new List<InterfaceSample>();
        NetworkInterface[] all;
        try { all = NetworkInterface.GetAllNetworkInterfaces(); }
        catch (NetworkInformationException) { return list; }
        foreach (var ni in all)
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            IPInterfaceStatistics stats;
            try { stats = ni.GetIPStatistics(); }
            catch { continue; }
            var type = ni.NetworkInterfaceType;
            bool hasIp = true, hasGateway = false;
            try
            {
                var ip = ni.GetIPProperties();
                hasIp = ip.UnicastAddresses.Count > 0;
                hasGateway = ip.GatewayAddresses.Any(g => !g.Address.Equals(System.Net.IPAddress.Any) && !g.Address.Equals(System.Net.IPAddress.IPv6Any));
            }
            catch { /* keep defaults */ }
            var role = InterfaceClassifier.Classify(ni.Name, ni.Description,
                type == NetworkInterfaceType.Loopback,
                type is NetworkInterfaceType.Tunnel or NetworkInterfaceType.Ppp, hasIp, hasGateway);
            list.Add(new InterfaceSample(ni.Id, ni.Name, ni.Description, role, stats.BytesReceived, stats.BytesSent));
        }
        return list;
    }
}

/// <summary>Identifies the network Windows uses for internet access: its profile name (the Wi-Fi SSID for Wi-Fi),
/// type, and whether it is metered (set by the user or reported by a cellular/hotspot connection).</summary>
public static class NetworkIdentity
{
    public static NetworkInfo Current()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is null) return NetworkInfo.Offline;
            var kind = profile.IsWlanConnectionProfile ? ConnectionKind.WiFi
                     : profile.IsWwanConnectionProfile ? ConnectionKind.Cellular
                     : profile.NetworkAdapter?.IanaInterfaceType == 6 ? ConnectionKind.Ethernet
                     : ConnectionKind.Other;
            string name = string.IsNullOrWhiteSpace(profile.ProfileName) ? kind.ToString() : profile.ProfileName.Trim();
            bool metered = false;
            try
            {
                var cost = profile.GetConnectionCost();
                metered = cost.NetworkCostType is NetworkCostType.Fixed or NetworkCostType.Variable || cost.Roaming || cost.OverDataLimit;
            }
            catch { /* cost information is optional */ }
            string prefix = kind switch
            {
                ConnectionKind.WiFi => "wifi",
                ConnectionKind.Ethernet => "eth",
                ConnectionKind.Cellular => "cell",
                _ => "net"
            };
            return new NetworkInfo($"{prefix}:{name}", name, kind, metered);
        }
        catch
        {
            return new NetworkInfo("net:Unknown", "Unknown network", ConnectionKind.Other, false);
        }
    }
}
