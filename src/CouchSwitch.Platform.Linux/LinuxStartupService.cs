using CouchSwitch.Models;

namespace CouchSwitch.Platform.Linux;

public class LinuxStartupService : IStartupService
{
    private static string DesktopEntryPath
    {
        get
        {
            string? xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            string configDir = !string.IsNullOrWhiteSpace(xdgConfig)
                ? xdgConfig
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            return Path.Combine(configDir, "autostart", "couchswitch.desktop");
        }
    }

    public bool IsStartupEnabled() => File.Exists(DesktopEntryPath);

    public void SetStartupEnabled(bool enabled)
    {
        try
        {
            string path = DesktopEntryPath;
            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath)) return;

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                string content =
                    "[Desktop Entry]\n" +
                    "Type=Application\n" +
                    "Name=CouchSwitch\n" +
                    "Comment=Living Room Console & Virtual HDMI-CEC\n" +
                    $"Exec=\"{exePath}\" --minimized\n" +
                    "Terminal=false\n" +
                    "X-GNOME-Autostart-enabled=true\n";
                File.WriteAllText(path, content);
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch { }
    }
}
