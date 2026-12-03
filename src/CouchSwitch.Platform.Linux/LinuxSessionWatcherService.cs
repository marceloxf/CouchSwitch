using System.Diagnostics;
using CouchSwitch.Models;
using CouchSwitch.Services;

namespace CouchSwitch.Platform.Linux;

public sealed class LinuxSessionWatcherService : ISessionWatcherService
{
    private CancellationTokenSource? _watchCts;
    private Process? _gamescopeProcess;

    public event Action? SessionEnded;

    public async Task LaunchCouchFrontendAsync(AppSettings settings, Action<string>? log = null)
    {
        var triggers = settings.Triggers;
        if (string.Equals(triggers.Launcher, "None", StringComparison.OrdinalIgnoreCase))
            return;

        if (string.Equals(triggers.Launcher, "GamescopeSteam", StringComparison.OrdinalIgnoreCase))
        {
            if (!LinuxProcessHelper.CommandExists("gamescope"))
            {
                log?.Invoke("Gamescope not found in PATH — falling back to Steam Big Picture.");
            }
            else
            {
                await Task.Delay(1200);
                var args = new List<string>
                {
                    "-W", settings.Couch.Width.ToString(),
                    "-H", settings.Couch.Height.ToString(),
                    "-r", settings.Couch.RefreshRate.ToString(),
                    "-f", "-e"
                };

                if (triggers.GamescopeEnableHdr)
                    args.Add("--hdr-enabled");

                if (!string.IsNullOrWhiteSpace(triggers.GamescopeExtraArgs))
                {
                    args.AddRange(triggers.GamescopeExtraArgs.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                }

                args.Add("--");
                args.Add("steam");
                args.Add("-gamepadui");

                log?.Invoke($"Launching Gamescope Steam session ({settings.Couch.Width}x{settings.Couch.Height} @ {settings.Couch.RefreshRate}Hz)...");
                var psi = new ProcessStartInfo("gamescope")
                {
                    UseShellExecute = false
                };
                foreach (string a in args) psi.ArgumentList.Add(a);
                _gamescopeProcess = Process.Start(psi);
                return;
            }
        }

        // Default: Steam Big Picture
        await Task.Delay(1400);
        log?.Invoke("Launching Steam Big Picture...");

        if (LinuxProcessHelper.CommandExists("steam"))
        {
            bool steamRunning = GameProfileService.IsAnyLinuxProcessMatching(new[] { "steamwebhelper", "/steam " });
            if (steamRunning)
            {
                Process.Start(new ProcessStartInfo("steam", "steam://open/bigpicture") { UseShellExecute = false });
            }
            else
            {
                Process.Start(new ProcessStartInfo("steam", "-bigpicture") { UseShellExecute = false });
            }
        }
        else if (LinuxProcessHelper.CommandExists("xdg-open"))
        {
            Process.Start(new ProcessStartInfo("xdg-open", "steam://open/bigpicture") { UseShellExecute = false });
        }
        else
        {
            log?.Invoke("Steam binary not found in PATH.");
        }
    }

    public void CloseCouchFrontend()
    {
        try
        {
            if (_gamescopeProcess != null && !_gamescopeProcess.HasExited)
            {
                _gamescopeProcess.Kill(entireProcessTree: true);
                _gamescopeProcess.Dispose();
                _gamescopeProcess = null;
            }
        }
        catch { }

        try
        {
            if (GameProfileService.IsAnyLinuxProcessMatching(new[] { "steamwebhelper" }) &&
                LinuxProcessHelper.CommandExists("steam"))
            {
                Process.Start(new ProcessStartInfo("steam", "steam://close/bigpicture") { UseShellExecute = false });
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

    public bool IsFrontendOpen(string launcher)
    {
        if (string.Equals(launcher, "GamescopeSteam", StringComparison.OrdinalIgnoreCase))
        {
            if (_gamescopeProcess != null && !_gamescopeProcess.HasExited)
                return true;
            return GameProfileService.IsAnyLinuxProcessMatching(new[] { "gamescope" });
        }

        if (string.Equals(launcher, "SteamBigPicture", StringComparison.OrdinalIgnoreCase))
        {
            // Check Gamescope or Steam Big Picture window / gamepadui mode
            if (GameProfileService.IsAnyLinuxProcessMatching(new[] { "-gamepadui", "-bigpicture" }))
                return true;

            // Check KWin/X11 window title when wmctrl is available
            if (LinuxProcessHelper.CommandExists("wmctrl"))
            {
                var (rc, stdOut, _) = LinuxProcessHelper.Run("wmctrl", new[] { "-l" }, 2000);
                if (rc == 0 && stdOut.Contains("Big Picture", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }

        return false;
    }

    private static bool IsAnyGameRunning(List<string> knownGameProcesses)
    {
        // Steam Linux reaper wraps all Steam Native and Proton games with "SteamLaunch AppId=<id>"
        if (GameProfileService.IsAnyLinuxProcessMatching(new[] { "SteamLaunch AppId=", "proton waitforexitandrun" }))
            return true;

        return GameProfileService.IsGameProcessRunning(knownGameProcesses);
    }

    public void Dispose()
    {
        StopWatching();
        try { _gamescopeProcess?.Dispose(); } catch { }
    }
}
