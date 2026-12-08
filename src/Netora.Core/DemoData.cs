namespace Netora.Core;

/// <summary>Synthetic history used only for screenshots and UI checks (<c>NETORA.exe --screenshots</c>).
/// It is never written to the real database.</summary>
public static class DemoData
{
    private static readonly (string Key, string Name, double Share, double Up)[] Apps =
    {
        ("msedge", "Microsoft Edge", 0.34, 0.06),
        ("chrome", "Google Chrome", 0.18, 0.05),
        ("steam", "Steam", 0.14, 0.01),
        ("teams", "Microsoft Teams", 0.09, 0.45),
        ("spotify", "Spotify", 0.07, 0.02),
        ("onedrive", "Microsoft OneDrive", 0.06, 0.55),
        ("whatsapp", "WhatsApp", 0.04, 0.30),
        ("svchost", "Windows services (svchost)", 0.05, 0.10),
    };

    public static readonly NetworkInfo HomeWiFi = new("wifi:Home Wi-Fi", "Home Wi-Fi", ConnectionKind.WiFi, false);
    public static readonly NetworkInfo PhoneHotspot = new("wifi:Phone Hotspot", "Phone Hotspot", ConnectionKind.WiFi, true);
    public static readonly NetworkInfo Office = new("eth:Office", "Office", ConnectionKind.Ethernet, false);

    public static void Seed(UsageStore store, DateTimeOffset now, TimeZoneInfo tz, int days = 45, int seed = 7)
    {
        var rng = new Random(seed);
        foreach (var n in new[] { HomeWiFi, PhoneHotspot, Office }) store.UpsertNetwork(n, now);
        foreach (var a in Apps) store.UpsertApp(new AppIdentity(a.Key, a.Name, null));
        var net = new List<UsageStore.NetworkDelta>();
        var app = new List<UsageStore.AppDelta>();
        long end = Buckets.Start(now);
        long start = end - days * 86400L;
        for (long b = start; b <= end; b += Buckets.Seconds)
        {
            var local = Periods.LocalNow(Buckets.ToInstant(b), tz);
            double hourWeight = local.Hour switch { < 7 => 0.05, < 9 => 0.5, < 12 => 0.9, < 14 => 0.7, < 18 => 1.0, < 23 => 1.4, _ => 0.4 };
            if (local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) hourWeight *= 1.3;
            double bytes = 30_000_000 * hourWeight * (0.4 + rng.NextDouble());
            var network = local.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? HomeWiFi
                        : local.Hour is >= 9 and < 17 ? Office : HomeWiFi;
            if (local.Day % 9 == 0 && local.Hour is >= 12 and < 16) network = PhoneHotspot;
            double up = 0;
            foreach (var a in Apps)
            {
                double share = bytes * a.Share * (0.7 + 0.6 * rng.NextDouble());
                var t = new Traffic((long)share, (long)(share * a.Up));
                up += t.Sent;
                app.Add(new UsageStore.AppDelta(b, a.Key, network.Key, t));
            }
            net.Add(new UsageStore.NetworkDelta(b, network.Key, new Traffic((long)(bytes * 1.04), (long)(up * 1.04))));
        }
        store.Accumulate(net, app);
        store.SavePlan(new DataPlan { Name = "Home fibre", LimitBytes = 300_000_000_000, ResetDay = 1, NetworkKeys = { HomeWiFi.Key } });
        store.SavePlan(new DataPlan { Name = "Phone hotspot", LimitBytes = 20_000_000_000, ResetDay = 15, NetworkKeys = { PhoneHotspot.Key }, DailyLimitBytes = 2_000_000_000 });
    }
}
