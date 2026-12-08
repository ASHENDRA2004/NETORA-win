using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Netora.Core;

namespace Netora.App.Charts;

/// <summary>Base for the lightweight charts: theme-aware text and redraw on theme change.</summary>
public abstract class ChartBase : FrameworkElement
{
    protected static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    public UnitStyle Units { get; set; } = UnitStyle.Decimal;
    protected Point? Hover;
    /// <summary>Turned off when rendering screenshots so the build machine's mouse position doesn't show tooltips.</summary>
    public static bool HoverEnabled { get; set; } = true;

    protected ChartBase()
    {
        Loaded += (_, _) => Theme.Changed += InvalidateVisual;
        Unloaded += (_, _) => Theme.Changed -= InvalidateVisual;
        MouseMove += (_, e) => { if (!HoverEnabled) return; Hover = e.GetPosition(this); InvalidateVisual(); };
        MouseLeave += (_, _) => { Hover = null; InvalidateVisual(); };
        Background = Brushes.Transparent;
    }

    public Brush Background { get; set; }

    protected FormattedText Label(string text, double size = 11, Brush? brush = null, FontWeight? weight = null)
    {
        var face = weight is null ? Face : new Typeface(Face.FontFamily, FontStyles.Normal, weight.Value, FontStretches.Normal);
        return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush ?? Theme.SubText,
                                 VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    protected static double NiceMax(double v)
    {
        if (v <= 0) return 1;
        double exp = Math.Pow(10, Math.Floor(Math.Log10(v)));
        double f = v / exp;
        double nice = f <= 1 ? 1 : f <= 1.5 ? 1.5 : f <= 2 ? 2 : f <= 2.5 ? 2.5 : f <= 3 ? 3 : f <= 4 ? 4 : f <= 5 ? 5 : f <= 6 ? 6 : f <= 8 ? 8 : 10;
        return nice * exp;
    }

    protected void DrawTooltip(DrawingContext dc, Point at, params (string Text, Brush? Brush)[] lines)
    {
        var texts = lines.Select(l => Label(l.Text, 12, l.Brush ?? Theme.Text)).ToList();
        double w = texts.Max(t => t.Width) + 16, h = texts.Sum(t => t.Height) + 10;
        double x = at.X + 12, y = at.Y - h - 8;
        if (x + w > ActualWidth) x = at.X - w - 12;
        if (y < 0) y = at.Y + 12;
        var bg = Theme.IsDark ? Color.FromArgb(0xF0, 0x2B, 0x2B, 0x2B) : Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF);
        dc.DrawRoundedRectangle(new SolidColorBrush(bg), new Pen(Theme.CardStroke, 1), new Rect(x, y, w, h), 6, 6);
        double ty = y + 5;
        foreach (var t in texts) { dc.DrawText(t, new Point(x + 8, ty)); ty += t.Height; }
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Background, null, new Rect(0, 0, ActualWidth, ActualHeight)); // makes the whole area hit-testable
        if (ActualWidth < 20 || ActualHeight < 20) return;
        Render(dc);
    }

    protected abstract void Render(DrawingContext dc);
}

/// <summary>Download/upload rate over time (most recent on the right).</summary>
public sealed class LineChart : ChartBase
{
    private IReadOnlyList<(DateTimeOffset Time, double Down, double Up)> _points = Array.Empty<(DateTimeOffset, double, double)>();
    public int Capacity { get; set; } = 600;
    public bool ShowAxis { get; set; } = true;

    public void SetPoints(IReadOnlyList<(DateTimeOffset Time, double Down, double Up)> points)
    {
        _points = points;
        InvalidateVisual();
    }

