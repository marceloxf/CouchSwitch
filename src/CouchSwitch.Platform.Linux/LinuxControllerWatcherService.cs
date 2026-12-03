using System.Collections.Concurrent;
using CouchSwitch.Models;

namespace CouchSwitch.Platform.Linux;

public sealed class LinuxControllerWatcherService : IControllerWatcherService
{
    // Linux Joystick API (linux/joystick.h) 8-byte js_event struct:
    // uint32 time, int16 value, uint8 type (0x01=button, 0x80=init), uint8 number
    private const byte JS_EVENT_BUTTON = 0x01;
    private const byte JS_EVENT_INIT = 0x80;

    private static readonly string[] IgnoredSimKeywords =
    {
        "wheel", "shifter", "pedal", "rudder", "throttle", "hotas", "yoke", "flight",
        "fanatec", "simucube", "moza", "heusinkveld", "xin-mo", "vrs directforce",
        "asetek", "simagic", "g29", "g920", "g923", "t300", "t248", "t-gt", "csl dd"
    };

    private sealed class TrackedJoystick : IDisposable
    {
        public string DevicePath { get; }
        public string Name { get; }
        public int BackButtonIdx { get; }
        public int StartButtonIdx { get; }
        public bool BackPressed { get; set; }
        public bool StartPressed { get; set; }
        public CancellationTokenSource Cts { get; } = new();

        public TrackedJoystick(string path, string name)
        {
            DevicePath = path;
            Name = name;

            // PlayStation / Switch / 8BitDo HID layouts typically expose Share/Options as buttons 8 & 9;
            // Xbox / xpad / xone / xpadneo expose Back/Start as buttons 6 & 7.
            bool isPlayStationOrSwitch =
                name.Contains("DualSense", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("DualShock", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Sony", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Wireless Controller", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Pro Controller", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("Nintendo", StringComparison.OrdinalIgnoreCase);

            BackButtonIdx = isPlayStationOrSwitch ? 8 : 6;
            StartButtonIdx = isPlayStationOrSwitch ? 9 : 7;
        }

        public bool IsChordPressed => BackPressed && StartPressed;

        public void Dispose()
        {
            Cts.Cancel();
            Cts.Dispose();
        }
    }

    private readonly ConcurrentDictionary<string, TrackedJoystick> _tracked = new(StringComparer.Ordinal);
    private CancellationTokenSource? _cts;
    private Func<TriggerConfig>? _configProvider;

    public event Action<string>? ControllerNewlyConnected;
    public event Action? ControllerChordTriggered;

    public void Start(Func<TriggerConfig> configProvider)
    {
        Stop();
        _configProvider = configProvider;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        foreach (var kv in _tracked)
        {
            kv.Value.Dispose();
        }
        _tracked.Clear();
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        bool initialized = false;
        int chordHoldTicks = 0;
        bool chordLatched = false;

        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (!ct.IsCancellationRequested && await timer.WaitForNextTickAsync(ct))
        {
            var cfg = _configProvider?.Invoke();
            if (cfg == null || (!cfg.AutoSwitchOnControllerConnect && !cfg.EnableControllerChord))
                continue;

            var currentDevices = DiscoverGamepads();

            // Remove disconnected gamepads
            foreach (string existing in _tracked.Keys.ToList())
            {
                if (!currentDevices.ContainsKey(existing))
                {
                    if (_tracked.TryRemove(existing, out var removed))
                        removed.Dispose();
                }
            }

            // Track newly connected gamepads
            foreach (var (devPath, devName) in currentDevices)
            {
                if (!_tracked.ContainsKey(devPath))
                {
                    var js = new TrackedJoystick(devPath, devName);
                    if (_tracked.TryAdd(devPath, js))
                    {
                        _ = Task.Run(() => ReadJoystickLoopAsync(js, ct), ct);
                        if (initialized && cfg.AutoSwitchOnControllerConnect)
                        {
                            ControllerNewlyConnected?.Invoke(devName);
                        }
                    }
                }
            }

            if (cfg.EnableControllerChord)
            {
                bool anyChordDown = _tracked.Values.Any(j => j.IsChordPressed);
                if (anyChordDown)
                {
                    chordHoldTicks++;
                    if (chordHoldTicks >= 3 && !chordLatched) // ~1.5s hold
                    {
                        chordLatched = true;
                        ControllerChordTriggered?.Invoke();
                    }
                }
                else
                {
                    chordHoldTicks = 0;
                    chordLatched = false;
                }
            }

            initialized = true;
        }
    }

    private async Task ReadJoystickLoopAsync(TrackedJoystick js, CancellationToken outerCt)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(outerCt, js.Cts.Token);
        byte[] buffer = new byte[8];

        try
        {
            using var fs = new FileStream(js.DevicePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64, useAsync: true);
            while (!linked.Token.IsCancellationRequested)
            {
                int read = 0;
                while (read < 8)
                {
                    int n = await fs.ReadAsync(buffer.AsMemory(read, 8 - read), linked.Token);
                    if (n <= 0) return;
                    read += n;
                }

                short val = BitConverter.ToInt16(buffer, 4);
                byte type = (byte)(buffer[6] & ~JS_EVENT_INIT);
                byte num = buffer[7];

                if (type == JS_EVENT_BUTTON)
                {
                    bool pressed = val != 0;
                    if (num == js.BackButtonIdx) js.BackPressed = pressed;
                    else if (num == js.StartButtonIdx) js.StartPressed = pressed;
                }
            }
        }
        catch { }
    }

    private static Dictionary<string, string> DiscoverGamepads()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (!Directory.Exists("/dev/input")) return result;
            foreach (string jsPath in Directory.EnumerateFiles("/dev/input", "js*"))
            {
                string jsName = Path.GetFileName(jsPath);
                string sysNamePath = $"/sys/class/input/{jsName}/device/name";
                string friendly = File.Exists(sysNamePath) ? File.ReadAllText(sysNamePath).Trim() : jsName;

                if (IsIgnoredSimPeripheral(friendly))
                    continue;

                result[jsPath] = string.IsNullOrWhiteSpace(friendly) ? jsName : friendly;
            }
        }
        catch { }

        return result;
    }

    private static bool IsIgnoredSimPeripheral(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName)) return false;
        foreach (string kw in IgnoredSimKeywords)
        {
            if (deviceName.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public void Dispose() => Stop();
}
