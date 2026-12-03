using System.Diagnostics;
using CouchSwitch.Models;

namespace CouchSwitch.Platform.Linux;

public sealed class LinuxPlatformServices : IPlatformServices
{
    public string PlatformName => "Linux";
    public IDisplayService Display { get; } = new LinuxDisplayService();
    public IAudioService Audio { get; } = new LinuxAudioService();
    public IHardwareProbe HardwareProbe { get; } = new LinuxHardwareProbe();
    public IHotkeyService Hotkeys { get; } = new LinuxHotkeyService();
    public IControllerWatcherService Controllers { get; } = new LinuxControllerWatcherService();
    public ISessionWatcherService SessionWatcher { get; } = new LinuxSessionWatcherService();
    public IStartupService Startup { get; } = new LinuxStartupService();

    public void OpenFolderInFileManager(string folderPath)
    {
        try
        {
            Directory.CreateDirectory(folderPath);
            if (LinuxProcessHelper.CommandExists("xdg-open"))
            {
                Process.Start(new ProcessStartInfo("xdg-open", folderPath) { UseShellExecute = false });
            }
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