    protected override void Render(DrawingContext dc)
    {
        double left = ShowAxis ? 64 : 0, bottom = ShowAxis ? 18 : 0, top = 6;
        double w = ActualWidth - left, h = ActualHeight - bottom - top;
        double max = NiceMax(_points.Count == 0 ? 0 : _points.Max(p => Math.Max(p.Down, p.Up)));
        var gridPen = new Pen(Theme.Grid, 1);
        if (ShowAxis)
        {
            for (int i = 0; i <= 2; i++)
            {
                double y = top + h - h * i / 2.0;
                dc.DrawLine(gridPen, new Point(left, y), new Point(ActualWidth, y));
                var lbl = Label(ByteFormatter.Rate(max * i / 2.0, Units));
                dc.DrawText(lbl, new Point(left - lbl.Width - 8, y - lbl.Height / 2));
            }
            var span = Label($"last {FormatSpan(Capacity)}");
            dc.DrawText(span, new Point(left, ActualHeight - span.Height));
            var now = Label("now");
            dc.DrawText(now, new Point(ActualWidth - now.Width, ActualHeight - now.Height));
        }
        if (_points.Count < 2) return;
        double step = w / Math.Max(1, Capacity - 1);
        int offset = Capacity - _points.Count;
        Point P(int i, double v) => new(left + (offset + i) * step, top + h - h * Math.Min(v, max) / max);

        void Series(Func<(DateTimeOffset, double Down, double Up), double> pick, Color color)
        {
            var line = new StreamGeometry();
            var area = new StreamGeometry();
            using (var g = line.Open())
            using (var a = area.Open())
            {
                var first = P(0, pick(_points[0]));
                g.BeginFigure(first, false, false);
                a.BeginFigure(new Point(first.X, top + h), true, true);
                a.LineTo(first, false, false);
                for (int i = 1; i < _points.Count; i++)
                {
                    var p = P(i, pick(_points[i]));
                    g.LineTo(p, true, true);
                    a.LineTo(p, false, false);
                }
                a.LineTo(new Point(P(_points.Count - 1, 0).X, top + h), false, false);
            }
            line.Freeze(); area.Freeze();
            var fill = new LinearGradientBrush(Color.FromArgb(0x55, color.R, color.G, color.B), Color.FromArgb(0x00, color.R, color.G, color.B), 90);
            dc.DrawGeometry(fill, null, area);
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(color), 1.8) { LineJoin = PenLineJoin.Round }, line);
        }
        Series(p => p.Up, Theme.UpColor);
        Series(p => p.Down, Theme.DownColor);

        if (Hover is Point hp && hp.X >= left)
        {
            int i = (int)Math.Round((hp.X - left) / step) - offset;
            if (i >= 0 && i < _points.Count)
            {
                var pt = _points[i];
                double x = left + (offset + i) * step;
                dc.DrawLine(new Pen(Theme.SubText, 1), new Point(x, top), new Point(x, top + h));
                DrawTooltip(dc, new Point(x, hp.Y),
                    (pt.Time.ToLocalTime().ToString("T", CultureInfo.CurrentCulture), null),
                    ("↓ " + ByteFormatter.Rate(pt.Down, Units), Theme.Down),
                    ("↑ " + ByteFormatter.Rate(pt.Up, Units), Theme.Up));
            }
        }
    }

    private static string FormatSpan(int seconds) => seconds >= 120 ? $"{seconds / 60} min" : $"{seconds} s";
}

/// <summary>Stacked download/upload bars with labels (days, hours or months).</summary>
public sealed class BarChart : ChartBase
{
    private IReadOnlyList<(string Label, string Tooltip, Traffic Traffic)> _bars = Array.Empty<(string, string, Traffic)>();
    public bool ShowAxis { get; set; } = true;
    public int? HighlightIndex { get; set; }

    public void SetBars(IReadOnlyList<(string Label, string Tooltip, Traffic Traffic)> bars)
    {
        _bars = bars;
        InvalidateVisual();
    }

