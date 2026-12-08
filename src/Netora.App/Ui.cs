using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Netora.Core;

namespace Netora.App;

/// <summary>Small helpers for building the UI in code with consistent spacing and theme-aware colours.</summary>
public static class Ui
{
    public static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static class Glyphs
    {
        public const string Overview = "";
        public const string Live = "";
        public const string Apps = "";
        public const string Networks = "";
        public const string Plans = "";
        public const string Reports = "";
        public const string Settings = "";
        public const string WiFi = "";
        public const string Ethernet = "";
        public const string Cellular = "";
        public const string Offline = "";
        public const string Down = "";
        public const string Up = "";
        public const string Shield = "";
        public const string Info = "";
        public const string Add = "";
        public const string Edit = "";
        public const string Delete = "";
        public const string Export = "";
        public const string Print = "";
    }

    public static string NetworkGlyph(ConnectionKind kind) => kind switch
    {
        ConnectionKind.WiFi => Glyphs.WiFi,
        ConnectionKind.Ethernet => Glyphs.Ethernet,
        ConnectionKind.Cellular => Glyphs.Cellular,
        ConnectionKind.None => Glyphs.Offline,
        _ => Glyphs.Networks
    };

    public static TextBlock Text(string text, double size = 14, FontWeight? weight = null, Brush? brush = null, bool wrap = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal };
        if (brush is not null) t.Foreground = brush;
        else t.SetResourceReference(TextBlock.ForegroundProperty, "Netora.Text");
        if (wrap) t.TextWrapping = TextWrapping.Wrap;
        else t.TextTrimming = TextTrimming.CharacterEllipsis;
        return t;
    }

    public static TextBlock Sub(string text, double size = 12, bool wrap = false)
    {
        var t = Text(text, size, wrap: wrap);
        t.SetResourceReference(TextBlock.ForegroundProperty, "Netora.SubText");
        return t;
    }

    public static TextBlock Icon(string glyph, double size = 16, Brush? brush = null)
    {
        var t = new TextBlock { Text = glyph, FontFamily = IconFont, FontSize = size, VerticalAlignment = VerticalAlignment.Center };
        if (brush is not null) t.Foreground = brush;
        else t.SetResourceReference(TextBlock.ForegroundProperty, "Netora.Text");
        return t;
    }

    public static Border Card(UIElement child, double padding = 16)
    {
        var b = new Border
        {
            Child = child,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(padding)
        };
        b.SetResourceReference(Border.BackgroundProperty, "Netora.Card");
        b.SetResourceReference(Border.BorderBrushProperty, "Netora.CardStroke");
        return b;
    }

    public static StackPanel V(double spacing, params UIElement?[] children) => Stack(Orientation.Vertical, spacing, children);
    public static StackPanel H(double spacing, params UIElement?[] children) => Stack(Orientation.Horizontal, spacing, children);

    private static StackPanel Stack(Orientation o, double spacing, UIElement?[] children)
    {
        var p = new StackPanel { Orientation = o };
        bool first = true;
        foreach (var c in children)
        {
            if (c is null) continue;
            if (!first && c is FrameworkElement fe)
            {
                var m = fe.Margin;
                fe.Margin = o == Orientation.Vertical ? new Thickness(m.Left, m.Top + spacing, m.Right, m.Bottom)
                                                      : new Thickness(m.Left + spacing, m.Top, m.Right, m.Bottom);
            }
            if (o == Orientation.Horizontal && c is FrameworkElement h && h.VerticalAlignment == VerticalAlignment.Stretch)
                h.VerticalAlignment = VerticalAlignment.Center;
            p.Children.Add(c);
            first = false;
        }
        return p;
    }

    /// <summary>Equal-width columns with a gap.</summary>
    public static Grid Columns(double gap, params UIElement[] children)
    {
        var g = new Grid();
        for (int i = 0; i < children.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (children[i] is FrameworkElement fe && i > 0) fe.Margin = new Thickness(gap, 0, 0, 0);
            Grid.SetColumn(children[i], i);
            g.Children.Add(children[i]);
        }
        return g;
    }

    /// <summary>Columns with explicit widths (GridLength.Auto, star, or pixels).</summary>
    public static Grid Row(params (GridLength Width, UIElement Child)[] cells)
    {
        var g = new Grid();
        for (int i = 0; i < cells.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = cells[i].Width });
            Grid.SetColumn(cells[i].Child, i);
            g.Children.Add(cells[i].Child);
        }
        return g;
    }

    public static GridLength Star(double v = 1) => new(v, GridUnitType.Star);
    public static GridLength Px(double v) => new(v);
    public static GridLength Auto => GridLength.Auto;

    public static Button Button(string text, Action onClick, bool accent = false, string? glyph = null)
    {
        object content = glyph is null ? text : H(8, Icon(glyph, 14), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Content = content, Padding = new Thickness(14, 6, 14, 6), MinWidth = 0 };
        if (accent && Application.Current?.TryFindResource("AccentButtonStyle") is Style s) b.Style = s;
        b.Click += (_, _) => onClick();
        return b;
    }

    public static ComboBox Combo<T>(IEnumerable<(string Label, T Value)> items, T selected, Action<T> changed, double width = 180)
    {
        var c = new ComboBox { MinWidth = width, HorizontalAlignment = HorizontalAlignment.Left };
        int index = 0, i = 0;
        foreach (var (label, value) in items)
        {
            c.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            if (EqualityComparer<T>.Default.Equals(value, selected)) index = i;
            i++;
        }
        c.SelectedIndex = index;
        c.SelectionChanged += (_, _) => { if (c.SelectedItem is ComboBoxItem { Tag: T v }) changed(v); };
        return c;
    }

    public static CheckBox Check(string label, bool value, Action<bool> changed)
    {
        var c = new CheckBox { Content = label, IsChecked = value };
        c.Checked += (_, _) => changed(true);
        c.Unchecked += (_, _) => changed(false);
        return c;
    }

    /// <summary>A thin horizontal bar showing <paramref name="fraction"/> (0–1).</summary>
    public static FrameworkElement Bar(double fraction, Brush fill, double height = 6)
    {
        fraction = double.IsFinite(fraction) ? Math.Clamp(fraction, 0, 1) : 0;
        var g = new Grid { Height = height };
        var track = new Border { CornerRadius = new CornerRadius(height / 2) };
        track.SetResourceReference(Border.BackgroundProperty, "Netora.Track");
        g.Children.Add(track);
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(fraction, 0.0001), GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(1 - fraction, 0.0001), GridUnitType.Star) });
        Grid.SetColumnSpan(track, 2);
        if (fraction > 0)
            g.Children.Add(new Border { Background = fill, CornerRadius = new CornerRadius(height / 2) });
        return g;
    }

    /// <summary>A headline number with a caption: used for stat tiles.</summary>
    public static Border Stat(string caption, string value, string? detail = null, Brush? accent = null, string? glyph = null)
    {
        var head = glyph is null ? (UIElement)Sub(caption) : H(6, Icon(glyph, 13, accent), Sub(caption));
        var v = V(4, head, Text(value, 26, FontWeights.SemiBold), detail is null ? null : Sub(detail));
        return Card(v);
    }

    public static Border Banner(string message, string? actionText = null, Action? action = null)
    {
        var row = Row((Auto, Icon(Glyphs.Info, 16, Theme.Warn)),
                      (Star(), (UIElement)new Border { Margin = new Thickness(10, 0, 10, 0), Child = Text(message, 13, wrap: true) }),
                      (Auto, actionText is null || action is null ? (UIElement)new Border() : Button(actionText, action)));
        var card = Card(row, 12);
        card.BorderBrush = Theme.Warn;
        return card;
    }

    public static TextBlock Header(string text) => Text(text, 28, FontWeights.SemiBold);
    public static TextBlock Section(string text) => Text(text, 16, FontWeights.SemiBold);

    public static string Fmt(long bytes, UnitStyle u) => ByteFormatter.Format(bytes, u);
    public static string Rate(double bps, UnitStyle u) => ByteFormatter.Rate(bps, u);

    public static string Percent(double p) => p >= 10 || p == 0 ? $"{p:0}%" : $"{p:0.0}%";

    /// <summary>Applies a vertical gap below an element.</summary>
    public static T Gap<T>(this T e, double bottom) where T : FrameworkElement
    {
        var m = e.Margin;
        e.Margin = new Thickness(m.Left, m.Top, m.Right, bottom);
        return e;
    }

    public static UniformGrid Tiles(int columns, params UIElement[] children)
    {
        var g = new UniformGrid { Columns = columns };
        foreach (var c in children)
        {
            if (c is FrameworkElement fe) fe.Margin = new Thickness(0, 0, 12, 12);
            g.Children.Add(c);
        }
        g.Margin = new Thickness(0, 0, -12, -12);
        return g;
    }
}

public static class Fluent
{
    /// <summary>Configure an object inline: <c>new X().Also(x => x.Prop = 1)</c>.</summary>
    public static T Also<T>(this T obj, Action<T> configure) { configure(obj); return obj; }
}
