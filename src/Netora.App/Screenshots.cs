using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Netora.App.Services;
using Netora.App.Views;
using Netora.Core;

namespace Netora.App;

/// <summary><c>NETORA.exe --screenshots &lt;dir&gt;</c>: renders every page in light and dark theme to PNG using synthetic
/// demo data (an in-memory database; nothing is written to the real one). Used to check the UI on a build machine
/// and for the README.</summary>
public static class Screenshots
{
    public static async Task RunAsync(App app, string dir)
    {
        int code = 0;
        try
        {
            Directory.CreateDirectory(dir);
            var settings = Settings.InMemory();
            settings.OnboardingDone = true;
            Charts.ChartBase.HoverEnabled = false;
            var store = new UsageStore(":memory:");
            DemoData.Seed(store, DateTimeOffset.Now, TimeZoneInfo.Local);
            app.InitDemo(settings, store);
            var model = app.Model;
            model.Refresh();
            model.InjectDemoLive();

            foreach (var dark in new[] { true, false })
            {
                string suffix = dark ? "dark" : "light";
                Theme.Apply(app, dark ? ThemeChoice.Dark : ThemeChoice.Light);
                var win = new DashboardWindow(model, app)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual,
                    Left = 0,
                    Top = 0,
                    Width = 1200,
                    Height = 820
                };
                win.Show();
                foreach (var (key, _, _) in DashboardWindow.PagesList)
                {
                    win.Select(key);
                    await Settle();
                    Save((FrameworkElement)win.Content, Path.Combine(dir, $"{key}-{suffix}.png"), Theme.Window);
                }
                win.Close();

                var fly = new FlyoutWindow(model, _ => { }, () => { }) { ShowActivated = false };
                fly.Show();
                await Settle();
                Save((FrameworkElement)fly.Content, Path.Combine(dir, $"flyout-{suffix}.png"), null);
                fly.Close();

                var meter = new SpeedMeterWindow(model, _ => { }, () => { }) { ShowActivated = false };
                meter.Show();
                await Settle();
                Save((FrameworkElement)meter.Content, Path.Combine(dir, $"speedmeter-{suffix}.png"), null);
                meter.Close();
            }
            File.WriteAllText(Path.Combine(dir, "README.txt"),
                "Rendered by NETORA.exe --screenshots with synthetic demo data (not real usage).\n");
        }
        catch (Exception e)
        {
            code = 1;
            try { File.WriteAllText(Path.Combine(dir, "error.txt"), e.ToString()); } catch { }
        }
        app.Shutdown(code);
    }

    private static async Task Settle()
    {
        await Task.Delay(600);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static void Save(FrameworkElement content, string path, Brush? background)
    {
        // Include the element's own margin (the flyout's shadow area) so nothing is clipped.
        double w = Math.Max(1, content.ActualWidth + content.Margin.Left + content.Margin.Right);
        double h = Math.Max(1, content.ActualHeight + content.Margin.Top + content.Margin.Bottom);
        const double scale = 1.5; // crisp output regardless of the build machine's DPI
        var rtb = new RenderTargetBitmap((int)(w * scale), (int)(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            if (background is not null) dc.DrawRectangle(background, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(0, 0, w, h));
        }
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
