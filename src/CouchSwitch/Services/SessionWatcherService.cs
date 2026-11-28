using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using CouchSwitch.Models;
using Microsoft.Win32;

namespace CouchSwitch.Services;

public sealed class SessionWatcherService : IDisposable
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    private const uint WM_CLOSE = 0x0010;

    private CancellationTokenSource? _watchCts;

    public event Action? SessionEnded;

    public async Task LaunchCouchFrontendAsync(TriggerConfig triggers, Action<string>? log = null)
    {
        if (string.Equals(triggers.Launcher, "None", StringComparison.OrdinalIgnoreCase))
            return;

        if (string.Equals(triggers.Launcher, "Playnite", StringComparison.OrdinalIgnoreCase))
        {
            string? exe = ResolvePlaynitePath(triggers.PlaynitePath);
            if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
            {
                await Task.Delay(1200);
                log?.Invoke("Launching Playnite Fullscreen...");
                string args = exe.EndsWith("Playnite.FullscreenApp.exe", StringComparison.OrdinalIgnoreCase) ? "" : "--startfullscreen";
                Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
            }
            else
            {
                log?.Invoke("Playnite executable not found. Configure its path in Games & Triggers.");
            }
            return;
        }

        // Default: Steam Big Picture
        if (FindBigPictureWindows().Count > 0)
        {
            log?.Invoke("Closing misplaced Steam Big Picture window before re-opening on TV...");
            CloseCouchFrontend();
            await Task.Delay(1800);
        }
        else
        {
            // Give Windows DWM & Steam SDL 1.5s to register the new primary TV display (WM_DISPLAYCHANGE)
            await Task.Delay(1500);
        }

        log?.Invoke("Launching Steam Big Picture...");
        Process.Start(new ProcessStartInfo("steam://open/bigpicture") { UseShellExecute = true });
    }

    public void CloseCouchFrontend()
    {
        try
        {
            if (FindBigPictureWindows().Count > 0)
            {
                Process.Start(new ProcessStartInfo("steam://close/bigpicture") { UseShellExecute = true });
            }
        }
        catch { }

        foreach (IntPtr hwnd in FindBigPictureWindows())
        {
            PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }

        try
        {
            foreach (var proc in Process.GetProcessesByName("Playnite.FullscreenApp"))
            {
                if (proc.MainWindowHandle != IntPtr.Zero)
                    PostMessage(proc.MainWindowHandle, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }
        }
        catch { }
    }

    public void StartWatching(TriggerConfig triggers, List<string> knownGameProcesses)
    {
        StopWatching();
        if (!triggers.AutoRevertOnLauncherExit || string.Equals(triggers.Launcher, "None", StringComparison.OrdinalIgnoreCase))
            return;

        _watchCts = new CancellationTokenSource();
        string launcher = triggers.Launcher;
        _ = Task.Run(() => MonitorLoopAsync(launcher, knownGameProcesses, _watchCts.Token));
    }

    public void StopWatching()
    {
        _watchCts?.Cancel();
        _watchCts?.Dispose();
        _watchCts = null;
    }

    private async Task MonitorLoopAsync(string launcher, List<string> knownGameProcesses, CancellationToken ct)
    {
        try
        {
            bool seenActive = false;
            for (int i = 0; i < 40 && !ct.IsCancellationRequested; i++)
            {
                if (IsFrontendOpen(launcher))
                {
                    seenActive = true;
                    break;
                }
                await Task.Delay(1000, ct);
            }

            if (!seenActive || ct.IsCancellationRequested) return;

            int closedChecks = 0;
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
            while (!ct.IsCancellationRequested && await timer.WaitForNextTickAsync(ct))
            {
                bool frontendOpen = IsFrontendOpen(launcher);
                bool gameRunning = IsAnyGameRunning(knownGameProcesses);

                if (!frontendOpen && !gameRunning)
                {
                    closedChecks++;
                    if (closedChecks >= 2)
                    {
                        SessionEnded?.Invoke();
                        return;
                    }
                }
                else
                {
                    closedChecks = 0;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    public static bool IsFrontendOpen(string launcher)
    {
        if (string.Equals(launcher, "Playnite", StringComparison.OrdinalIgnoreCase))
        {
            try { return Process.GetProcessesByName("Playnite.FullscreenApp").Length > 0; }
            catch { return false; }
        }
        return FindBigPictureWindows().Count > 0;
    }

    private static List<IntPtr> FindBigPictureWindows()
    {
        var handles = new List<IntPtr>();
        var steamPids = new HashSet<uint>();
        try
        {
            foreach (var p in Process.GetProcessesByName("steamwebhelper"))
                steamPids.Add((uint)p.Id);
            foreach (var p in Process.GetProcessesByName("steam"))
                steamPids.Add((uint)p.Id);
        }
        catch { }

        if (steamPids.Count == 0) return handles;

        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;

            GetWindowThreadProcessId(hWnd, out uint pid);
            if (!steamPids.Contains(pid)) return true;

            var sb = new StringBuilder(256);
            if (GetWindowText(hWnd, sb, sb.Capacity) > 0)
            {
                string title = sb.ToString();
                if (title.Contains("Big Picture", StringComparison.OrdinalIgnoreCase))
                {
                    if (GetWindowRect(hWnd, out RECT r) && (r.Right - r.Left) >= 640 && (r.Bottom - r.Top) >= 480)
                        handles.Add(hWnd);
                }
            }
            return true;
        }, IntPtr.Zero);
        return handles;
    }

    private static bool IsAnyGameRunning(List<string> knownGameProcesses)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("RunningAppID") is int appId && appId > 0)
                return true;
        }
        catch { }

        foreach (string procName in knownGameProcesses)
        {
            try
            {
                if (Process.GetProcessesByName(procName).Length > 0)
                    return true;
            }
            catch { }
        }
        return false;
    }

    private static string? ResolvePlaynitePath(string configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string full = Path.Combine(local, "Playnite", "Playnite.FullscreenApp.exe");
        if (File.Exists(full)) return full;

        string desk = Path.Combine(local, "Playnite", "Playnite.DesktopApp.exe");
        return File.Exists(desk) ? desk : null;
    }

    public void Dispose() => StopWatching();
}