    protected override void Render(DrawingContext dc)
    {
        double left = ShowAxis ? 64 : 0, bottom = ShowAxis ? 20 : 0, top = 6;
        double w = ActualWidth - left, h = ActualHeight - bottom - top;
        double peak = _bars.Count == 0 ? 0 : _bars.Max(b => (double)b.Traffic.Total);
        double max = ShowAxis ? NiceMax(peak) : Math.Max(1, peak * 1.08);
        var gridPen = new Pen(Theme.Grid, 1);
        if (ShowAxis)
        {
            for (int i = 0; i <= 2; i++)
            {
                double y = top + h - h * i / 2.0;
                dc.DrawLine(gridPen, new Point(left, y), new Point(ActualWidth, y));
                var lbl = Label(ByteFormatter.Format((long)(max * i / 2.0), Units));
                dc.DrawText(lbl, new Point(left - lbl.Width - 8, y - lbl.Height / 2));
            }
        }
        if (_bars.Count == 0) return;
        double slot = w / _bars.Count;
        double barW = Math.Max(2, Math.Min(36, slot * 0.62));
        int labelEvery = Math.Max(1, (int)Math.Ceiling(_bars.Count * 44 / Math.Max(1, w)));
        int? hovered = null;
        if (Hover is Point hp && hp.X >= left) hovered = Math.Clamp((int)((hp.X - left) / slot), 0, _bars.Count - 1);
        for (int i = 0; i < _bars.Count; i++)
        {
            var b = _bars[i];
            double x = left + slot * i + (slot - barW) / 2;
            double downH = h * b.Traffic.Received / max, upH = h * b.Traffic.Sent / max;
            double y = top + h;
            double opacity = hovered is null || hovered == i ? 1 : 0.55;
            if (HighlightIndex is int hi && hi != i && hovered is null) opacity = 0.75;
            dc.PushOpacity(opacity);
            if (downH > 0.5) dc.DrawRoundedRectangle(Theme.Down, null, new Rect(x, y - downH, barW, downH), 2, 2);
            if (upH > 0.5) dc.DrawRoundedRectangle(Theme.Up, null, new Rect(x, y - downH - upH, barW, upH), 2, 2);
            dc.Pop();
            if (ShowAxis && i % labelEvery == 0)
            {
                var lbl = Label(b.Label, 10.5);
                dc.DrawText(lbl, new Point(left + slot * i + slot / 2 - lbl.Width / 2, ActualHeight - lbl.Height));
            }
        }
        if (hovered is int k && Hover is Point p)
        {
            var b = _bars[k];
            DrawTooltip(dc, p, (b.Tooltip, null),
                ("Total " + ByteFormatter.Format(b.Traffic.Total, Units), Theme.Text),
                ("↓ " + ByteFormatter.Format(b.Traffic.Received, Units), Theme.Down),
                ("↑ " + ByteFormatter.Format(b.Traffic.Sent, Units), Theme.Up));
        }
    }
}

/// <summary>Share of total by app.</summary>
public sealed class DonutChart : ChartBase
{
    private IReadOnlyList<(string Name, long Value, Color Color)> _slices = Array.Empty<(string, long, Color)>();
    public string CenterTitle { get; set; } = "";
    public string CenterValue { get; set; } = "";

    public void SetSlices(IReadOnlyList<(string Name, long Value, Color Color)> slices)
    {
        _slices = slices;
        InvalidateVisual();
    }

    protected override void Render(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double r = size / 2 - 2, thickness = Math.Max(10, size * 0.14);
        double total = _slices.Sum(s => (double)s.Value);
        if (total <= 0)
        {
            dc.DrawEllipse(null, new Pen(Theme.Track, thickness), c, r - thickness / 2, r - thickness / 2);
        }
        else
        {
            double angle = -90;
            foreach (var s in _slices)
            {
                double sweep = 360 * s.Value / total;
                if (sweep <= 0.2) { angle += sweep; continue; }
                DrawArc(dc, c, r - thickness / 2, angle, Math.Min(sweep, 359.99), thickness, new SolidColorBrush(s.Color));
                angle += sweep;
            }
        }
        var v = Label(CenterValue, size * 0.11, Theme.Text, FontWeights.SemiBold);
        var t = Label(CenterTitle, Math.Max(10, size * 0.06));
        dc.DrawText(v, new Point(c.X - v.Width / 2, c.Y - v.Height / 2 - t.Height / 2));
        dc.DrawText(t, new Point(c.X - t.Width / 2, c.Y + v.Height / 2 - t.Height / 2));
    }

