using System.Text.Json;

namespace CouchSwitch.Models;

public class DisplayProfileConfig
{
    public string DisplayToken { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    public int RefreshRate { get; set; } = 60;
    public string AudioDeviceId { get; set; } = "";
    public string AudioDeviceName { get; set; } = "";
}

public class SmartTvConfig
{
    public string ControllerType { get; set; } = "AndroidTv"; // "AndroidTv" | "None"
    public string FriendlyName { get; set; } = "";
    public string IpAddress { get; set; } = "";
    public string MacAddress { get; set; } = "";
    public string HdmiUri { get; set; } = "";
    public string HdmiLabel { get; set; } = "HDMI 1";
    public string AdbPath { get; set; } = "";
    public bool WakeTvOnCouch { get; set; } = true;
    public bool SleepTvOnDesk { get; set; } = true;
}

public class TriggerConfig
{
    public string Launcher { get; set; } = "SteamBigPicture"; // "SteamBigPicture" | "GamescopeSteam" | "Playnite" | "None"
    public string PlaynitePath { get; set; } = "";
    public bool GamescopeEnableHdr { get; set; } = false;
    public string GamescopeExtraArgs { get; set; } = "";
    public bool AutoRevertOnLauncherExit { get; set; } = true;
    public string CouchHotkey { get; set; } = OperatingSystem.IsLinux() ? "Ctrl+Alt+C" : "Ctrl+Alt+T";
    public string DeskHotkey { get; set; } = "Ctrl+Alt+M";
    public bool AutoSwitchOnControllerConnect { get; set; } = false;
    public bool EnableControllerChord { get; set; } = true; // Guide/Start+Back hold
    public bool StartMinimizedToTray { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
}

public class CustomGameSnapshot
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GameName { get; set; } = "";
    public string ConfigFilePath { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public class AppSettings
{
    public DisplayProfileConfig Desk { get; set; } = new()
    {
        Width = 1920,
        Height = 1080,
        RefreshRate = 144
    };

    public DisplayProfileConfig Couch { get; set; } = new()
    {
        Width = 3840,
        Height = 2160,
        RefreshRate = 60,
        AudioDeviceId = AudioEndpointItem.AutoTvHdmiId,
        AudioDeviceName = "Auto (Match TV HDMI Audio)"
    };

    public SmartTvConfig Tv { get; set; } = new();
    public TriggerConfig Triggers { get; set; } = new();
    public string OptimizationPreference { get; set; } = "Auto"; // "Auto" | "Quality" | "Performance"
    public List<string> DisabledSmartPresetIds { get; set; } = new();
    public List<CustomGameSnapshot> CustomSnapshots { get; set; } = new();

    public static string AppDataFolder
    {
        get
        {
            string portableMarker = Path.Combine(AppContext.BaseDirectory, "settings.json");
            if (File.Exists(portableMarker))
                return AppContext.BaseDirectory;

            string baseDir;
            if (OperatingSystem.IsLinux())
            {
                string? xdgConfig = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                baseDir = !string.IsNullOrWhiteSpace(xdgConfig)
                    ? xdgConfig
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }
            else
            {
                baseDir = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            }

            string dir = Path.Combine(baseDir, "CouchSwitch");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsFilePath => Path.Combine(AppDataFolder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsFilePath))
            {
                string json = File.ReadAllText(SettingsFilePath);
                return JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFilePath)!);
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(SettingsFilePath, json);
        }
        catch { }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };
}
