using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CouchSwitch.Models;

namespace CouchSwitch.Services;

public record SmartPresetStatus(
    GameProfileDefinition Definition,
    List<string> ResolvedPaths,
    bool IsInstalled,
    bool IsEnabled,
    string UpscalerHint);

public class GameProfileService
{
    public HardwareProfilerService Hardware { get; } = new();

    public List<GameProfileDefinition> LoadSmartProfiles()
    {
        var byId = new Dictionary<string, GameProfileDefinition>(StringComparer.OrdinalIgnoreCase);
        var searchDirs = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "game-profiles")
        };

        // Walk up parent folders to support `dotnet run` from any build depth
        var dirInfo = new DirectoryInfo(AppContext.BaseDirectory);
        for (int depth = 0; depth < 6 && dirInfo?.Parent != null; depth++)
        {
            dirInfo = dirInfo.Parent;
            searchDirs.Add(Path.Combine(dirInfo.FullName, "game-profiles"));
        }

        searchDirs.Add(Path.Combine(AppSettings.AppDataFolder, "game-profiles"));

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
        var hw = Hardware.GetHardwareSummary();
        var couchEval = Hardware.EvaluateForDisplay(
            settings.Couch.Width,
            settings.Couch.Height,
            settings.Couch.RefreshRate,
            settings.OptimizationPreference);

        string resTag = HardwareProfilerService.FormatResolutionShort(settings.Couch.Width, settings.Couch.Height);
        var profiles = LoadSmartProfiles();
        var result = new List<SmartPresetStatus>();

        foreach (var p in profiles)
        {
            var resolved = ResolveConfigPaths(p.ConfigPath);
            bool enabled = !settings.DisabledSmartPresetIds.Contains(p.Id, StringComparer.OrdinalIgnoreCase);

            var allRules = p.AdaptiveRules.Concat(p.CouchRules).ToList();
            bool hasUpscaleOrQualityRules = allRules.Any(r =>
                (r.RenderTiers != null && r.RenderTiers.Count > 0) ||
                !string.IsNullOrWhiteSpace(r.GpuVendor) ||
                (r.TextureTiers != null && r.TextureTiers.Count > 0));

            string hint = hasUpscaleOrQualityRules
                ? couchEval.HumanSummary
                : $"{resTag} @ {settings.Couch.RefreshRate}Hz Sync";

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
        var hw = Hardware.GetHardwareSummary();
        var targetDisp = toCouchMode ? settings.Couch : settings.Desk;
        var eval = Hardware.EvaluateForDisplay(
            targetDisp.Width,
            targetDisp.Height,
            targetDisp.RefreshRate,
            settings.OptimizationPreference);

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

            var candidateRules = profile.AdaptiveRules
                .Concat(toCouchMode ? profile.CouchRules : profile.DeskRules);

            var matchingRules = candidateRules
                .Where(r => DoesRuleMatch(r, hw, eval))
                .ToList();

            foreach (string path in paths)
            {
                try
                {
                    if (string.Equals(profile.Format, "cyberpunk_json", StringComparison.OrdinalIgnoreCase))
                        ApplyCyberpunkJsonRules(path, matchingRules, settings, toCouchMode);
                    else
                        ApplyRegexRules(path, matchingRules, settings, toCouchMode);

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
                        CopyFileOverReadOnly(sourceSnap, targetPath);
                        updatedCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"Snapshot swap failed for {snap.GameName}: {ex.Message}");
            }
        }

        log?.Invoke($"Smart Optimizer [{eval.HumanSummary} • Textures: {eval.TextureTier}] applied to {updatedCount} installed game(s).");
    }

    private static bool DoesRuleMatch(ProfilePatchRule rule, SystemHardwareSummary hw, EvaluatedDisplayOptimization eval)
    {
        if (!string.IsNullOrWhiteSpace(rule.GpuVendor) &&
            !string.Equals(rule.GpuVendor, hw.GpuVendor, StringComparison.OrdinalIgnoreCase))
            return false;

        if (rule.RenderTiers != null && rule.RenderTiers.Count > 0 &&
            !rule.RenderTiers.Contains(eval.RenderTier.ToString(), StringComparer.OrdinalIgnoreCase))
            return false;

        if (rule.TextureTiers != null && rule.TextureTiers.Count > 0 &&
            !rule.TextureTiers.Contains(eval.TextureTier, StringComparer.OrdinalIgnoreCase))
            return false;

        if (rule.CpuTiers != null && rule.CpuTiers.Count > 0 &&
            !rule.CpuTiers.Contains(eval.CrowdCpuTier, StringComparer.OrdinalIgnoreCase))
            return false;

        if (rule.AllowRayTracing.HasValue && rule.AllowRayTracing.Value != eval.AllowRayTracing)
            return false;

        if (rule.MinVramGb.HasValue && hw.GpuVramGb < rule.MinVramGb.Value)
            return false;

        if (rule.MaxVramGb.HasValue && hw.GpuVramGb > rule.MaxVramGb.Value)
            return false;

        if (rule.MinRamGb.HasValue && hw.SystemRamGb < rule.MinRamGb.Value)
            return false;

        return true;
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
            message = $"Captured {(couchMode ? "Couch (TV)" : "Desk")} snapshot for {snapshot.GameName}.";
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    private static void ApplyRegexRules(string filePath, List<ProfilePatchRule> rules, AppSettings settings, bool toCouchMode)
    {
        string content = File.ReadAllText(filePath, Encoding.UTF8);
        foreach (var rule in rules)
        {
            if (string.IsNullOrEmpty(rule.Pattern) || rule.Replacement == null) continue;
            string replacement = ExpandTokens(rule.Replacement, settings, toCouchMode);
            content = Regex.Replace(content, rule.Pattern, replacement);
        }
        WriteTextPreservingReadOnly(filePath, content);
    }

    private static void ApplyCyberpunkJsonRules(string filePath, List<ProfilePatchRule> rules, AppSettings settings, bool toCouchMode)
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
                        opt!["value"] = ExpandTokens(rule.Value, settings, toCouchMode);

                    if (rule.Index.HasValue && opt is JsonObject obj && obj.ContainsKey("index"))
                        obj["index"] = rule.Index.Value;
                }
            }
        }

        string output = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        WriteTextPreservingReadOnly(filePath, output);
    }

    private static void WriteTextPreservingReadOnly(string filePath, string content)
    {
        bool wasReadOnly = false;
        if (File.Exists(filePath))
        {
            var attrs = File.GetAttributes(filePath);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                wasReadOnly = true;
                File.SetAttributes(filePath, attrs & ~FileAttributes.ReadOnly);
            }
        }

        File.WriteAllText(filePath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        if (wasReadOnly)
        {
            var attrs = File.GetAttributes(filePath);
            File.SetAttributes(filePath, attrs | FileAttributes.ReadOnly);
        }
    }

    private static void CopyFileOverReadOnly(string source, string dest)
    {
        bool wasReadOnly = false;
        if (File.Exists(dest))
        {
            var attrs = File.GetAttributes(dest);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                wasReadOnly = true;
                File.SetAttributes(dest, attrs & ~FileAttributes.ReadOnly);
            }
        }

        File.Copy(source, dest, overwrite: true);

        if (wasReadOnly)
        {
            var attrs = File.GetAttributes(dest);
            File.SetAttributes(dest, attrs | FileAttributes.ReadOnly);
        }
    }

    private static string ExpandTokens(string template, AppSettings s, bool toCouchMode)
    {
        int dw = Math.Clamp(s.Desk.Width, 640, 15360);
        int dh = Math.Clamp(s.Desk.Height, 480, 8640);
        int dhz = Math.Clamp(s.Desk.RefreshRate, 24, 540);

        int cw = Math.Clamp(s.Couch.Width, 640, 15360);
        int ch = Math.Clamp(s.Couch.Height, 480, 8640);
        int chz = Math.Clamp(s.Couch.RefreshRate, 24, 540);

        int tw = toCouchMode ? cw : dw;
        int th = toCouchMode ? ch : dh;
        int thz = toCouchMode ? chz : dhz;

        return template
            .Replace("{TARGET_WIDTH}", tw.ToString())
            .Replace("{TARGET_HEIGHT}", th.ToString())
            .Replace("{TARGET_HZ}", thz.ToString())
            .Replace("{DESK_WIDTH}", dw.ToString())
            .Replace("{DESK_HEIGHT}", dh.ToString())
            .Replace("{DESK_HZ}", dhz.ToString())
            .Replace("{COUCH_WIDTH}", cw.ToString())
            .Replace("{COUCH_HEIGHT}", ch.ToString())
            .Replace("{COUCH_HZ}", chz.ToString());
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
