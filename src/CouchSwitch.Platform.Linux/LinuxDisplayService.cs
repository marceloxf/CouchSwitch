using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CouchSwitch.Models;

namespace CouchSwitch.Platform.Linux;

public class LinuxDisplayService : IDisplayService
{
    private enum DisplayBackend
    {
        KScreenDoctor,
        Hyprctl,
        WlrRandr,
        Xrandr
    }

    private sealed record OutputSnapshot(
        string Connector,
        string FriendlyName,
        bool Connected,
        bool Enabled,
        int Priority,
        string CurrentModeId,
        int CurrentWidth,
        int CurrentHeight,
        int CurrentHz,
        int NativeWidth,
        int NativeHeight,
        int NativeHz,
        List<ModeEntry> Modes);

    private sealed record ModeEntry(string Id, int Width, int Height, int RefreshRate, bool IsPreferred);

    private readonly DisplayBackend _backend;

    public string BackendName => _backend switch
    {
        DisplayBackend.KScreenDoctor => "KDE Plasma (kscreen-doctor)",
        DisplayBackend.Hyprctl => "Hyprland (hyprctl)",
        DisplayBackend.WlrRandr => "wlroots (wlr-randr)",
        _ => "X11 (xrandr)"
    };

    public LinuxDisplayService()
    {
        _backend = DetectBackend();
    }

    private static DisplayBackend DetectBackend()
    {
        string desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
        string hyprSig = Environment.GetEnvironmentVariable("HYPRLAND_INSTANCE_SIGNATURE") ?? "";
        string sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE") ?? "";

        if (!string.IsNullOrWhiteSpace(hyprSig) && LinuxProcessHelper.CommandExists("hyprctl"))
            return DisplayBackend.Hyprctl;

        if ((desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase) ||
             desktop.Contains("Plasma", StringComparison.OrdinalIgnoreCase)) &&
            LinuxProcessHelper.CommandExists("kscreen-doctor"))
            return DisplayBackend.KScreenDoctor;

        if (sessionType.Equals("wayland", StringComparison.OrdinalIgnoreCase))
        {
            if (LinuxProcessHelper.CommandExists("kscreen-doctor"))
                return DisplayBackend.KScreenDoctor;
            if (LinuxProcessHelper.CommandExists("wlr-randr"))
                return DisplayBackend.WlrRandr;
        }

        if (LinuxProcessHelper.CommandExists("xrandr"))
            return DisplayBackend.Xrandr;

        if (LinuxProcessHelper.CommandExists("kscreen-doctor"))
            return DisplayBackend.KScreenDoctor;

