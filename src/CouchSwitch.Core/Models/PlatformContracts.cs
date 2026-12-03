using CouchSwitch.Services;

namespace CouchSwitch.Models;

public record DisplayResolutionMode(int Width, int Height, int RefreshRate, bool IsNative = false)
{
    public override string ToString() => IsNative
        ? $"{Width} x {Height} @ {RefreshRate}Hz (Native Recommended)"
        : $"{Width} x {Height} @ {RefreshRate}Hz";
}

public record DisplayTargetItem(
    string Token,
    string FriendlyName,
    string DevicePath,
    bool IsCurrentlyActive,
    int NativeWidth,
    int NativeHeight,
    int NativeHz)
{
    public override string ToString() => NativeWidth > 0
        ? $"{FriendlyName} ({Token} — {NativeWidth}x{NativeHeight}@{NativeHz}Hz)"
        : $"{FriendlyName} ({Token})";
}

public record AudioEndpointItem(string Id, string Name, bool IsDefault, bool IsStandby = false)
{
    public const string AutoTvHdmiId = "AUTO_TV_HDMI";

    public override string ToString()
    {
        if (Id == AutoTvHdmiId) return Name;
        if (IsDefault) return $"{Name} (Current)";
        if (IsStandby) return $"{Name} (TV Standby)";
        return Name;
    }
}

public record RawHardwareInfo(
    string GpuName,
    string GpuVendor,
    int GpuVramGb,
    string CpuName,
    int CpuCores,
    int CpuThreads,
    int SystemRamGb);

public interface IDisplayService
{
    string BackendName { get; }
    List<DisplayTargetItem> GetAvailableDisplays();
    List<DisplayResolutionMode> GetSupportedModesForDisplay(string? matchToken);
    bool IsDisplayAvailable(string matchToken);
    bool IsDisplayCurrentlyActive(string? matchToken);
    Task<bool> SwitchExclusiveAsync(string matchToken, int width, int height, int targetHz, bool isExternalFallback);
    (int Width, int Height, int RefreshRate) GetCurrentMode();
    int GetCurrentWidth();
}

public interface IAudioService
{
    List<AudioEndpointItem> GetPlaybackDevices(bool includeStandby = true);
    (bool Success, string ChosenName) SetDefaultPlaybackDevice(
        string? targetId,
        string? fallbackNameMatch,
        string? tvDisplayNameHint = null,
        string? avoidDeskAudioId = null);
}

public interface IHardwareProbe
{
    RawHardwareInfo Probe();
}

public interface IHotkeyService : IDisposable
{
    bool SupportsNativeGlobalHotkeys { get; }
    string HotkeySetupHint { get; }
    event Action? CouchHotkeyPressed;
    event Action? DeskHotkeyPressed;
    (bool CouchOk, bool DeskOk) ApplyHotkeys(string couchChord, string deskChord);
    void UnregisterAll();
    bool TryInstallDesktopShortcuts(string couchChord, string deskChord, out string message);
}

public interface IControllerWatcherService : IDisposable
{
    event Action<string>? ControllerNewlyConnected;
    event Action? ControllerChordTriggered;
    void Start(Func<TriggerConfig> configProvider);
    void Stop();
}

public interface ISessionWatcherService : IDisposable
{
    event Action? SessionEnded;
    Task LaunchCouchFrontendAsync(AppSettings settings, Action<string>? log = null);
    void CloseCouchFrontend();
    void StartWatching(TriggerConfig triggers, List<string> knownGameProcesses);
    void StopWatching();
    bool IsFrontendOpen(string launcher);
}

public interface IStartupService
{
    bool IsStartupEnabled();
    void SetStartupEnabled(bool enabled);
}

public interface IPlatformServices : IDisposable
{
    string PlatformName { get; }
    IDisplayService Display { get; }
    IAudioService Audio { get; }
    IHardwareProbe HardwareProbe { get; }
    IHotkeyService Hotkeys { get; }
    IControllerWatcherService Controllers { get; }
    ISessionWatcherService SessionWatcher { get; }
    IStartupService Startup { get; }
    void OpenFolderInFileManager(string folderPath);
}
