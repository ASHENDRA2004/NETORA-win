using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace Netora.App.Services;

/// <summary>Start at sign-in. A normal start uses the per-user Run key. "With administrator rights" uses a scheduled
/// task with highest privileges (created while elevated), so per-app monitoring starts without a UAC prompt.</summary>
public static class StartupManager
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "NETORA";
    private const string TaskName = "NETORA";

    private static string ExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "NETORA.exe");

    public static bool RunKeyEnabled
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(ValueName) is string;
        }
    }

    public static void SetRunKey(bool enabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) k.SetValue(ValueName, $"\"{ExePath}\" --background");
        else if (k.GetValue(ValueName) is not null) k.DeleteValue(ValueName, false);
    }

    public static bool ElevatedTaskExists => RunSchtasks($"/Query /TN \"{TaskName}\"") == 0;

    /// <summary>Requires the current process to be elevated.</summary>
    public static bool SetElevatedTask(bool enabled)
    {
        if (!enabled) return RunSchtasks($"/Delete /TN \"{TaskName}\" /F") == 0;
        string user = Environment.UserDomainName + "\\" + Environment.UserName;
        int code = RunSchtasks($"/Create /TN \"{TaskName}\" /TR \"\\\"{ExePath}\\\" --background\" /SC ONLOGON /RU \"{user}\" /RL HIGHEST /IT /F");
        return code == 0;
    }

    public static bool IsEnabled => RunKeyEnabled || ElevatedTaskExists;

    private static int RunSchtasks(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            if (p is null) return -1;
            p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            p.WaitForExit(10_000);
            return p.HasExited ? p.ExitCode : -1;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>Starts a new elevated copy (UAC prompt) that takes over once this process exits.
    /// Returns false if the user declined the prompt.</summary>
    public static bool RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(ExePath, $"--wait-for {Environment.ProcessId}")
            {
                UseShellExecute = true,
                Verb = "runas"
            });
            return true;
        }
        catch (Win32Exception)
        {
            return false; // UAC cancelled
        }
    }

    public static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    public static void OpenFolder(string path)
    {
        try { Directory.CreateDirectory(path); Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true }); } catch { }
    }
}

/// <summary>Only one NETORA runs per user (two would double-count). A second launch asks the first to show its dashboard.</summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\NETORA.SingleInstance";
    private const string EventName = @"Local\NETORA.ShowDashboard";
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _show;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(Mutex mutex, EventWaitHandle show) { _mutex = mutex; _show = show; }

    /// <summary>Returns null if another instance owns the mutex (after signalling it to show itself).</summary>
    public static SingleInstance? TryAcquire(TimeSpan wait)
    {
        var mutex = new Mutex(false, MutexName);
        bool owned;
        try { owned = mutex.WaitOne(wait); }
        catch (AbandonedMutexException) { owned = true; } // previous instance crashed
        var show = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        if (!owned)
        {
            show.Set();
            show.Dispose();
            mutex.Dispose();
            return null;
        }
        return new SingleInstance(mutex, show);
    }

    public void OnShowRequested(Action action) =>
        _registration = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => action(), null, Timeout.Infinite, false);

    public void Dispose()
    {
        _registration?.Unregister(null);
        try { _mutex.ReleaseMutex(); } catch { }
        _mutex.Dispose();
        _show.Dispose();
    }
}
