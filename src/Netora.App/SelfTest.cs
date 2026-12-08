using System.Diagnostics;
using System.Text.Json;
using Netora.App.Services;
using Netora.Core;

namespace Netora.App;

/// <summary><c>NETORA.exe --selftest out.json</c>: exercises the real Windows code paths without any UI and writes the
/// results as JSON. It downloads ~25 MB and checks that the adapter counters, the sampler, the per-app trace
/// (when elevated) and the database all saw it. Exit code 0 means every required check passed.</summary>
public static class SelfTest
{
    private static readonly string[] Urls =
    {
        "https://speed.cloudflare.com/__down?bytes=25000000",
        "https://proof.ovh.net/files/10Mb.dat",
        "https://ash-speed.hetzner.com/100MB.bin"
    };

    public static int Run(string outputPath)
    {
        var report = new Dictionary<string, object?>();
        var checks = new List<object>();
        bool ok = true;
        void Check(string name, bool passed, string detail, bool required = true)
        {
            checks.Add(new { name, passed, required, detail });
            if (required && !passed) ok = false;
        }

        string dbPath = Path.Combine(Path.GetTempPath(), $"netora-selftest-{Guid.NewGuid():N}.db");
        try
        {
            report["machine"] = Environment.MachineName.Length > 0 ? "redacted" : "";
            report["os"] = Environment.OSVersion.VersionString;
            report["architecture"] = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString();
            report["elevated"] = ProcessTrafficMonitor.IsElevated;

            var adapters = InterfaceReader.Read();
            report["adapters"] = adapters.Select(a => new { a.Name, a.Description, Role = a.Role.ToString(), a.Received, a.Sent }).ToList();
            Check("adapters", adapters.Any(a => a.Role == InterfaceRole.Physical), $"{adapters.Count} up, {adapters.Count(a => a.Role == InterfaceRole.Physical)} physical");

            var net = NetworkIdentity.Current();
            report["network"] = new { net.Key, net.Name, Kind = net.Kind.ToString(), net.IsMetered };
            Check("network identity", net.IsConnected, $"{net.Name} ({net.Kind})", required: false);

            using var store = new UsageStore(dbPath);
            using var monitor = new MonitorService(store, 1);
            var samples = new List<LiveSample>();
            int flushes = 0;
            monitor.Sampled += s => { lock (samples) samples.Add(s); };
            monitor.Flushed += () => Interlocked.Increment(ref flushes);
            monitor.Start(perApp: true);
            Thread.Sleep(2500); // baseline + first samples

            var before = InterfaceReader.Read().ToDictionary(a => a.Id);
            long downloaded = Download(out string url, out double seconds);
            Thread.Sleep(1500);
            report["adapterDeltas"] = InterfaceReader.Read()
                .Select(a => new { a.Name, a.Description, Role = a.Role.ToString(), Received = before.TryGetValue(a.Id, out var b) ? a.Received - b.Received : -1 })
                .ToList();
            report["download"] = new { url, bytes = downloaded, seconds };
            Check("download", downloaded > 5_000_000, $"{downloaded:N0} bytes in {seconds:0.0} s");

            Thread.Sleep(4000); // let ETW buffers and the sampler catch up
            Traffic sampled;
            var perApp = new Dictionary<string, long>();
            lock (samples)
            {
                sampled = samples.Aggregate(Traffic.Zero, (a, s) => a + s.Interval);
                foreach (var s in samples)
                    foreach (var a in s.Apps)
                        perApp[a.App.Name] = perApp.GetValueOrDefault(a.App.Name) + a.Interval.Received;
            }
            report["samples"] = samples.Count;
            report["sampledTraffic"] = new { sampled.Received, sampled.Sent };
            Check("sampler", samples.Count >= 3, $"{samples.Count} samples");
            // At least the download, and not a multiple of it (which would mean the same traffic counted on several layers).
            Check("adapter counters saw the download once", sampled.Received >= downloaded * 0.9 && sampled.Received <= downloaded * 1.5 + 5_000_000,
                  $"adapters received {sampled.Received:N0} bytes while {downloaded:N0} were downloaded");

            report["perAppActive"] = monitor.PerAppActive;
            report["perAppError"] = monitor.PerAppError;
            report["perAppTop"] = perApp.OrderByDescending(p => p.Value).Take(8).ToDictionary(p => p.Key, p => p.Value);
            if (ProcessTrafficMonitor.IsElevated)
            {
                Check("per-app trace started", monitor.PerAppActive, monitor.PerAppError ?? "running");
                long self = perApp.Where(p => p.Key.Contains("NETORA", StringComparison.OrdinalIgnoreCase)).Sum(p => p.Value);
                Check("per-app trace attributed the download to NETORA", self >= downloaded * 0.8,
                      $"NETORA received {self:N0} bytes according to the trace");
            }
            else
            {
                Check("per-app trace (skipped: not elevated)", true, "run elevated to test", required: false);
            }

            monitor.FlushNow();
            var stored = store.Total(Periods.Range(PeriodKind.Today, DateTimeOffset.Now, TimeZoneInfo.Local));
            var storedYesterday = store.Total(Periods.Range(PeriodKind.Yesterday, DateTimeOffset.Now, TimeZoneInfo.Local));
            long storedAll = stored.Received + storedYesterday.Received; // in case the test crossed midnight
            report["stored"] = new { stored.Received, stored.Sent };
            Check("database recorded the traffic", storedAll >= sampled.Received * 0.99, $"stored {storedAll:N0} bytes received");
            var apps = store.AppTotals(Periods.Range(PeriodKind.Today, DateTimeOffset.Now, TimeZoneInfo.Local));
            report["storedApps"] = apps.Take(8).Select(a => new { a.Key, a.Name, a.Traffic.Received, a.Traffic.Sent }).ToList();
            if (ProcessTrafficMonitor.IsElevated)
                Check("database recorded per-app rows", apps.Count > 0, $"{apps.Count} apps");

            // Report generation and export from the real database.
            var r = new ReportBuilder(store, TimeZoneInfo.Local).ForPeriod(PeriodKind.Today, DateTimeOffset.Now);
            Check("report export", ReportExporter.Csv(r).Contains("total,") && ReportExporter.Json(r).Length > 50, "CSV and JSON produced");
        }
        catch (Exception e)
        {
            Check("unexpected error", false, e.ToString());
        }
        finally
        {
            foreach (var f in new[] { dbPath, dbPath + "-wal", dbPath + "-shm" })
                try { if (File.Exists(f)) File.Delete(f); } catch { }
        }

        report["passed"] = ok;
        report["checks"] = checks;
        File.WriteAllText(outputPath, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        return ok ? 0 : 1;
    }

    private static long Download(out string usedUrl, out double seconds)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("NETORA-selftest/1.0");
        foreach (var url in Urls)
        {
            try
            {
                var sw = Stopwatch.StartNew();
                using var stream = http.GetStreamAsync(url).GetAwaiter().GetResult();
                var buffer = new byte[81920];
                long total = 0;
                int n;
                while ((n = stream.Read(buffer, 0, buffer.Length)) > 0 && total < 30_000_000) total += n;
                seconds = sw.Elapsed.TotalSeconds;
                usedUrl = url;
                if (total > 5_000_000) return total;
            }
            catch
            {
                // try the next mirror
            }
        }
        usedUrl = "";
        seconds = 0;
        return 0;
    }
}
