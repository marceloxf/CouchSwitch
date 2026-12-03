using CouchSwitch.Models;

namespace CouchSwitch.Platform.Linux;

public sealed class LinuxHotkeyService : IHotkeyService
{
    public bool SupportsNativeGlobalHotkeys => false;

    public string HotkeySetupHint =>
        "Wayland compositors manage global shortcuts. Click 'Install KDE Global Shortcuts' or bind 'CouchSwitch --couch' / '--desk' / '--toggle' in Desktop Settings.";

    public event Action? CouchHotkeyPressed { add { } remove { } }
    public event Action? DeskHotkeyPressed { add { } remove { } }

    public (bool CouchOk, bool DeskOk) ApplyHotkeys(string couchChord, string deskChord) => (false, false);

    public void UnregisterAll() { }

    public bool TryInstallDesktopShortcuts(string couchChord, string deskChord, out string message)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
            {
                message = "Could not determine CouchSwitch executable path.";
                return false;
            }

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appsDir = Path.Combine(home, ".local", "share", "applications");
            Directory.CreateDirectory(appsDir);

            string couchDesktop = Path.Combine(appsDir, "couchswitch-couch.desktop");
            string deskDesktop = Path.Combine(appsDir, "couchswitch-desk.desktop");

            string kdeCouch = ConvertToKdeShortcut(couchChord, "Ctrl+Alt+C");
            string kdeDesk = ConvertToKdeShortcut(deskChord, "Ctrl+Alt+M");

            File.WriteAllText(couchDesktop,
                $"[Desktop Entry]\nType=Application\nName=CouchSwitch: Switch to Couch Mode\nIcon=video-display\nExec=\"{exePath}\" --couch\nX-KDE-Shortcuts={kdeCouch}\nX-KDE-GlobalAccel-CommandShortcut=true\nNoDisplay=true\nCategories=Utility;\n");

            File.WriteAllText(deskDesktop,
                $"[Desktop Entry]\nType=Application\nName=CouchSwitch: Return to Desk Mode\nIcon=video-display\nExec=\"{exePath}\" --desk\nX-KDE-Shortcuts={kdeDesk}\nX-KDE-GlobalAccel-CommandShortcut=true\nNoDisplay=true\nCategories=Utility;\n");

            string kwrite = LinuxProcessHelper.CommandExists("kwriteconfig6") ? "kwriteconfig6"
                          : LinuxProcessHelper.CommandExists("kwriteconfig5") ? "kwriteconfig5"
                          : "";

            if (string.IsNullOrEmpty(kwrite))
            {
                message = $"Created desktop entries in {appsDir}. Bind them in your desktop shortcut settings.";
                return true;
            }

            LinuxProcessHelper.Run(kwrite, new[]
            {
                "--file", "kglobalshortcutsrc",
                "--group", "services",
                "--group", "couchswitch-couch.desktop",
                "--key", "_launch",
                $"{kdeCouch},none,CouchSwitch: Switch to Couch Mode"
            }, 3000);

            LinuxProcessHelper.Run(kwrite, new[]
            {
                "--file", "kglobalshortcutsrc",
                "--group", "services",
                "--group", "couchswitch-desk.desktop",
                "--key", "_launch",
                $"{kdeDesk},none,CouchSwitch: Return to Desk Mode"
            }, 3000);

            if (LinuxProcessHelper.CommandExists("kbuildsycoca6"))
            {
                LinuxProcessHelper.Run("kbuildsycoca6", Array.Empty<string>(), 5000);
            }

            string conflictNote = kdeCouch.Equals("Ctrl+Alt+T", StringComparison.OrdinalIgnoreCase)
                ? " Note: KDE Plasma binds Ctrl+Alt+T to Konsole by default — use Ctrl+Alt+C to avoid conflicts."
                : "";

            message = $"Registered KDE Plasma shortcuts ({kdeCouch} for Couch, {kdeDesk} for Desk). Open System Settings -> Keyboard -> Shortcuts -> CouchSwitch to verify or activate.{conflictNote}";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Failed to install desktop shortcuts: {ex.Message}";
            return false;
        }
    }

    private static string ConvertToKdeShortcut(string chord, string fallback)
    {
        string raw = string.IsNullOrWhiteSpace(chord) ? fallback : chord.Trim();
        var parts = raw.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p.ToUpperInvariant() switch
            {
                "CTRL" or "CONTROL" => "Ctrl",
                "ALT" => "Alt",
                "SHIFT" => "Shift",
                "WIN" or "WINDOWS" or "SUPER" or "META" => "Meta",
                _ => p.Length == 1 ? p.ToUpperInvariant() : p
            });
        return string.Join('+', parts);
    }

    public void Dispose() { }
}
