using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Netora.App.Services;

namespace Netora.App;

/// <summary>NETORA's colours on top of the Windows 11 Fluent theme. Light and dark palettes follow the Windows app
/// mode (or the user's override) and update when it changes.</summary>
public static class Theme
{
    public static bool IsDark { get; private set; }

    public static readonly Color DownColor = Color.FromRgb(0x14, 0xB8, 0xA6);  // teal
    public static readonly Color UpColor = Color.FromRgb(0x8B, 0x5C, 0xF6);    // violet
    public static readonly Color WarnColor = Color.FromRgb(0xF5, 0x9E, 0x0B);
    public static readonly Color DangerColor = Color.FromRgb(0xEF, 0x44, 0x44);
    public static readonly Color OkColor = Color.FromRgb(0x22, 0xC5, 0x5E);

    public static readonly Color[] Palette =
    {
        Color.FromRgb(0x14, 0xB8, 0xA6), Color.FromRgb(0x8B, 0x5C, 0xF6), Color.FromRgb(0x3B, 0x82, 0xF6),
        Color.FromRgb(0xF5, 0x9E, 0x0B), Color.FromRgb(0xEC, 0x48, 0x99), Color.FromRgb(0x22, 0xC5, 0x5E),
        Color.FromRgb(0x64, 0x74, 0x8B)
    };

    public static Brush Down { get; } = Freeze(new SolidColorBrush(DownColor));
    public static Brush Up { get; } = Freeze(new SolidColorBrush(UpColor));
    public static Brush Warn { get; } = Freeze(new SolidColorBrush(WarnColor));
    public static Brush Danger { get; } = Freeze(new SolidColorBrush(DangerColor));
    public static Brush Ok { get; } = Freeze(new SolidColorBrush(OkColor));

    public static Brush Window => Get("Netora.Window");
    public static Brush Card => Get("Netora.Card");
    public static Brush CardStroke => Get("Netora.CardStroke");
    public static Brush Text => Get("Netora.Text");
    public static Brush SubText => Get("Netora.SubText");
    public static Brush Grid => Get("Netora.Grid");
    public static Brush Track => Get("Netora.Track");
    public static Brush Selection => Get("Netora.Selection");

    public static event Action? Changed;

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }

    private static Brush Get(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    public static bool SystemPrefersDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch { return false; }
    }

    public static bool TaskbarIsLight()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("SystemUsesLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    public static void Apply(Application app, ThemeChoice choice)
    {
        IsDark = choice switch
        {
            ThemeChoice.Dark => true,
            ThemeChoice.Light => false,
            _ => SystemPrefersDark()
        };
#pragma warning disable WPF0001
        app.ThemeMode = choice switch
        {
            ThemeChoice.Dark => ThemeMode.Dark,
            ThemeChoice.Light => ThemeMode.Light,
            _ => ThemeMode.System
        };
#pragma warning restore WPF0001
        var r = app.Resources;
        void Set(string key, Color c) => r[key] = Freeze(new SolidColorBrush(c));
        if (IsDark)
        {
            Set("Netora.Window", Color.FromRgb(0x20, 0x20, 0x20));
            Set("Netora.Card", Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF));
            Set("Netora.CardStroke", Color.FromArgb(0x19, 0xFF, 0xFF, 0xFF));
            Set("Netora.Text", Color.FromRgb(0xF5, 0xF5, 0xF5));
            Set("Netora.SubText", Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
            Set("Netora.Grid", Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
            Set("Netora.Track", Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            Set("Netora.Selection", Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
        }
        else
        {
            Set("Netora.Window", Color.FromRgb(0xF3, 0xF3, 0xF3));
            Set("Netora.Card", Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF));
            Set("Netora.CardStroke", Color.FromArgb(0x14, 0x00, 0x00, 0x00));
            Set("Netora.Text", Color.FromRgb(0x1A, 0x1A, 0x1A));
            Set("Netora.SubText", Color.FromArgb(0x9E, 0x00, 0x00, 0x00));
            Set("Netora.Grid", Color.FromArgb(0x16, 0x00, 0x00, 0x00));
            Set("Netora.Track", Color.FromArgb(0x14, 0x00, 0x00, 0x00));
            Set("Netora.Selection", Color.FromArgb(0x10, 0x00, 0x00, 0x00));
        }
        Changed?.Invoke();
    }

    public static Brush MakeBrush(Color c) => Freeze(new SolidColorBrush(c));

    public static Brush ForPercent(double percent, int warning = 75, int critical = 90) =>
        percent >= critical ? Danger : percent >= warning ? Warn : Ok;
}
