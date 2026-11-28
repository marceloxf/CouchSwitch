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

    public AppSettings Settings { get; private set; }
    public DisplayService Display { get; } = new();
    public AudioService Audio { get; } = new();
    public AndroidTvController AndroidTv { get; } = new();
    public GameProfileService GameProfiles { get; } = new();
    public HotkeyService Hotkeys { get; } = new();
    public ControllerWatcherService Controllers { get; } = new();
    public SessionWatcherService SessionWatcher { get; } = new();

    public OperatingMode CurrentMode { get; private set; }
    public bool IsBusy { get; private set; }

    public event Action<string>? LogAdded;
    public event Action<OperatingMode, bool, string>? StateChanged;

    public ModeOrchestrator(AppSettings settings)
    {
        Settings = settings;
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
            if (CurrentMode == OperatingMode.Couch)
                _ = SwitchToDeskAsync("Launcher & Games Closed");
        };
    }

    public void StartBackgroundServices()
    {
        var (couchOk, deskOk) = Hotkeys.ApplyHotkeys(Settings.Triggers.CouchHotkey, Settings.Triggers.DeskHotkey);
        Log($"Global hotkeys active — Couch: {Settings.Triggers.CouchHotkey} ({(couchOk ? "OK" : "Busy")}), Desk: {Settings.Triggers.DeskHotkey} ({(deskOk ? "OK" : "Busy")}).");
        Controllers.Start(() => Settings.Triggers);
    }

    public void ReloadTriggerBindings()
    {
        Hotkeys.ApplyHotkeys(Settings.Triggers.CouchHotkey, Settings.Triggers.DeskHotkey);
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
            }

            GameProfiles.ApplyAllProfiles(Settings, toCouchMode: true, Log);

            if (!string.IsNullOrWhiteSpace(Settings.Couch.DisplayToken) && !Display.IsDisplayAvailable(Settings.Couch.DisplayToken))
            {
                Log($"Waiting for TV HDMI handshake ({Settings.Couch.DisplayToken})...");
                for (int i = 0; i < 10; i++)
                {
                    await Task.Delay(1000);
                    if (Display.IsDisplayAvailable(Settings.Couch.DisplayToken)) break;
                }
            }

            Log($"Switching exclusively to TV ({Settings.Couch.Width}x{Settings.Couch.Height} @ {Settings.Couch.RefreshRate}Hz)...");
            bool displayOk = await Display.SwitchExclusiveAsync(
                Settings.Couch.DisplayToken,
                Settings.Couch.Width,
                Settings.Couch.Height,
                Settings.Couch.RefreshRate,
                isExternalFallback: true);

            Log(displayOk
                ? $"TV display locked at {Settings.Couch.Width}x{Settings.Couch.Height} @ {Settings.Couch.RefreshRate}Hz."
                : "Display topology command returned non-zero; applied best available resolution.");

            bool audioOk = Audio.SetDefaultPlaybackDevice(Settings.Couch.AudioDeviceId, Settings.Couch.AudioDeviceName);
            if (!audioOk)
            {
                await Task.Delay(1500);
                audioOk = Audio.SetDefaultPlaybackDevice(Settings.Couch.AudioDeviceId, Settings.Couch.AudioDeviceName);
            }
            Log(audioOk ? $"Audio routed to {Settings.Couch.AudioDeviceName}." : "Audio device unchanged (check Couch audio selection).");

            await tv.ConfirmInputAsync(Settings.Tv);

            await SessionWatcher.LaunchCouchFrontendAsync(Settings.Triggers, Log);
            SessionWatcher.StartWatching(Settings.Triggers, GameProfiles.GetAllMonitoredProcessNames());

            SetState(OperatingMode.Couch, false, "Couch Mode Active (TV)");
            Log("Couch Mode ready! Enjoy your console session.");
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

            Log($"Switching exclusively to Desk Monitor ({Settings.Desk.Width}x{Settings.Desk.Height} @ {Settings.Desk.RefreshRate}Hz)...");
            bool displayOk = await Display.SwitchExclusiveAsync(
                Settings.Desk.DisplayToken,
                Settings.Desk.Width,
                Settings.Desk.Height,
                Settings.Desk.RefreshRate,
                isExternalFallback: false);

            Log(displayOk ? "Desk monitor & refresh rate restored." : "Display topology command returned non-zero.");

            bool audioOk = Audio.SetDefaultPlaybackDevice(Settings.Desk.AudioDeviceId, Settings.Desk.AudioDeviceName);
            Log(audioOk ? $"Audio restored to {Settings.Desk.AudioDeviceName}." : "Desk audio device unchanged.");

            GameProfiles.ApplyAllProfiles(Settings, toCouchMode: false, Log);

            ITvController tv = GetTvController();
            if (Settings.Tv.ControllerType == "AndroidTv" && Settings.Tv.SleepTvOnDesk)
            {
                Log($"Putting Smart TV ({Settings.Tv.IpAddress}) into standby...");
                await tv.SleepTvAsync(Settings.Tv);
            }

            SetState(OperatingMode.Desk, false, "Desk Mode Active (Monitor)");
            Log("Welcome back to Desk Mode.");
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
        int w = Display.GetCurrentWidth();
        if (w > 0 && w == Settings.Couch.Width && Settings.Couch.Width != Settings.Desk.Width)
            return OperatingMode.Couch;
        return OperatingMode.Desk;
    }

    public void Dispose()
    {
        SessionWatcher.Dispose();
        Controllers.Dispose();
        Hotkeys.Dispose();
        _switchLock.Dispose();
    }
}