    private static void DrawArc(DrawingContext dc, Point c, double r, double startDeg, double sweepDeg, double thickness, Brush brush)
    {
        Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(startDeg), false, false);
            ctx.ArcTo(At(startDeg + sweepDeg), new Size(r, r), 0, sweepDeg > 180, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, new Pen(brush, thickness) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat }, g);
    }
}

/// <summary>When data is used: 7 weekdays × 24 hours.</summary>
public sealed class HeatmapChart : ChartBase
{
    private long[,] _grid = new long[7, 24];
    private string[] _rows = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };

    public void SetGrid(long[,] grid, DayOfWeek firstDay)
    {
        _grid = grid;
        _rows = Enumerable.Range(0, 7).Select(i => CultureInfo.CurrentCulture.DateTimeFormat.AbbreviatedDayNames[((int)firstDay + i) % 7]).ToArray();
        InvalidateVisual();
    }

    protected override void Render(DrawingContext dc)
    {
        double left = 40, bottom = 18;
        double cw = (ActualWidth - left) / 24, ch = (ActualHeight - bottom) / 7;
        long max = 1;
        foreach (var v in _grid) max = Math.Max(max, v);
        for (int d = 0; d < 7; d++)
        {
            var lbl = Label(_rows[d], 10.5);
            dc.DrawText(lbl, new Point(0, d * ch + ch / 2 - lbl.Height / 2));
            for (int hr = 0; hr < 24; hr++)
            {
                double f = _grid[d, hr] / (double)max;
                var col = Theme.DownColor;
                byte a = (byte)(f <= 0 ? 0 : 30 + 225 * Math.Sqrt(f));
                var rect = new Rect(left + hr * cw + 1, d * ch + 1, Math.Max(1, cw - 2), Math.Max(1, ch - 2));
                dc.DrawRoundedRectangle(Theme.Track, null, rect, 3, 3);
                if (a > 0) dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(a, col.R, col.G, col.B)), null, rect, 3, 3);
            }
        }
        foreach (int hr in new[] { 0, 6, 12, 18, 23 })
        {
            var lbl = Label(hr.ToString("00"), 10.5);
            dc.DrawText(lbl, new Point(left + hr * cw + cw / 2 - lbl.Width / 2, ActualHeight - lbl.Height));
        }
        if (Hover is Point p && p.X >= left && p.Y < ActualHeight - bottom)
        {
            int hr = Math.Clamp((int)((p.X - left) / cw), 0, 23), d = Math.Clamp((int)(p.Y / ch), 0, 6);
            DrawTooltip(dc, p, ($"{_rows[d]} {hr:00}:00–{(hr + 1) % 24:00}:00", null), (ByteFormatter.Format(_grid[d, hr], Units), Theme.Text));
        }
    }
}

/// <summary>Circular progress for plan usage.</summary>
public sealed class RingChart : ChartBase
{
    public double Percent { get; set; }
    public Brush Fill { get; set; } = Theme.Ok;

    protected override void Render(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        var c = new Point(ActualWidth / 2, ActualHeight / 2);
        double thickness = Math.Max(6, size * 0.1), r = size / 2 - thickness / 2 - 1;
        dc.DrawEllipse(null, new Pen(Theme.Track, thickness), c, r, r);
        double sweep = 360 * Math.Clamp(Percent, 0, 100) / 100;
        if (sweep > 0.5)
        {
            Point At(double deg) => new(c.X + r * Math.Cos(deg * Math.PI / 180), c.Y + r * Math.Sin(deg * Math.PI / 180));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(At(-90), false, false);
                ctx.ArcTo(At(-90 + Math.Min(sweep, 359.9)), new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            dc.DrawGeometry(null, new Pen(Fill, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }
        var t = Label(Ui.Percent(Percent), size * 0.2, Theme.Text, FontWeights.SemiBold);
        dc.DrawText(t, new Point(c.X - t.Width / 2, c.Y - t.Height / 2));
    }
}
