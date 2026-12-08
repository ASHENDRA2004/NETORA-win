using System.Text.Json;
using System.Text.Json.Serialization;
using Netora.Core;

namespace Netora.App.Services;

public enum ThemeChoice { System, Light, Dark }

public sealed class Settings
{
    public UnitStyle Units { get; set; } = UnitStyle.Decimal;
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;
    public DayOfWeek FirstDayOfWeek { get; set; } = DayOfWeek.Monday;
    public int SampleSeconds { get; set; } = 1;
    public bool ShowSpeedMeter { get; set; }
    public double? SpeedMeterLeft { get; set; }
    public double? SpeedMeterTop { get; set; }
    public bool Notifications { get; set; } = true;
    public bool WeeklyReport { get; set; } = true;
    public bool MonthlyReport { get; set; } = true;
    public bool UnusualUsageAlerts { get; set; } = true;
    public bool BackgroundDownloadAlerts { get; set; } = true;
    /// <summary>0 keeps history forever.</summary>
    public int RetentionDays { get; set; }
    public bool OnboardingDone { get; set; }

    [JsonIgnore] public string? FilePath { get; private set; }

    public static string DataDirectory =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NETORA");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static Settings Load(string? path = null)
    {
        path ??= System.IO.Path.Combine(DataDirectory, "settings.json");
        Settings s;
        try
        {
            s = File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Options) ?? new Settings() : new Settings();
        }
        catch
        {
            s = new Settings(); // a corrupt file falls back to defaults instead of blocking startup
        }
        s.SampleSeconds = Math.Clamp(s.SampleSeconds, 1, 10);
        s.FilePath = path;
        return s;
    }

    public void Save()
    {
        if (FilePath is null) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // Settings are best effort; failing to save must not crash the monitor.
        }
    }

    /// <summary>A settings object that is never written to disk (screenshots, self-test).</summary>
    public static Settings InMemory() => new();
}
