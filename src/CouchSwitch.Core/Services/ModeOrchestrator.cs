using CouchSwitch.Models;
using CouchSwitch.Services.Tv;

namespace CouchSwitch.Services;

public enum OperatingMode
{
    Desk,
    Couch
}

public sealed class ModeOrchestrator : IDisposable
{
    private readonly SemaphoreSlim _switchLock = new(1, 1);
    private readonly GenericTvController _genericTv = new();

    public AppSettings Settings { get; }
    public IPlatformServices Platform { get; }
    public IDisplayService Display => Platform.Display;
    public IAudioService Audio => Platform.Audio;
    public AndroidTvController AndroidTv { get; } = new();
    public GameProfileService GameProfiles { get; }
    public IHotkeyService Hotkeys => Platform.Hotkeys;
    public IControllerWatcherService Controllers => Platform.Controllers;
    public ISessionWatcherService SessionWatcher => Platform.SessionWatcher;
    public IStartupService Startup => Platform.Startup;

    public OperatingMode CurrentMode { get; private set; }
    public bool IsBusy { get; private set; }

    public event Action<string>? LogAdded;
    public event Action<OperatingMode, bool, string>? StateChanged;

    public ModeOrchestrator(AppSettings settings, IPlatformServices platform)
    {
        Settings = settings;
        Platform = platform;
        GameProfiles = new GameProfileService(platform.HardwareProbe);
        CurrentMode = DetectInitialMode();

        Hotkeys.CouchHotkeyPressed += () => _ = SwitchToCouchAsync("Global Hotkey");
        Hotkeys.DeskHotkeyPressed += () => _ = SwitchToDeskAsync("Global Panic Hotkey");

        Controllers.ControllerNewlyConnected += name =>
        {
            if (CurrentMode == OperatingMode.Desk && Settings.Triggers.AutoSwitchOnControllerConnect)
                _ = SwitchToCouchAsync($"Controller Connected ({name})");
        };

        Controllers.ControllerChordTriggered += () =>
        {
            if (CurrentMode == OperatingMode.Desk)
                _ = SwitchToCouchAsync("Controller Start+Back Hold");
            else
                _ = SwitchToDeskAsync("Controller Start+Back Hold");
        };

        SessionWatcher.SessionEnded += () =>
        {
            _ = SwitchToDeskAsync("Launcher & Games Closed");
        };
    }

    public void StartBackgroundServices()
    {
        if (Hotkeys.SupportsNativeGlobalHotkeys)
        {
            var (couchOk, deskOk) = Hotkeys.ApplyHotkeys(Settings.Triggers.CouchHotkey, Settings.Triggers.DeskHotkey);
            Log($"Global hotkeys active — Couch: {Settings.Triggers.CouchHotkey} ({(couchOk ? "OK" : "Busy")}), Desk: {Settings.Triggers.DeskHotkey} ({(deskOk ? "OK" : "Busy")}).");
        }
        else
        {
            Log($"Hotkey note: {Hotkeys.HotkeySetupHint}");
        }

        Controllers.Start(() => Settings.Triggers);

        if (CurrentMode == OperatingMode.Couch || SessionWatcher.IsFrontendOpen(Settings.Triggers.Launcher))
        {
            SessionWatcher.StartWatching(Settings.Triggers, GameProfiles.GetAllMonitoredProcessNames());
            Log("Detected active Couch session on startup — armed automatic Desk Mode revert.");
        }
    }

    public void ReloadTriggerBindings()
    {
        if (Hotkeys.SupportsNativeGlobalHotkeys)
        {
            Hotkeys.ApplyHotkeys(Settings.Triggers.CouchHotkey, Settings.Triggers.DeskHotkey);
        }
    }

    public Task ToggleModeAsync(string triggerSource = "CLI Toggle") =>
        CurrentMode == OperatingMode.Couch
            ? SwitchToDeskAsync(triggerSource)
            : SwitchToCouchAsync(triggerSource);

    public string GetStatusSummary()
    {
        var (w, h, hz) = Display.GetCurrentMode();
        string modeLabel = IsBusy ? "SWITCHING" : CurrentMode == OperatingMode.Couch ? "COUCH" : "DESK";
        return $"Mode: {modeLabel} | Display: {w}x{h}@{hz}Hz ({Display.BackendName}) | Platform: {Platform.PlatformName}";
    }

