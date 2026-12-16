using System.Diagnostics;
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
    public HardwareProfilerService Hardware { get; }

    public GameProfileService(IHardwareProbe hardwareProbe)
    {
        Hardware = new HardwareProfilerService(hardwareProbe);
    }

    public List<GameProfileDefinition> LoadSmartProfiles()
    {
        var byId = new Dictionary<string, GameProfileDefinition>(StringComparer.OrdinalIgnoreCase);
        var searchDirs = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "game-profiles")
        };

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
        var couchEval = Hardware.EvaluateForDisplay(
            settings.Couch.Width,
            settings.Couch.Height,
            settings.Couch.RefreshRate,
            settings.OptimizationPreference);

        string resTag = HardwareProfilerService.FormatResolutionShort(settings.Couch.Width, settings.Couch.Height);
        var profiles = LoadSmartProfiles();
        var protonUserRoots = OperatingSystem.IsLinux() ? DiscoverLinuxProtonUserRoots() : new List<string>();
        var result = new List<SmartPresetStatus>();

        foreach (var p in profiles)
        {
            var resolved = ResolveProfilePaths(p, protonUserRoots);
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
        var protonUserRoots = OperatingSystem.IsLinux() ? DiscoverLinuxProtonUserRoots() : new List<string>();
        int updatedCount = 0;

        foreach (var profile in profiles)
        {
            if (settings.DisabledSmartPresetIds.Contains(profile.Id, StringComparer.OrdinalIgnoreCase))
                continue;

            var paths = ResolveProfilePaths(profile, protonUserRoots);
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

        foreach (var snap in settings.CustomSnapshots.Where(s => s.Enabled))
        {
            try
            {
                string targetPath = ExpandUserPath(snap.ConfigFilePath);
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
            string expanded = ExpandUserPath(snapshot.ConfigFilePath);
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

    private static List<string> ResolveProfilePaths(GameProfileDefinition profile, List<string> protonUserRoots)
    {
        if (!string.IsNullOrWhiteSpace(profile.ConfigPath) &&
            profile.ConfigPath.Contains("{STEAM_COMMON}", StringComparison.OrdinalIgnoreCase))
        {
            return ResolveSteamCommonPaths(profile.ConfigPath);
        }

        if (!OperatingSystem.IsLinux())
            return ResolveConfigPaths(profile.ConfigPath);

        var results = new HashSet<string>(StringComparer.Ordinal);

        // 1. Optional native Linux config path
        if (!string.IsNullOrWhiteSpace(profile.LinuxConfigPath))
        {
            foreach (string p in ResolveConfigPaths(ExpandUserPath(profile.LinuxConfigPath)))
                results.Add(p);
        }

        // 2. Direct Linux path if configPath does not use Windows env prefixes
        if (!string.IsNullOrWhiteSpace(profile.ConfigPath) &&
            !profile.ConfigPath.Contains('%') &&
            (profile.ConfigPath.StartsWith('/') || profile.ConfigPath.StartsWith('~')))
        {
            foreach (string p in ResolveConfigPaths(ExpandUserPath(profile.ConfigPath)))
                results.Add(p);
        }

        // 3. Automatic Proton / Wine compatdata mapping from Windows %APPDATA% / %LOCALAPPDATA% / %USERPROFILE%
        string? relativeUnderUser = MapWindowsPathToProtonUserRelative(profile.ConfigPath);
        if (!string.IsNullOrWhiteSpace(relativeUnderUser))
        {
            foreach (string userRoot in protonUserRoots)
            {
                foreach (string matched in ResolveWildcardCaseInsensitive(userRoot, relativeUnderUser))
                {
                    results.Add(matched);
                }
            }
        }

        return results.ToList();
    }

    private static List<string> ResolveSteamCommonPaths(string rawPath)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var matchedPaths = new HashSet<string>(comparer);

        string normalized = rawPath.Replace('\\', '/').Trim();
        const string token = "{STEAM_COMMON}/";
        int idx = normalized.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return matchedPaths.ToList();

        string relativeUnderCommon = normalized[(idx + token.Length)..];
        foreach (string commonDir in DiscoverSteamCommonDirectories())
        {
            foreach (string matched in ResolveWildcardCaseInsensitive(commonDir, relativeUnderCommon))
            {
                matchedPaths.Add(matched);
            }
        }

        return matchedPaths.ToList();
    }

    public static List<string> DiscoverSteamCommonDirectories()
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var steamRoots = new HashSet<string>(comparer);

        if (OperatingSystem.IsLinux())
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(home))
            {
                string[] candidateSteamDirs =
                {
                    Path.Combine(home, ".local", "share", "Steam"),
                    Path.Combine(home, ".steam", "steam"),
                    Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam")
                };

                foreach (string dir in candidateSteamDirs)
                {
                    if (!Directory.Exists(dir)) continue;
                    steamRoots.Add(ResolveRealPath(dir));
                    ParseLibraryFoldersVdf(Path.Combine(dir, "steamapps", "libraryfolders.vdf"), steamRoots);
                }
            }
        }
        else
        {
            var candidateRoots = new List<string>
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam")
            };

            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;
                    string root = drive.RootDirectory.FullName;
                    candidateRoots.Add(Path.Combine(root, "Steam"));
                    candidateRoots.Add(Path.Combine(root, "SteamLibrary"));
                    candidateRoots.Add(Path.Combine(root, "Program Files (x86)", "Steam"));
                    candidateRoots.Add(Path.Combine(root, "Games", "Steam"));
                    candidateRoots.Add(Path.Combine(root, "Games", "SteamLibrary"));
                }
            }
            catch { }

            foreach (string dir in candidateRoots)
            {
                if (!Directory.Exists(dir)) continue;
                steamRoots.Add(dir);
                ParseLibraryFoldersVdf(Path.Combine(dir, "steamapps", "libraryfolders.vdf"), steamRoots);
            }
        }

        var commonDirs = new HashSet<string>(comparer);
        foreach (string lib in steamRoots)
        {
            string common = Path.Combine(lib, "steamapps", "common");
            if (Directory.Exists(common))
                commonDirs.Add(common);
        }

        return commonDirs.ToList();
    }

    private static string? MapWindowsPathToProtonUserRelative(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return null;

        string normalized = rawPath.Replace('\\', '/').Trim();
        if (normalized.StartsWith("%APPDATA%/", StringComparison.OrdinalIgnoreCase))
            return "AppData/Roaming/" + normalized["%APPDATA%/".Length..];

        if (normalized.StartsWith("%LOCALAPPDATA%/", StringComparison.OrdinalIgnoreCase))
            return "AppData/Local/" + normalized["%LOCALAPPDATA%/".Length..];

        if (normalized.StartsWith("%USERPROFILE%/", StringComparison.OrdinalIgnoreCase))
            return normalized["%USERPROFILE%/".Length..];

        return null;
    }

    public static List<string> DiscoverLinuxProtonUserRoots()
    {
        var userRoots = new HashSet<string>(StringComparer.Ordinal);
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(home)) return new List<string>();

        var steamRoots = new HashSet<string>(StringComparer.Ordinal);
        string[] candidateSteamDirs =
        {
            Path.Combine(home, ".local", "share", "Steam"),
            Path.Combine(home, ".steam", "steam"),
            Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam")
        };

        foreach (string dir in candidateSteamDirs)
        {
            if (Directory.Exists(dir))
            {
                steamRoots.Add(ResolveRealPath(dir));
                ParseLibraryFoldersVdf(Path.Combine(dir, "steamapps", "libraryfolders.vdf"), steamRoots);
            }
        }

        foreach (string lib in steamRoots)
        {
            string compatDir = Path.Combine(lib, "steamapps", "compatdata");
            if (!Directory.Exists(compatDir)) continue;

            try
            {
                foreach (string appDir in Directory.EnumerateDirectories(compatDir))
                {
                    string steamUserDir = Path.Combine(appDir, "pfx", "drive_c", "users", "steamuser");
                    if (Directory.Exists(steamUserDir))
                        userRoots.Add(steamUserDir);
                }
            }
            catch { }
        }

        // Also check common Heroic / Lutris Wine prefixes
        string[] extraPrefixParents =
        {
            Path.Combine(home, "Games", "Heroic", "Prefixes"),
            Path.Combine(home, "Games", "Heroic", "Prefixes", "default"),
            Path.Combine(home, "Games", "Lutris")
        };

        foreach (string parent in extraPrefixParents)
        {
            if (!Directory.Exists(parent)) continue;
            try
            {
                foreach (string prefix in Directory.EnumerateDirectories(parent))
                {
                    string usersDir = Path.Combine(prefix, "pfx", "drive_c", "users");
                    if (!Directory.Exists(usersDir))
                        usersDir = Path.Combine(prefix, "drive_c", "users");

                    if (!Directory.Exists(usersDir)) continue;
                    foreach (string uDir in Directory.EnumerateDirectories(usersDir))
                    {
                        string uName = Path.GetFileName(uDir);
                        if (!string.Equals(uName, "Public", StringComparison.OrdinalIgnoreCase))
                            userRoots.Add(uDir);
                    }
                }
            }
            catch { }
        }

        return userRoots.ToList();
    }

    private static void ParseLibraryFoldersVdf(string vdfPath, HashSet<string> libraries)
    {
        if (!File.Exists(vdfPath)) return;
        try
        {
            string content = File.ReadAllText(vdfPath);
            foreach (Match m in Regex.Matches(content, "\"path\"\\s+\"([^\"]+)\""))
            {
                string libPath = m.Groups[1].Value.Replace("\\\\", "\\");
                if (Directory.Exists(libPath))
                    libraries.Add(ResolveRealPath(libPath));
            }
        }
        catch { }
    }

    private static string ResolveRealPath(string path)
    {
        try
        {
            var info = new DirectoryInfo(path);
            return info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? info.FullName;
        }
        catch
        {
            return path;
        }
    }

    private static List<string> ResolveWildcardCaseInsensitive(string rootDir, string relativePattern)
    {
        var results = new List<string>();
        if (!Directory.Exists(rootDir) || string.IsNullOrWhiteSpace(relativePattern))
            return results;

        var parts = relativePattern.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        var currentDirs = new List<string> { rootDir };

        for (int i = 0; i < parts.Length; i++)
        {
            string segment = parts[i];
            bool isLast = i == parts.Length - 1;
            var next = new List<string>();
            var segRegex = BuildWildcardRegex(segment);

            foreach (string dir in currentDirs)
            {
                if (!Directory.Exists(dir)) continue;
                try
                {
                    if (isLast)
                    {
                        foreach (string file in Directory.EnumerateFiles(dir))
                        {
                            if (segRegex.IsMatch(Path.GetFileName(file)))
                                results.Add(file);
                        }
                    }
                    else
                    {
                        foreach (string sub in Directory.EnumerateDirectories(dir))
                        {
                            if (segRegex.IsMatch(Path.GetFileName(sub)))
                                next.Add(sub);
                        }
                    }
                }
                catch { }
            }

            currentDirs = next;
            if (currentDirs.Count == 0 && !isLast)
                break;
        }

        return results;
    }

    private static Regex BuildWildcardRegex(string wildcard)
    {
        string escaped = Regex.Escape(wildcard).Replace("\\*", ".*").Replace("\\?", ".");
        return new Regex($"^{escaped}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public static string ExpandUserPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return "";
        string expanded = Environment.ExpandEnvironmentVariables(rawPath);
        if (expanded.StartsWith("~/") || expanded == "~")
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            expanded = expanded.Length == 1 ? home : Path.Combine(home, expanded[2..]);
        }
        return expanded;
    }

    public static List<string> ResolveConfigPaths(string rawPath)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(rawPath)) return results;

        if (rawPath.Contains("{STEAM_COMMON}", StringComparison.OrdinalIgnoreCase))
            return ResolveSteamCommonPaths(rawPath);

        string expanded = ExpandUserPath(rawPath);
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

    public static bool IsGameProcessRunning(List<string> processNames)
    {
        if (processNames.Count == 0) return false;

        if (OperatingSystem.IsLinux())
        {
            return IsAnyLinuxProcessMatching(processNames);
        }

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

    public static bool IsAnyLinuxProcessMatching(IEnumerable<string> processNames)
    {
        var targets = processNames.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        if (targets.Count == 0) return false;

        try
        {
            foreach (string dir in Directory.EnumerateDirectories("/proc"))
            {
                string pidStr = Path.GetFileName(dir);
                if (pidStr.Length == 0 || !char.IsDigit(pidStr[0])) continue;

                try
                {
                    string cmdlinePath = Path.Combine(dir, "cmdline");
                    string cmd = File.ReadAllText(cmdlinePath).Replace('\0', ' ');
                    if (string.IsNullOrWhiteSpace(cmd)) continue;

                    foreach (string name in targets)
                    {
                        if (cmd.Contains(name, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
                catch { }
            }
        }
        catch { }

        return false;
    }
}
