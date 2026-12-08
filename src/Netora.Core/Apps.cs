namespace Netora.Core;

/// <summary>An application as shown to the user. Processes are grouped by executable, so every
/// <c>msedge.exe</c> renderer counts towards one "Microsoft Edge" row.</summary>
public sealed record AppIdentity(string Key, string Name, string? Path);

public static class AppGrouping
{
    public const string SystemKey = "system";
    public const string ServicesKey = "svchost";
    public const string ExitedKey = "exited";
    public const string UnattributedKey = "unattributed";

    /// <summary>Stable key for an executable: its file name, lower-case, without ".exe".</summary>
    public static string KeyFor(string? exePathOrName)
    {
        if (string.IsNullOrWhiteSpace(exePathOrName)) return ExitedKey;
        string file = exePathOrName.Replace('/', '\\');
        int slash = file.LastIndexOf('\\');
        if (slash >= 0) file = file[(slash + 1)..];
        if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
        return file.Trim().ToLowerInvariant();
    }

    /// <summary>Picks a friendly name: the file description from version info when it is meaningful,
    /// otherwise the product name, otherwise the executable name.</summary>
    public static AppIdentity Identify(int pid, string? path, string? processName, string? fileDescription, string? productName)
    {
        if (pid == 4) return new AppIdentity(SystemKey, "System (Windows)", null);
        if (pid <= 0) return new AppIdentity(SystemKey, "System (Windows)", null);
        string key = KeyFor(path ?? processName);
        if (key == ServicesKey) return new AppIdentity(ServicesKey, "Windows services (svchost)", path);
        if (key == ExitedKey) return new AppIdentity(ExitedKey, "Closed apps", null);
        string name = Clean(fileDescription) ?? Clean(productName) ?? Pretty(key);
        return new AppIdentity(key, name, path);
    }

    private static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim();
        // Some binaries ship placeholder descriptions.
        if (s.Length < 2 || s.Equals("Application", StringComparison.OrdinalIgnoreCase)) return null;
        return s;
    }

    private static string Pretty(string key) => key.Length == 0 ? "Unknown" : char.ToUpperInvariant(key[0]) + key[1..];
}

/// <summary>Flags an app that keeps downloading while it is not the foreground app.</summary>
public sealed class BackgroundDownloadDetector
{
    private readonly Dictionary<string, Queue<(DateTimeOffset At, long Bytes)>> _windows = new();
    public TimeSpan Window { get; init; } = TimeSpan.FromSeconds(60);
    public long ThresholdBytes { get; init; } = 100_000_000;

    /// <summary>Adds one interval of per-app downloads and returns keys of background apps that crossed the threshold.</summary>
    public IReadOnlyList<string> Add(DateTimeOffset now, IReadOnlyDictionary<string, long> receivedByApp, string? foregroundAppKey)
    {
        var flagged = new List<string>();
        foreach (var (app, bytes) in receivedByApp)
        {
            if (bytes <= 0) continue;
            if (!_windows.TryGetValue(app, out var q)) _windows[app] = q = new Queue<(DateTimeOffset, long)>();
            q.Enqueue((now, bytes));
        }
        foreach (var (app, q) in _windows)
        {
            while (q.Count > 0 && now - q.Peek().At > Window) q.Dequeue();
            if (app == foregroundAppKey || app == AppGrouping.SystemKey || app == AppGrouping.ExitedKey) continue;
            long sum = 0;
            foreach (var e in q) sum += e.Bytes;
            if (sum >= ThresholdBytes) flagged.Add(app);
        }
        foreach (var empty in _windows.Where(p => p.Value.Count == 0).Select(p => p.Key).ToList()) _windows.Remove(empty);
        return flagged;
    }
}