        return DisplayBackend.Xrandr;
    }

    public List<DisplayTargetItem> GetAvailableDisplays()
    {
        var outputs = QueryOutputs();
        return outputs
            .Where(o => o.Connected)
            .Select(o => new DisplayTargetItem(
                Token: o.Connector,
                FriendlyName: o.FriendlyName,
                DevicePath: $"/sys/class/drm/{o.Connector}",
                IsCurrentlyActive: o.Enabled,
                NativeWidth: o.NativeWidth,
                NativeHeight: o.NativeHeight,
                NativeHz: o.NativeHz))
            .ToList();
    }

    public List<DisplayResolutionMode> GetSupportedModesForDisplay(string? matchToken)
    {
        var list = new List<DisplayResolutionMode>();
        var outputs = QueryOutputs();
        var target = FindMatchingOutput(outputs, matchToken);

        if (target != null)
        {
            var seen = new HashSet<(int W, int H, int Hz)>();
            foreach (var m in target.Modes)
            {
                if (m.Width < 1280 || m.Height < 720) continue;
                int normHz = NormalizeRefresh(m.RefreshRate);
                if (seen.Add((m.Width, m.Height, normHz)))
                {
                    bool isNat = m.Width == target.NativeWidth &&
                                 m.Height == target.NativeHeight &&
                                 Math.Abs(normHz - target.NativeHz) <= 2;
                    list.Add(new DisplayResolutionMode(m.Width, m.Height, normHz, isNat));
                }
            }
        }

        if (list.Count <= 1)
        {
            var fallbacks = new (int W, int H, int Hz)[]
            {
                (3840, 2160, 120),
                (3840, 2160, 60),
                (2560, 1440, 144),
                (2560, 1440, 120),
                (2560, 1440, 60),
                (1920, 1080, 240),
                (1920, 1080, 144),
                (1920, 1080, 120),
                (1920, 1080, 60),
                (1280, 720, 60)
            };
            foreach (var f in fallbacks)
            {
                if (!list.Any(m => m.Width == f.W && m.Height == f.H && m.RefreshRate == f.Hz))
                    list.Add(new DisplayResolutionMode(f.W, f.H, f.Hz));
            }
        }

        return list
            .OrderByDescending(m => m.IsNative)
            .ThenByDescending(m => (long)m.Width * m.Height)
            .ThenByDescending(m => m.RefreshRate)
            .ToList();
    }

    public bool IsDisplayAvailable(string matchToken)
    {
        if (string.IsNullOrWhiteSpace(matchToken)) return false;
        return FindMatchingOutput(QueryOutputs(), matchToken)?.Connected == true;
    }

    public bool IsDisplayCurrentlyActive(string? matchToken)
    {
        if (string.IsNullOrWhiteSpace(matchToken)) return false;
        return FindMatchingOutput(QueryOutputs(), matchToken)?.Enabled == true;
    }

    public (int Width, int Height, int RefreshRate) GetCurrentMode()
    {
        var outputs = QueryOutputs();
        var active = outputs
            .Where(o => o.Enabled && o.CurrentWidth > 0)
            .OrderBy(o => o.Priority > 0 ? o.Priority : int.MaxValue)
            .FirstOrDefault()
            ?? outputs.FirstOrDefault(o => o.Connected && o.CurrentWidth > 0);
        return active != null
            ? (active.CurrentWidth, active.CurrentHeight, active.CurrentHz)
            : (0, 0, 0);
    }

    public int GetCurrentWidth() => GetCurrentMode().Width;

    public async Task<bool> SwitchExclusiveAsync(string matchToken, int width, int height, int targetHz, bool isExternalFallback)
    {
        return await Task.Run(async () =>
        {
            var outputs = QueryOutputs().Where(o => o.Connected).ToList();
            if (outputs.Count == 0) return false;

            var target = FindMatchingOutput(outputs, matchToken);
            if (target == null)
            {
                target = isExternalFallback
                    ? outputs.FirstOrDefault(o => o.Connector.Contains("HDMI", StringComparison.OrdinalIgnoreCase)) ?? outputs.Last()
                    : outputs.FirstOrDefault(o => o.Connector.Contains("DP", StringComparison.OrdinalIgnoreCase) || o.Connector.Contains("eDP", StringComparison.OrdinalIgnoreCase)) ?? outputs.First();
            }

            var others = outputs.Where(o => !string.Equals(o.Connector, target.Connector, StringComparison.OrdinalIgnoreCase)).ToList();

            bool applied = _backend switch
            {
                DisplayBackend.KScreenDoctor => ApplyKScreenExclusive(target, others, width, height, targetHz),
                DisplayBackend.Hyprctl => ApplyHyprctlExclusive(target, others, width, height, targetHz),
                DisplayBackend.WlrRandr => ApplyWlrRandrExclusive(target, others, width, height, targetHz),
                _ => ApplyXrandrExclusive(target, others, width, height, targetHz)
            };

            // Verify lock after compositor/HDMI renegotiation
            for (int attempt = 0; attempt < 4; attempt++)
            {
                await Task.Delay(700);
                var verifyOutputs = QueryOutputs();
                var vTarget = FindMatchingOutput(verifyOutputs, target.Connector);
                if (vTarget != null && vTarget.Enabled &&
                    vTarget.CurrentWidth == width && vTarget.CurrentHeight == height &&
                    Math.Abs(vTarget.CurrentHz - targetHz) <= 2)
                {
                    return true;
                }

                if (attempt == 1 && vTarget != null)
                {
                    // One retry if DP/HDMI HPD renegotiated to a fallback mode
                    var vOthers = verifyOutputs
                        .Where(o => o.Connected && !string.Equals(o.Connector, vTarget.Connector, StringComparison.OrdinalIgnoreCase))
                        .ToList();

                    applied = _backend switch
                    {
                        DisplayBackend.KScreenDoctor => ApplyKScreenExclusive(vTarget, vOthers, width, height, targetHz),
                        DisplayBackend.Hyprctl => ApplyHyprctlExclusive(vTarget, vOthers, width, height, targetHz),
                        DisplayBackend.WlrRandr => ApplyWlrRandrExclusive(vTarget, vOthers, width, height, targetHz),
                        _ => ApplyXrandrExclusive(vTarget, vOthers, width, height, targetHz)
                    };
                }
            }

            return applied;
        });
    }

    private static bool ApplyKScreenExclusive(OutputSnapshot target, List<OutputSnapshot> others, int width, int height, int targetHz)
    {
        var args = new List<string>
        {
            $"output.{target.Connector}.enable"
        };

        ModeEntry? bestMode = FindBestMode(target.Modes, width, height, targetHz);
        if (bestMode != null && !string.IsNullOrWhiteSpace(bestMode.Id))
        {
            args.Add($"output.{target.Connector}.mode.{bestMode.Id}");
        }
        else
        {
            args.Add($"output.{target.Connector}.mode.{width}x{height}@{targetHz}");
        }

        args.Add($"output.{target.Connector}.position.0,0");
        args.Add($"output.{target.Connector}.priority.1");

        foreach (var other in others)
        {
            args.Add($"output.{other.Connector}.disable");
        }

        var (exitCode, _, _) = LinuxProcessHelper.Run("kscreen-doctor", args, 8000);
        return exitCode == 0;
    }

    private static bool ApplyHyprctlExclusive(OutputSnapshot target, List<OutputSnapshot> others, int width, int height, int targetHz)
    {
        var batch = new List<string>
        {
            $"keyword monitor {target.Connector},{width}x{height}@{targetHz},0x0,auto"
        };
        foreach (var other in others)
        {
            batch.Add($"keyword monitor {other.Connector},disable");
        }

        var (exitCode, _, _) = LinuxProcessHelper.Run("hyprctl", new[] { "--batch", string.Join(" ; ", batch) }, 6000);
        return exitCode == 0;
    }

    private static bool ApplyWlrRandrExclusive(OutputSnapshot target, List<OutputSnapshot> others, int width, int height, int targetHz)
    {
        var args = new List<string>
        {
            "--output", target.Connector,
            "--on",
            "--mode", $"{width}x{height}@{targetHz}",
            "--pos", "0,0"
        };
        foreach (var other in others)
        {
            args.Add("--output");
            args.Add(other.Connector);
            args.Add("--off");
        }

        var (exitCode, _, _) = LinuxProcessHelper.Run("wlr-randr", args, 6000);
        return exitCode == 0;
    }

    private static bool ApplyXrandrExclusive(OutputSnapshot target, List<OutputSnapshot> others, int width, int height, int targetHz)
    {
        var args = new List<string>
        {
            "--output", target.Connector,
            "--primary",
            "--mode", $"{width}x{height}",
            "--rate", targetHz.ToString(),
            "--pos", "0x0"
        };
        foreach (var other in others)
        {
            args.Add("--output");
            args.Add(other.Connector);
            args.Add("--off");
        }

        var (exitCode, _, _) = LinuxProcessHelper.Run("xrandr", args, 6000);
        return exitCode == 0;
    }

    private static ModeEntry? FindBestMode(List<ModeEntry> modes, int width, int height, int targetHz)
    {
        return modes
            .Where(m => m.Width == width && m.Height == height)
            .OrderBy(m => Math.Abs(m.RefreshRate - targetHz))
            .ThenByDescending(m => m.RefreshRate)
            .FirstOrDefault();
    }

    private List<OutputSnapshot> QueryOutputs()
    {
        var edidNames = ReadEdidFriendlyNames();
        return _backend switch
        {
            DisplayBackend.KScreenDoctor => QueryKScreenOutputs(edidNames),
            DisplayBackend.Hyprctl => QueryHyprctlOutputs(edidNames),
            DisplayBackend.WlrRandr => QueryWlrRandrOutputs(edidNames),
            _ => QueryXrandrOutputs(edidNames)
        };
    }

    private static List<OutputSnapshot> QueryKScreenOutputs(Dictionary<string, string> edidNames)
    {
        var results = new List<OutputSnapshot>();
        var (exitCode, stdOut, _) = LinuxProcessHelper.Run("kscreen-doctor", new[] { "-j" }, 5000);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdOut)) return results;

        try
        {
            using var doc = JsonDocument.Parse(stdOut);
            if (!doc.RootElement.TryGetProperty("outputs", out var outputsEl)) return results;

            foreach (var o in outputsEl.EnumerateArray())
            {
                string connector = o.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(connector)) continue;

                bool connected = o.TryGetProperty("connected", out var cEl) && cEl.GetBoolean();
                bool enabled = o.TryGetProperty("enabled", out var eEl) && eEl.GetBoolean();
                int priority = o.TryGetProperty("priority", out var prEl) ? prEl.GetInt32() : 0;
                string currentModeId = o.TryGetProperty("currentModeId", out var cmEl) ? (cmEl.GetString() ?? "") : "";

                var prefIds = new HashSet<string>(StringComparer.Ordinal);
                if (o.TryGetProperty("preferredModes", out var pmEl) && pmEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in pmEl.EnumerateArray())
                    {
                        string? s = p.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) prefIds.Add(s);
                    }
                }

                var modes = new List<ModeEntry>();
                if (o.TryGetProperty("modes", out var modesEl) && modesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in modesEl.EnumerateArray())
                    {
                        string id = m.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                        int hz = m.TryGetProperty("refreshRate", out var rEl) ? (int)Math.Round(rEl.GetDouble()) : 60;
                        int w = 0, h = 0;
                        if (m.TryGetProperty("size", out var szEl))
                        {
                            w = szEl.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 0;
                            h = szEl.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : 0;
                        }
                        if (w > 0 && h > 0)
                            modes.Add(new ModeEntry(id, w, h, hz, prefIds.Contains(id)));
                    }
                }

                var currentMode = modes.FirstOrDefault(m => m.Id == currentModeId);
                var prefMode = modes.FirstOrDefault(m => m.IsPreferred)
                               ?? modes.OrderByDescending(m => (long)m.Width * m.Height).ThenByDescending(m => m.RefreshRate).FirstOrDefault();

                int natW = prefMode?.Width ?? currentMode?.Width ?? 0;
                int natH = prefMode?.Height ?? currentMode?.Height ?? 0;
                int natHz = natW > 0
                    ? modes.Where(m => m.Width == natW && m.Height == natH).Select(m => NormalizeRefresh(m.RefreshRate)).DefaultIfEmpty(60).Max()
                    : 60;

                string friendly = ResolveFriendlyName(connector, edidNames);

                results.Add(new OutputSnapshot(
                    Connector: connector,
                    FriendlyName: friendly,
                    Connected: connected,
                    Enabled: enabled,
                    Priority: priority,
                    CurrentModeId: currentModeId,
                    CurrentWidth: currentMode?.Width ?? 0,
                    CurrentHeight: currentMode?.Height ?? 0,
                    CurrentHz: currentMode != null ? NormalizeRefresh(currentMode.RefreshRate) : 0,
                    NativeWidth: natW,
                    NativeHeight: natH,
                    NativeHz: natHz,
                    Modes: modes));
            }
        }
        catch { }

        return results;
    }

    private static List<OutputSnapshot> QueryHyprctlOutputs(Dictionary<string, string> edidNames)
    {
        var results = new List<OutputSnapshot>();
        var (exitCode, stdOut, _) = LinuxProcessHelper.Run("hyprctl", new[] { "-j", "monitors", "all" }, 4000);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdOut)) return results;

        try
        {
            using var doc = JsonDocument.Parse(stdOut);
            foreach (var o in doc.RootElement.EnumerateArray())
            {
                string connector = o.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(connector)) continue;

                bool disabled = o.TryGetProperty("disabled", out var dEl) && dEl.GetBoolean();
                int curW = o.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 0;
                int curH = o.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : 0;
                int curHz = o.TryGetProperty("refreshRate", out var rEl) ? (int)Math.Round(rEl.GetDouble()) : 60;
                string desc = o.TryGetProperty("model", out var mEl) ? (mEl.GetString() ?? "") : "";

                var modes = new List<ModeEntry>();
                if (o.TryGetProperty("availableModes", out var avEl) && avEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var am in avEl.EnumerateArray())
                    {
                        string ms = am.GetString() ?? "";
                        var match = Regex.Match(ms, @"^(\d+)x(\d+)@(\d+(?:\.\d+)?)");
                        if (match.Success)
                        {
                            int mw = int.Parse(match.Groups[1].Value);
                            int mh = int.Parse(match.Groups[2].Value);
                            int mhz = (int)Math.Round(double.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture));
                            modes.Add(new ModeEntry(ms, mw, mh, mhz, false));
                        }
                    }
                }

                var maxRes = modes.OrderByDescending(m => (long)m.Width * m.Height).ThenByDescending(m => m.RefreshRate).FirstOrDefault();
                int natW = maxRes?.Width ?? curW;
                int natH = maxRes?.Height ?? curH;
                int natHz = maxRes != null ? NormalizeRefresh(maxRes.RefreshRate) : NormalizeRefresh(curHz);

                string friendly = !string.IsNullOrWhiteSpace(desc) ? desc : ResolveFriendlyName(connector, edidNames);

                results.Add(new OutputSnapshot(
                    Connector: connector,
                    FriendlyName: friendly,
                    Connected: true,
                    Enabled: !disabled,
                    Priority: 0,
                    CurrentModeId: "",
                    CurrentWidth: curW,
                    CurrentHeight: curH,
                    CurrentHz: NormalizeRefresh(curHz),
                    NativeWidth: natW,
                    NativeHeight: natH,
                    NativeHz: natHz,
                    Modes: modes));
            }
        }
        catch { }

        return results;
    }

    private static List<OutputSnapshot> QueryWlrRandrOutputs(Dictionary<string, string> edidNames)
    {
        var results = new List<OutputSnapshot>();
        var (exitCode, stdOut, _) = LinuxProcessHelper.Run("wlr-randr", new[] { "--json" }, 4000);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdOut)) return results;

        try
        {
            using var doc = JsonDocument.Parse(stdOut);
            foreach (var o in doc.RootElement.EnumerateArray())
            {
                string connector = o.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                if (string.IsNullOrWhiteSpace(connector)) continue;

                bool enabled = o.TryGetProperty("enabled", out var eEl) && eEl.GetBoolean();
                string model = o.TryGetProperty("model", out var mEl) ? (mEl.GetString() ?? "") : "";

                int curW = 0, curH = 0, curHz = 0;
                var modes = new List<ModeEntry>();
                if (o.TryGetProperty("modes", out var modesEl) && modesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in modesEl.EnumerateArray())
                    {
                        int mw = m.TryGetProperty("width", out var wEl) ? wEl.GetInt32() : 0;
                        int mh = m.TryGetProperty("height", out var hEl) ? hEl.GetInt32() : 0;
                        int mhz = m.TryGetProperty("refresh", out var rEl) ? (int)Math.Round(rEl.GetDouble()) : 60;
                        bool pref = m.TryGetProperty("preferred", out var pEl) && pEl.GetBoolean();
                        bool cur = m.TryGetProperty("current", out var cuEl) && cuEl.GetBoolean();
                        if (cur) { curW = mw; curH = mh; curHz = NormalizeRefresh(mhz); }
                        if (mw > 0 && mh > 0) modes.Add(new ModeEntry($"{mw}x{mh}@{mhz}", mw, mh, mhz, pref));
                    }
                }

                var prefMode = modes.FirstOrDefault(m => m.IsPreferred) ?? modes.FirstOrDefault();
                int natW = prefMode?.Width ?? curW;
                int natH = prefMode?.Height ?? curH;
                int natHz = natW > 0
                    ? modes.Where(m => m.Width == natW && m.Height == natH).Select(m => NormalizeRefresh(m.RefreshRate)).DefaultIfEmpty(60).Max()
                    : 60;

                string friendly = !string.IsNullOrWhiteSpace(model) ? model : ResolveFriendlyName(connector, edidNames);

                results.Add(new OutputSnapshot(
                    Connector: connector,
                    FriendlyName: friendly,
                    Connected: true,
                    Enabled: enabled,
                    Priority: 0,
                    CurrentModeId: "",
                    CurrentWidth: curW,
                    CurrentHeight: curH,
                    CurrentHz: curHz,
                    NativeWidth: natW,
                    NativeHeight: natH,
                    NativeHz: natHz,
                    Modes: modes));
            }
        }
        catch { }

        return results;
    }

    private static List<OutputSnapshot> QueryXrandrOutputs(Dictionary<string, string> edidNames)
    {
        var results = new List<OutputSnapshot>();
        var (exitCode, stdOut, _) = LinuxProcessHelper.Run("xrandr", new[] { "--query" }, 4000);
        if (exitCode != 0 || string.IsNullOrWhiteSpace(stdOut)) return results;

        string? curConnector = null;
        bool curEnabled = false;
        int curW = 0, curH = 0, curHz = 0;
        var curModes = new List<ModeEntry>();

        void Flush()
        {
            if (curConnector == null) return;
            var prefMode = curModes.FirstOrDefault(m => m.IsPreferred) ?? curModes.FirstOrDefault();
            int natW = prefMode?.Width ?? curW;
            int natH = prefMode?.Height ?? curH;
            int natHz = natW > 0
                ? curModes.Where(m => m.Width == natW && m.Height == natH).Select(m => NormalizeRefresh(m.RefreshRate)).DefaultIfEmpty(60).Max()
                : 60;

            results.Add(new OutputSnapshot(
                Connector: curConnector,
                FriendlyName: ResolveFriendlyName(curConnector, edidNames),
                Connected: true,
                Enabled: curEnabled,
                Priority: 0,
                CurrentModeId: "",
                CurrentWidth: curW,
                CurrentHeight: curH,
                CurrentHz: curHz,
                NativeWidth: natW,
                NativeHeight: natH,
                NativeHz: natHz,
                Modes: new List<ModeEntry>(curModes)));
        }

        foreach (string line in stdOut.Split('\n'))
        {
            var header = Regex.Match(line, @"^([A-Za-z0-9\-_]+)\s+(connected|disconnected)\s*(.*)$");
            if (header.Success)
            {
                Flush();
                curConnector = null;
                curModes.Clear();
                curW = curH = curHz = 0;
                curEnabled = false;

                if (header.Groups[2].Value == "connected")
                {
                    curConnector = header.Groups[1].Value;
                    curEnabled = Regex.IsMatch(header.Groups[3].Value, @"\d+x\d+\+\d+\+\d+");
                }
                continue;
            }

            if (curConnector == null) continue;
            var modeMatch = Regex.Match(line, @"^\s+(\d+)x(\d+)\s+(.+)$");
            if (modeMatch.Success)
            {
                int w = int.Parse(modeMatch.Groups[1].Value);
                int h = int.Parse(modeMatch.Groups[2].Value);
                foreach (Match rm in Regex.Matches(modeMatch.Groups[3].Value, @"(\d+(?:\.\d+)?)([\*]?[\+]?)"))
                {
                    int hz = (int)Math.Round(double.Parse(rm.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
                    string flags = rm.Groups[2].Value;
                    bool isCur = flags.Contains('*');
                    bool isPref = flags.Contains('+');
                    if (isCur) { curW = w; curH = h; curHz = NormalizeRefresh(hz); curEnabled = true; }
                    curModes.Add(new ModeEntry($"{w}x{h}@{hz}", w, h, hz, isPref));
                }
            }
        }
        Flush();

        return results;
    }

    private static OutputSnapshot? FindMatchingOutput(List<OutputSnapshot> outputs, string? matchToken)
    {
        if (string.IsNullOrWhiteSpace(matchToken)) return null;

        return outputs.FirstOrDefault(o => string.Equals(o.Connector, matchToken, StringComparison.OrdinalIgnoreCase))
            ?? outputs.FirstOrDefault(o => o.Connector.Contains(matchToken, StringComparison.OrdinalIgnoreCase))
            ?? outputs.FirstOrDefault(o => o.FriendlyName.Contains(matchToken, StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, string> ReadEdidFriendlyNames()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists("/sys/class/drm")) return map;
            foreach (string dir in Directory.EnumerateDirectories("/sys/class/drm", "card*-*"))
            {
                string folder = Path.GetFileName(dir);
                int dash = folder.IndexOf('-');
                if (dash < 0 || dash + 1 >= folder.Length) continue;
                string connector = folder[(dash + 1)..];

                string edidPath = Path.Combine(dir, "edid");
                if (!File.Exists(edidPath)) continue;

                byte[] data = File.ReadAllBytes(edidPath);
                if (data.Length < 128) continue;

                string name = ParseEdidMonitorName(data);
                if (!string.IsNullOrWhiteSpace(name))
                    map[connector] = name;
            }
        }
        catch { }

        return map;
    }

    private static string ParseEdidMonitorName(byte[] edid)
    {
        int[] offsets = { 54, 72, 90, 108 };
        foreach (int off in offsets)
        {
            if (off + 18 > edid.Length) continue;
            if (edid[off] == 0x00 && edid[off + 1] == 0x00 && edid[off + 2] == 0x00 && edid[off + 3] == 0xFC)
            {
                return Encoding.ASCII.GetString(edid, off + 5, 13).Trim('\0', '\n', '\r', ' ');
            }
        }
        return "";
    }

    private static string ResolveFriendlyName(string connector, Dictionary<string, string> edidNames)
    {
        if (edidNames.TryGetValue(connector, out string? exact) && !string.IsNullOrWhiteSpace(exact))
            return exact;

        // Normalize X11 naming differences (e.g. HDMI-1 vs HDMI-A-1)
        string norm = connector.Replace("-A-", "-", StringComparison.OrdinalIgnoreCase);
        foreach (var kv in edidNames)
        {
            if (string.Equals(kv.Key.Replace("-A-", "-", StringComparison.OrdinalIgnoreCase), norm, StringComparison.OrdinalIgnoreCase))
                return kv.Value;
        }

        return connector;
    }

    private static int NormalizeRefresh(int hz) => hz switch
    {
        59 => 60,
        119 => 120,
        143 => 144,
        239 => 240,
        299 => 300,
        _ => hz
    };
}
