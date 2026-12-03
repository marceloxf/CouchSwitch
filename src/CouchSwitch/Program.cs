using CouchSwitch.Models;
using CouchSwitch.Services;
using Avalonia;

namespace CouchSwitch;

internal static class Program
{
    public static bool StartMinimized { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(a => a is "--help" or "-h"))
        {
            PrintUsage();
            return 0;
        }

        if (args.Any(a => a.Equals("--probe", StringComparison.OrdinalIgnoreCase)))
        {
            return RunProbe();
        }

        string? cliCommand = null;
        if (args.Any(a => a.Equals("--couch", StringComparison.OrdinalIgnoreCase))) cliCommand = "COUCH";
        else if (args.Any(a => a.Equals("--desk", StringComparison.OrdinalIgnoreCase))) cliCommand = "DESK";
        else if (args.Any(a => a.Equals("--toggle", StringComparison.OrdinalIgnoreCase))) cliCommand = "TOGGLE";
        else if (args.Any(a => a.Equals("--status", StringComparison.OrdinalIgnoreCase))) cliCommand = "STATUS";

        if (cliCommand != null)
        {
            return RunCliCommandAsync(cliCommand).GetAwaiter().GetResult();
        }

        StartMinimized = args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        // If another instance is already running, focus its dashboard and exit
        var (connected, _) = SingleInstanceIpc.TrySendCommandAsync("SHOW", 700).GetAwaiter().GetResult();
        if (connected)
        {
            return 0;
        }

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new X11PlatformOptions
            {
                OverlayPopups = true,
                RenderingMode = new[] { X11RenderingMode.Software }
            })
            .WithInterFont()
            .LogToTrace();

    public static IPlatformServices CreatePlatformServices()
    {
#if PLATFORM_WINDOWS
        return new CouchSwitch.Platform.Windows.WindowsPlatformServices();
#else
        return new CouchSwitch.Platform.Linux.LinuxPlatformServices();
#endif
    }

    private static async Task<int> RunCliCommandAsync(string command)
    {
        var (connected, reply) = await SingleInstanceIpc.TrySendCommandAsync(command, 1500);
        if (connected)
        {
            Console.WriteLine(reply);
            return 0;
        }

        using var platform = CreatePlatformServices();
        var settings = AppSettings.Load();
        using var orchestrator = new ModeOrchestrator(settings, platform);
        orchestrator.LogAdded += line => Console.WriteLine(line);

        switch (command)
        {
            case "COUCH":
                await orchestrator.SwitchToCouchAsync("CLI (--couch)");
                break;
            case "DESK":
                await orchestrator.SwitchToDeskAsync("CLI (--desk)");
                break;
            case "TOGGLE":
                await orchestrator.ToggleModeAsync("CLI (--toggle)");
                break;
            case "STATUS":
                Console.WriteLine(orchestrator.GetStatusSummary());
                break;
        }

        return 0;
    }

    private static int RunProbe()
    {
        using var platform = CreatePlatformServices();
        var settings = AppSettings.Load();
        var gameProfiles = new GameProfileService(platform.HardwareProbe);
        var hw = gameProfiles.Hardware.GetHardwareSummary();

        Console.WriteLine($"Platform: {platform.PlatformName}");
        Console.WriteLine($"Display Backend: {platform.Display.BackendName}");
        Console.WriteLine($"Config Path: {AppSettings.SettingsFilePath}");
        Console.WriteLine($"Hardware: {hw.ShortBadge} (Tier {hw.GpuTier}/5, Vendor: {hw.GpuVendor}, CPU Tier: {hw.CpuTier})");

        Console.WriteLine("\nDisplays:");
        foreach (var d in platform.Display.GetAvailableDisplays())
        {
            Console.WriteLine($"  - {d} [Active={d.IsCurrentlyActive}]");
        }

        Console.WriteLine("\nAudio Playback Devices:");
        foreach (var a in platform.Audio.GetPlaybackDevices())
        {
            Console.WriteLine($"  - {a} [Id={a.Id}]");
        }

        var statuses = gameProfiles.GetSmartPresetStatuses(settings);
        int detected = statuses.Count(s => s.IsInstalled);
        Console.WriteLine($"\nGame Profiles: {statuses.Count} loaded, {detected} detected on disk.");
        foreach (var s in statuses.Where(x => x.IsInstalled))
        {
            Console.WriteLine($"  - {s.Definition.Name}: {s.ResolvedPaths.FirstOrDefault()}");
        }

        return 0;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("CouchSwitch v2.0.0 — Living Room Console & Virtual HDMI-CEC");
        Console.WriteLine("Usage: CouchSwitch [options]");
        Console.WriteLine("  (no args)      Launch CouchSwitch GUI and background service");
        Console.WriteLine("  --minimized    Launch minimized to system tray");
        Console.WriteLine("  --couch        Switch to Couch Mode (TV)");
        Console.WriteLine("  --desk         Return to Desk Mode (Monitor)");
        Console.WriteLine("  --toggle       Toggle between Desk Mode and Couch Mode");
        Console.WriteLine("  --status       Print current operating mode and active display");
        Console.WriteLine("  --probe        Print detected hardware, displays, audio, and game profiles");
        Console.WriteLine("  --help         Show this help message");
    }
}
