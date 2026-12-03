using System.Diagnostics;
using CouchSwitch.Models;

namespace CouchSwitch.Platform.Windows;

public sealed class WindowsPlatformServices : IPlatformServices
{
    public string PlatformName => "Windows";
    public IDisplayService Display { get; } = new WindowsDisplayService();
    public IAudioService Audio { get; } = new WindowsAudioService();
    public IHardwareProbe HardwareProbe { get; } = new WindowsHardwareProbe();
    public IHotkeyService Hotkeys { get; } = new WindowsHotkeyService();
    public IControllerWatcherService Controllers { get; } = new WindowsControllerWatcherService();
    public ISessionWatcherService SessionWatcher { get; } = new WindowsSessionWatcherService();
    public IStartupService Startup { get; } = new WindowsStartupService();

    public void OpenFolderInFileManager(string folderPath)
    {
        try
        {
            Directory.CreateDirectory(folderPath);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{folderPath}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public void Dispose()
    {
        SessionWatcher.Dispose();
        Controllers.Dispose();
        Hotkeys.Dispose();
    }
}