    public async Task SwitchToCouchAsync(string triggerSource = "Manual")
    {
        if (!await _switchLock.WaitAsync(0))
        {
            Log("A mode transition is already in progress.");
            return;
        }

        try
        {
            SetState(CurrentMode, true, "Switching to Couch Mode (TV)...");
            Log($"=== Couch Mode requested via {triggerSource} ===");

            ITvController tv = GetTvController();
            if (Settings.Tv.ControllerType == "AndroidTv" && Settings.Tv.WakeTvOnCouch)
            {
                Log($"Waking Smart TV ({Settings.Tv.IpAddress}) and selecting {Settings.Tv.HdmiLabel}...");
                await tv.WakeAndSwitchInputAsync(Settings.Tv);
                await Task.Delay(2000);
            }

            GameProfiles.ApplyAllProfiles(Settings, toCouchMode: true, Log);

            if (!string.IsNullOrWhiteSpace(Settings.Couch.DisplayToken) && !Display.IsDisplayAvailable(Settings.Couch.DisplayToken))
            {
                Log($"Waiting for TV HDMI handshake ({Settings.Couch.DisplayToken})...");
                for (int i = 0; i < 12; i++)
                {
                    await Task.Delay(1000);
                    if (Display.IsDisplayAvailable(Settings.Couch.DisplayToken)) break;
                }
            }

            Log($"Switching exclusively to TV ({Settings.Couch.Width}x{Settings.Couch.Height} @ {Settings.Couch.RefreshRate}Hz) via {Display.BackendName}...");
            bool displayOk = await Display.SwitchExclusiveAsync(
                Settings.Couch.DisplayToken,
                Settings.Couch.Width,
                Settings.Couch.Height,
                Settings.Couch.RefreshRate,
                isExternalFallback: true);

            var (curW, curH, curHz) = Display.GetCurrentMode();
            Log(displayOk
                ? $"TV display locked at {curW}x{curH} @ {curHz}Hz."
                : $"Display topology fallback applied ({curW}x{curH} @ {curHz}Hz).");

            await tv.ConfirmInputAsync(Settings.Tv);

            bool audioOk = false;
            string chosenAudio = "";
            for (int attempt = 0; attempt < 6; attempt++)
            {
                (audioOk, chosenAudio) = Audio.SetDefaultPlaybackDevice(
                    Settings.Couch.AudioDeviceId,
                    Settings.Couch.AudioDeviceName,
                    tvDisplayNameHint: Settings.Couch.DisplayName,
                    avoidDeskAudioId: Settings.Desk.AudioDeviceId);

                if (audioOk) break;
                await Task.Delay(1000);
            }

            Log(audioOk
                ? $"Audio routed to {chosenAudio}."
                : "Could not locate active TV audio endpoint (verify Couch Audio selection).");

            SetState(OperatingMode.Couch, false, "Couch Mode Active (TV)");
            await SessionWatcher.LaunchCouchFrontendAsync(Settings, Log);
            SessionWatcher.StartWatching(Settings.Triggers, GameProfiles.GetAllMonitoredProcessNames());

            Log("Couch Mode ready.");
        }
        catch (Exception ex)
        {
            Log($"Error switching to Couch Mode: {ex.Message}");
            SetState(CurrentMode, false, "Switch error — see activity log");
        }
        finally
        {
            _switchLock.Release();
        }
    }

    public async Task SwitchToDeskAsync(string triggerSource = "Manual")
    {
        if (!await _switchLock.WaitAsync(0))
        {
            Log("A mode transition is already in progress.");
            return;
        }

        try
        {
            SetState(CurrentMode, true, "Returning to Desk Mode...");
            Log($"=== Desk Mode requested via {triggerSource} ===");

            SessionWatcher.StopWatching();
            SessionWatcher.CloseCouchFrontend();

            Log($"Switching exclusively to Desk Monitor ({Settings.Desk.Width}x{Settings.Desk.Height} @ {Settings.Desk.RefreshRate}Hz) via {Display.BackendName}...");
            bool displayOk = await Display.SwitchExclusiveAsync(
                Settings.Desk.DisplayToken,
                Settings.Desk.Width,
                Settings.Desk.Height,
                Settings.Desk.RefreshRate,
                isExternalFallback: false);

            var (curW, curH, curHz) = Display.GetCurrentMode();
            Log(displayOk
                ? $"Desk monitor restored at {curW}x{curH} @ {curHz}Hz."
                : $"Display topology fallback applied ({curW}x{curH} @ {curHz}Hz).");

            bool audioOk = false;
            string chosenAudio = "";
            for (int attempt = 0; attempt < 3; attempt++)
            {
                (audioOk, chosenAudio) = Audio.SetDefaultPlaybackDevice(Settings.Desk.AudioDeviceId, Settings.Desk.AudioDeviceName);
                if (audioOk) break;
                await Task.Delay(700);
            }
            Log(audioOk ? $"Audio restored to {chosenAudio}." : "Desk audio device unchanged.");

            GameProfiles.ApplyAllProfiles(Settings, toCouchMode: false, Log);

            ITvController tv = GetTvController();
            if (Settings.Tv.ControllerType == "AndroidTv" && Settings.Tv.SleepTvOnDesk)
            {
                Log($"Putting Smart TV ({Settings.Tv.IpAddress}) into standby...");
                await tv.SleepTvAsync(Settings.Tv);
            }

            SetState(OperatingMode.Desk, false, "Desk Mode Active (Monitor)");
            Log("Desk Mode restored.");
        }
        catch (Exception ex)
        {
            Log($"Error switching to Desk Mode: {ex.Message}");
            SetState(CurrentMode, false, "Switch error — see activity log");
        }
        finally
        {
            _switchLock.Release();
        }
    }

    public void Log(string message)
    {
        string line = $"[{DateTime.Now:HH:mm:ss}] {message}";
        LogAdded?.Invoke(line);
    }

    private void SetState(OperatingMode mode, bool busy, string status)
    {
        CurrentMode = mode;
        IsBusy = busy;
        StateChanged?.Invoke(mode, busy, status);
    }

    private ITvController GetTvController() =>
        string.Equals(Settings.Tv.ControllerType, "AndroidTv", StringComparison.OrdinalIgnoreCase)
            ? AndroidTv
            : _genericTv;

    private OperatingMode DetectInitialMode()
    {
        if (!string.IsNullOrWhiteSpace(Settings.Couch.DisplayToken) &&
            Display.IsDisplayCurrentlyActive(Settings.Couch.DisplayToken) &&
            !Display.IsDisplayCurrentlyActive(Settings.Desk.DisplayToken))
        {
            return OperatingMode.Couch;
        }

        int w = Display.GetCurrentWidth();
        if (w > 0 && w == Settings.Couch.Width && Settings.Couch.Width != Settings.Desk.Width)
            return OperatingMode.Couch;

        return OperatingMode.Desk;
    }

    public void Dispose()
    {
        Platform.Dispose();
        _switchLock.Dispose();
    }
}
