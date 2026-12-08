using System.Globalization;
using System.Text.RegularExpressions;

namespace Netora.Core;

/// <summary>Decimal (1 KB = 1000 B, like Windows Settings and ISPs) or binary (1 KiB = 1024 B).</summary>
public enum UnitStyle { Decimal, Binary }

public static partial class ByteFormatter
{
    private static readonly string[] DecimalUnits = { "B", "KB", "MB", "GB", "TB", "PB" };
    private static readonly string[] BinaryUnits = { "B", "KiB", "MiB", "GiB", "TiB", "PiB" };

    public static string Format(long bytes, UnitStyle style = UnitStyle.Decimal, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        double step = style == UnitStyle.Decimal ? 1000 : 1024;
        var units = style == UnitStyle.Decimal ? DecimalUnits : BinaryUnits;
        double value = Math.Abs((double)bytes);
        int i = 0;
        while (value >= step && i < units.Length - 1) { value /= step; i++; }
        // Avoid "1000 KB": promote values that would round up to the next unit.
        if (i > 0 && i < units.Length - 1 && Math.Round(value, value < 10 ? 2 : value < 100 ? 1 : 0) >= step)
        {
            value /= step; i++;
        }
        string number = i == 0 ? value.ToString("0", culture)
            : value < 10 ? value.ToString("0.00", culture)
            : value < 100 ? value.ToString("0.0", culture)
            : value.ToString("0", culture);
        return (bytes < 0 ? "-" : "") + number + " " + units[i];
    }

    public static string Rate(double bytesPerSecond, UnitStyle style = UnitStyle.Decimal, CultureInfo? culture = null)
        => Format((long)Math.Round(Math.Max(0, bytesPerSecond)), style, culture) + "/s";

    [GeneratedRegex(@"^\s*([0-9]+(?:[.,][0-9]+)?)\s*([KMGTP]?)(i?)B?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SizePattern();

    /// <summary>Parses "5 GB", "500MB", "1.5 GiB", "750 kb". A bare number is read as gigabytes.</summary>
    public static bool TryParse(string? text, out long bytes, UnitStyle defaultStyle = UnitStyle.Decimal)
    {
        bytes = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var m = SizePattern().Match(text);
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return false;
        string prefix = m.Groups[2].Value.ToUpperInvariant();
        bool binary = m.Groups[3].Value.Length > 0 || (defaultStyle == UnitStyle.Binary && prefix.Length > 0);
        bool bareNumber = prefix.Length == 0 && !text.TrimEnd().EndsWith("b", StringComparison.OrdinalIgnoreCase);
        if (bareNumber) prefix = "G";
        int power = "BKMGTP".IndexOf(prefix.Length == 0 ? "B" : prefix, StringComparison.Ordinal);
        double result = n * Math.Pow(binary ? 1024 : 1000, power);
        if (result < 0 || result > long.MaxValue) return false;
        bytes = (long)Math.Round(result);
        return true;
    }
}
