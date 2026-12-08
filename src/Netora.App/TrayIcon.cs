using Netora.Core;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace Netora.App;

/// <summary>The notification-area icon. Windows cannot show live text in the tray, so the icon's arrows light up with
/// activity and the tooltip carries the speeds; the floating speed meter is the always-visible option.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly AppModel _model;
    private readonly Dictionary<(bool Down, bool Up, bool Offline, bool Light), Drawing.Icon> _icons = new();
    private (bool, bool, bool, bool) _current = (false, false, false, false);
    private Action? _balloonAction;
    private string _lastText = "";

    public TrayIcon(AppModel model, Action onLeftClick, Action<string> onOpenPage, Action onToggleMeter, Action onQuit)
    {
        _model = model;
        _icon = new Forms.NotifyIcon { Text = "NETORA", Visible = false };
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) onLeftClick(); };
        _icon.BalloonTipClicked += (_, _) => { var a = _balloonAction; _balloonAction = null; a?.Invoke(); };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open dashboard", null, (_, _) => onOpenPage("overview"));
        menu.Items.Add("Live monitor", null, (_, _) => onOpenPage("live"));
        menu.Items.Add("Reports", null, (_, _) => onOpenPage("reports"));
        var meter = new Forms.ToolStripMenuItem("Show speed meter") { CheckOnClick = false };
        meter.Click += (_, _) => onToggleMeter();
        menu.Items.Add(meter);
        menu.Items.Add("Settings", null, (_, _) => onOpenPage("settings"));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit NETORA", null, (_, _) => onQuit());
        menu.Opening += (_, _) => meter.Checked = model.Settings.ShowSpeedMeter;
        _icon.ContextMenuStrip = menu;

        Update();
        _icon.Visible = true;
    }

    public void Update()
    {
        var s = _model.Last;
        var u = _model.Settings.Units;
        bool offline = !_model.Network.IsConnected;
        bool down = s is not null && s.Down > 15_000;
        bool up = s is not null && s.Up > 15_000;
        var key = (down, up, offline, Theme.TaskbarIsLight());
        if (!key.Equals(_current) || _icon.Icon is null)
        {
            _current = key;
            if (!_icons.TryGetValue(key, out var icon)) _icons[key] = icon = Render(key.Item1, key.Item2, key.Item3, key.Item4);
            _icon.Icon = icon;
        }
        string text = offline
            ? $"NETORA · Offline\nToday {Ui.Fmt(_model.Today.Total, u)}"
            : $"NETORA · {_model.Network.Name}\n↓ {Ui.Rate(s?.Down ?? 0, u)}   ↑ {Ui.Rate(s?.Up ?? 0, u)}\nToday {Ui.Fmt(_model.Today.Total, u)}";
        if (text.Length > 127) text = text[..127];
        if (text != _lastText) { _icon.Text = text; _lastText = text; }
    }

    public void Notify(string title, string message, Action? onClick = null)
    {
        _balloonAction = onClick;
        _icon.ShowBalloonTip(8000, title, message, Forms.ToolTipIcon.None);
    }

    /// <summary>Draws a down arrow and an up arrow; each lights up in NETORA's colour while that direction is busy.</summary>
    private static Drawing.Icon Render(bool down, bool up, bool offline, bool lightTaskbar)
    {
        int size = Math.Max(16, Forms.SystemInformation.SmallIconSize.Width);
        using var bmp = new Drawing.Bitmap(size, size);
        using (var g = Drawing.Graphics.FromImage(bmp))
        {
            g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Drawing.Color.Transparent);
            var idle = lightTaskbar ? Drawing.Color.FromArgb(255, 32, 32, 32) : Drawing.Color.FromArgb(255, 245, 245, 245);
            var dim = Drawing.Color.FromArgb(offline ? 110 : 255, idle);
            var downColor = down ? Drawing.Color.FromArgb(255, Theme.DownColor.R, Theme.DownColor.G, Theme.DownColor.B) : dim;
            var upColor = up ? Drawing.Color.FromArgb(255, Theme.UpColor.R, Theme.UpColor.G, Theme.UpColor.B) : dim;
            float s = size / 16f;
            DrawArrow(g, downColor, 4.5f * s, 2f * s, 14f * s, s, pointsDown: true);
            DrawArrow(g, upColor, 11.5f * s, 2f * s, 14f * s, s, pointsDown: false);
            if (offline)
            {
                using var pen = new Drawing.Pen(idle, 1.6f * s);
                g.DrawLine(pen, 2 * s, 14 * s, 14 * s, 2 * s);
            }
        }
        var h = bmp.GetHicon();
        try
        {
            using var tmp = Drawing.Icon.FromHandle(h);
            return (Drawing.Icon)tmp.Clone();
        }
        finally
        {
            Services.Native.DestroyIcon(h);
        }
    }

    private static void DrawArrow(Drawing.Graphics g, Drawing.Color color, float x, float top, float bottom, float s, bool pointsDown)
    {
        using var pen = new Drawing.Pen(color, 2.2f * s) { StartCap = Drawing.Drawing2D.LineCap.Round, EndCap = Drawing.Drawing2D.LineCap.Round };
        using var brush = new Drawing.SolidBrush(color);
        float head = 3.6f * s;
        if (pointsDown)
        {
            g.DrawLine(pen, x, top, x, bottom - head);
            g.FillPolygon(brush, new[] { new Drawing.PointF(x - head, bottom - head - 0.5f * s), new Drawing.PointF(x + head, bottom - head - 0.5f * s), new Drawing.PointF(x, bottom) });
        }
        else
        {
            g.DrawLine(pen, x, top + head, x, bottom);
            g.FillPolygon(brush, new[] { new Drawing.PointF(x - head, top + head + 0.5f * s), new Drawing.PointF(x + head, top + head + 0.5f * s), new Drawing.PointF(x, top) });
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        foreach (var i in _icons.Values) i.Dispose();
    }
}
