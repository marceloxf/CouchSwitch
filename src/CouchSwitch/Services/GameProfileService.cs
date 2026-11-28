using System.Diagnostics;
using System.IO;
using System.Management;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CouchSwitch.Models;

namespace CouchSwitch.Services;

public record GpuInfo(string Name, string Vendor);

public record SmartPresetStatus(
    GameProfileDefinition Definition,
    List<string> ResolvedPaths,
    bool IsInstalled,
    bool IsEnabled,
    string UpscalerHint);

public class GameProfileService
{
    private GpuInfo? _cachedGpu;

    public GpuInfo DetectPrimaryGpu()
    {
        if (_cachedGpu != null) return _cachedGpu;

        var candidates = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                string? name = obj["Name"]?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(name))
                    candidates.Add(name);
            }
        }
        catch { }

        string best = candidates
            .FirstOrDefault(n => !n.Contains("Parsec", StringComparison.OrdinalIgnoreCase) &&
                                 !n.Contains("Virtual", StringComparison.OrdinalIgnoreCase) &&
                                 !n.Contains("Remote", StringComparison.OrdinalIgnoreCase) &&
                                 !n.Contains("Basic Display", StringComparison.OrdinalIgnoreCase))
            ?? candidates.FirstOrDefault()
            ?? "Generic DirectX GPU";

        string vendor = "GENERIC";
        if (best.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || best.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || best.Contains("RTX", StringComparison.OrdinalIgnoreCase) || best.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            vendor = "NVIDIA";
        else if (best.Contains("AMD", StringComparison.OrdinalIgnoreCase) || best.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
            vendor = "AMD";
        else if (best.Contains("Intel", StringComparison.OrdinalIgnoreCase) || best.Contains("Arc", StringComparison.OrdinalIgnoreCase))
            vendor = "INTEL";

        _cachedGpu = new GpuInfo(best, vendor);
        return _cachedGpu;
    }

    public List<GameProfileDefinition> LoadSmartProfiles()
    {
        var byId = new Dictionary<string, GameProfileDefinition>(StringComparer.OrdinalIgnoreCase);
        var searchDirs = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "game-profiles"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "game-profiles")),
            Path.Combine(AppSettings.AppDataFolder, "game-profiles")
        };

        var jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        foreach (string dir in searchDirs)
        {
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    var def = JsonSerializer.Deserialize<GameProfileDefinition>(File.ReadAllText(file), jsonOpts);
                    if (def != null && !string.IsNullOrWhiteSpace(def.Id))
                    {
                        byId[def.Id] = def;
                    }
                }
                catch { }
            }
        }

        return byId.Values.OrderBy(p => p.Name).ToList();
    }

    public List<SmartPresetStatus> GetSmartPresetStatuses(AppSettings settings)
    {
        var gpu = DetectPrimaryGpu();
        var profiles = LoadSmartProfiles();
        var result = new List<SmartPresetStatus>();

        foreach (var p in profiles)
        {
            var resolved = ResolveConfigPaths(p.ConfigPath);
            bool enabled = !settings.DisabledSmartPresetIds.Contains(p.Id, StringComparer.OrdinalIgnoreCase);

            bool hasVendorRule = p.CouchRules.Any(r => string.Equals(r.GpuVendor, gpu.Vendor, StringComparison.OrdinalIgnoreCase));
            string hint = hasVendorRule
                ? gpu.Vendor switch
                {
                    "NVIDIA" => "4K + DLSS",
                    "AMD" => "4K + FSR Quality",
                    "INTEL" => "4K + XeSS / FSR",
                    _ => "4K Native / Auto"
                }
                : "4K Resolution & Refresh Sync";

            result.Add(new SmartPresetStatus(p, resolved, resolved.Count > 0, enabled, hint));
        }

        return result;
    }

    public List<string> GetAllMonitoredProcessNames()
    {
        return LoadSmartProfiles()
            .SelectMany(p => p.ProcessNames)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public void ApplyAllProfiles(AppSettings settings, bool toCouchMode, Action<string>? log = null)
    {
        var gpu = DetectPrimaryGpu();
        var profiles = LoadSmartProfiles();
        int updatedCount = 0;

        foreach (var profile in profiles)
        {
            if (settings.DisabledSmartPresetIds.Contains(profile.Id, StringComparer.OrdinalIgnoreCase))
                continue;

            var paths = ResolveConfigPaths(profile.ConfigPath);
            if (paths.Count == 0) continue;

            if (IsGameProcessRunning(profile.ProcessNames))
            {
                log?.Invoke($"Skipped {profile.Name} config patch (game is currently running).");
                continue;
            }

            var rules = (toCouchMode ? profile.CouchRules : profile.DeskRules)
                .Where(r => string.IsNullOrWhiteSpace(r.GpuVendor) ||
                            string.Equals(r.GpuVendor, gpu.Vendor, StringComparison.OrdinalIgnoreCase))
                .ToList();

            foreach (string path in paths)
            {
                try
                {
                    if (string.Equals(profile.Format, "cyberpunk_json", StringComparison.OrdinalIgnoreCase))
                        ApplyCyberpunkJsonRules(path, rules, settings);
                    else
                        ApplyRegexRules(path, rules, settings);

                    updatedCount++;
                }
                catch (Exception ex)
                {
                    log?.Invoke($"Failed to patch {profile.Name}: {ex.Message}");
                }
            }
        }

        // Universal Config Snapshots
        foreach (var snap in settings.CustomSnapshots.Where(s => s.Enabled))
        {
            try
            {
                string targetPath = Environment.ExpandEnvironmentVariables(snap.ConfigFilePath);
                string sourceSnap = GetSnapshotFilePath(snap.Id, toCouchMode);
                if (File.Exists(sourceSnap) && !string.IsNullOrWhiteSpace(targetPath))
                {
                    string? parent = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrWhiteSpace(parent) && Directory.Exists(parent))
                    {
                        File.Copy(sourceSnap, targetPath, overwrite: true);
                        updatedCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"Snapshot swap failed for {snap.GameName}: {ex.Message}");
            }
        }

        string modeLabel = toCouchMode
            ? $"{settings.Couch.Width}x{settings.Couch.Height}@{settings.Couch.RefreshRate}Hz ({gpu.Vendor})"
            : $"{settings.Desk.Width}x{settings.Desk.Height}@{settings.Desk.RefreshRate}Hz";

        log?.Invoke($"Applied {modeLabel} graphics profiles to {updatedCount} game config(s).");
    }

    public static string GetSnapshotFilePath(string snapshotId, bool couchMode)
    {
        string dir = Path.Combine(AppSettings.AppDataFolder, "snapshots", snapshotId);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, couchMode ? "couch.snapshot" : "desk.snapshot");
    }

    public bool HasSnapshot(string snapshotId, bool couchMode)
    {
        string path = Path.Combine(AppSettings.AppDataFolder, "snapshots", snapshotId, couchMode ? "couch.snapshot" : "desk.snapshot");
        return File.Exists(path);
    }

    public bool CaptureSnapshot(CustomGameSnapshot snapshot, bool couchMode, out string message)
    {
        try
        {
            string expanded = Environment.ExpandEnvironmentVariables(snapshot.ConfigFilePath);
            if (!File.Exists(expanded))
            {
                message = $"Config file not found: {expanded}";
                return false;
            }

            string dest = GetSnapshotFilePath(snapshot.Id, couchMode);
            File.Copy(expanded, dest, overwrite: true);
            message = $"Captured {(couchMode ? "Couch (4K)" : "Desk")} snapshot for {snapshot.GameName}.";
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    private static void ApplyRegexRules(string filePath, List<ProfilePatchRule> rules, AppSettings settings)
    {
        string content = File.ReadAllText(filePath, Encoding.UTF8);
        foreach (var rule in rules)
        {
            if (string.IsNullOrEmpty(rule.Pattern) || rule.Replacement == null) continue;
            string replacement = ExpandTokens(rule.Replacement, settings);
            content = Regex.Replace(content, rule.Pattern, replacement);
        }
        File.WriteAllText(filePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static void ApplyCyberpunkJsonRules(string filePath, List<ProfilePatchRule> rules, AppSettings settings)
    {
        string raw = File.ReadAllText(filePath, Encoding.UTF8);
        var root = JsonNode.Parse(raw);
        if (root?["data"] is not JsonArray groups) return;

        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Group) || string.IsNullOrWhiteSpace(rule.Option)) continue;

            foreach (var group in groups)
            {
                if (!string.Equals(group?["group_name"]?.GetValue<string>(), rule.Group, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (group?["options"] is not JsonArray options) continue;

                foreach (var opt in options)
                {
                    if (!string.Equals(opt?["name"]?.GetValue<string>(), rule.Option, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (rule.BoolValue.HasValue)
                        opt!["value"] = rule.BoolValue.Value;
                    else if (rule.Value != null)
                        opt!["value"] = ExpandTokens(rule.Value, settings);

                    if (rule.Index.HasValue && opt is JsonObject obj && obj.ContainsKey("index"))
                        obj["index"] = rule.Index.Value;
                }
            }
        }

        string output = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(filePath, output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string ExpandTokens(string template, AppSettings s)
    {
        return template
            .Replace("{DESK_WIDTH}", s.Desk.Width.ToString())
            .Replace("{DESK_HEIGHT}", s.Desk.Height.ToString())
            .Replace("{DESK_HZ}", s.Desk.RefreshRate.ToString())
            .Replace("{COUCH_WIDTH}", s.Couch.Width.ToString())
            .Replace("{COUCH_HEIGHT}", s.Couch.Height.ToString())
            .Replace("{COUCH_HZ}", s.Couch.RefreshRate.ToString());
    }

    public static List<string> ResolveConfigPaths(string rawPath)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(rawPath)) return results;

        string expanded = Environment.ExpandEnvironmentVariables(rawPath);
        if (!expanded.Contains('*') && !expanded.Contains('?'))
        {
            if (File.Exists(expanded)) results.Add(expanded);
            return results;
        }

        // Expand wildcard segments such as ...\Steam\*\config.xml
        string? root = Path.GetPathRoot(expanded);
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) return results;

        string relative = expanded[root.Length..];
        var parts = relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries);
        var currentDirs = new List<string> { root };

        for (int i = 0; i < parts.Length; i++)
        {
            string segment = parts[i];
            bool isLast = i == parts.Length - 1;
            var next = new List<string>();

            foreach (string dir in currentDirs)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    if (isLast)
                    {
                        results.AddRange(Directory.GetFiles(dir, segment));
                    }
                    else if (segment.Contains('*') || segment.Contains('?'))
                    {
                        next.AddRange(Directory.GetDirectories(dir, segment));
                    }
                    else
                    {
                        string candidate = Path.Combine(dir, segment);
                        if (Directory.Exists(candidate)) next.Add(candidate);
                    }
                }
                catch { }
            }

            currentDirs = next;
        }

        return results;
    }

    private static bool IsGameProcessRunning(List<string> processNames)
    {
        foreach (string name in processNames)
        {
            try
            {
                if (Process.GetProcessesByName(name).Length > 0)
                    return true;
            }
            catch { }
        }
        return false;
    }
}
