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
            string steamArg = steamRunning ? "steam://open/bigpicture" : "-bigpicture";
            StartDetachedSilent("steam", steamArg);
        }
        else if (LinuxProcessHelper.CommandExists("xdg-open"))
        {
            StartDetachedSilent("xdg-open", "steam://open/bigpicture");
        }
        else
        {
            log?.Invoke("Steam binary not found in PATH.");
        }
    }

    private static void StartDetachedSilent(string command, string argument)
    {
        string escapedCmd = command.Replace("'", "'\\''");
        string escapedArg = argument.Replace("'", "'\\''");
        var psi = new ProcessStartInfo("/bin/sh")
        {
            UseShellExecute = false
        };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add($"'{escapedCmd}' '{escapedArg}' >/dev/null 2>&1 &");
        Process.Start(psi);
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
            if (IsSteamBigPictureWindowOpen() && LinuxProcessHelper.CommandExists("steam"))
            {
                StartDetachedSilent("steam", "steam://close/bigpicture");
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
            for (int i = 0; i < 60 && !ct.IsCancellationRequested; i++)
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
            return IsSteamBigPictureWindowOpen();
        }

        return false;
    }

    private static bool IsSteamBigPictureWindowOpen()
    {
        // Primary: inspect X11 / XWayland window list via xprop (Steam runs via XWayland on Linux)
        if (LinuxProcessHelper.CommandExists("xprop"))
        {
            var (rc, stdOut, _) = LinuxProcessHelper.Run("xprop", new[] { "-root", "_NET_CLIENT_LIST" }, 2000);
            if (rc == 0 && !string.IsNullOrWhiteSpace(stdOut))
            {
                int hashIdx = stdOut.IndexOf('#');
                if (hashIdx >= 0)
                {
                    var windowIds = stdOut[(hashIdx + 1)..]
                        .Split(new[] { ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                    foreach (string wid in windowIds)
                    {
                        var (wrc, wOut, _) = LinuxProcessHelper.Run("xprop", new[] { "-id", wid, "WM_CLASS", "_NET_WM_NAME", "WM_NAME" }, 1500);
                        if (wrc != 0 || string.IsNullOrWhiteSpace(wOut)) continue;

                        bool isSteam = wOut.Contains("steam", StringComparison.OrdinalIgnoreCase);
                        bool isBigPicture = wOut.Contains("Big Picture", StringComparison.OrdinalIgnoreCase);
                        if (isSteam && isBigPicture)
                            return true;
                    }
                    return false;
                }
            }
        }

        // Fallback: wmctrl window list
        if (LinuxProcessHelper.CommandExists("wmctrl"))
        {
            var (rc, stdOut, _) = LinuxProcessHelper.Run("wmctrl", new[] { "-l" }, 2000);
            if (rc == 0 && stdOut.Contains("Big Picture", StringComparison.OrdinalIgnoreCase))
                return true;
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
