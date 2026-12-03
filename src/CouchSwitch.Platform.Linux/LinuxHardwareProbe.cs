using System.Text.RegularExpressions;
using CouchSwitch.Models;
using CouchSwitch.Services;

namespace CouchSwitch.Platform.Linux;

public class LinuxHardwareProbe : IHardwareProbe
{
    public RawHardwareInfo Probe()
    {
        var (gpuName, gpuVendor, vramGb) = ProbeGpu();
        var (cpuName, cores, threads) = ProbeCpu();
        int ramGb = ProbeRamGb();

        return new RawHardwareInfo(gpuName, gpuVendor, vramGb, cpuName, cores, threads, ramGb);
    }

    private static (string Name, string Vendor, int VramGb) ProbeGpu()
    {
        string gpuName = "Linux DRM GPU";
        int vramGb = 0;

        // 1. Read GPU name from lspci
        if (LinuxProcessHelper.CommandExists("lspci"))
        {
            var (rc, stdOut, _) = LinuxProcessHelper.Run("lspci", Array.Empty<string>(), 3000);
            if (rc == 0)
            {
                var gpuLines = stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                    .Where(l => l.Contains("VGA compatible controller", StringComparison.OrdinalIgnoreCase) ||
                                l.Contains("3D controller", StringComparison.OrdinalIgnoreCase) ||
                                l.Contains("Display controller", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                // Prefer discrete AMD/NVIDIA/Intel Arc over integrated graphics
                string? chosen = gpuLines.FirstOrDefault(l =>
                        l.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
                        l.Contains("Radeon RX", StringComparison.OrdinalIgnoreCase) ||
                        l.Contains("Navi", StringComparison.OrdinalIgnoreCase) ||
                        l.Contains("Arc", StringComparison.OrdinalIgnoreCase))
                    ?? gpuLines.FirstOrDefault();

                if (!string.IsNullOrWhiteSpace(chosen))
                {
                    gpuName = CleanLspciGpuName(chosen);
                }
            }
        }

        // 2. Read exact VRAM from /sys/class/drm/card*/device/mem_info_vram_total (AMD amdgpu / Intel xe)
        try
        {
            if (Directory.Exists("/sys/class/drm"))
            {
                long maxVramBytes = 0;
                foreach (string cardDir in Directory.EnumerateDirectories("/sys/class/drm", "card*"))
                {
                    string vramPath = Path.Combine(cardDir, "device", "mem_info_vram_total");
                    if (!File.Exists(vramPath)) continue;
                    string txt = File.ReadAllText(vramPath).Trim();
                    if (long.TryParse(txt, out long bytes) && bytes > maxVramBytes)
                        maxVramBytes = bytes;
                }
                if (maxVramBytes > 0)
                {
                    vramGb = Math.Max(1, (int)Math.Round(maxVramBytes / (1024.0 * 1024.0 * 1024.0)));
                }
            }
        }
        catch { }

        // 3. NVIDIA fallback via nvidia-smi
        if (vramGb == 0 && LinuxProcessHelper.CommandExists("nvidia-smi"))
        {
            var (rc, stdOut, _) = LinuxProcessHelper.Run("nvidia-smi",
                new[] { "--query-gpu=name,memory.total", "--format=csv,noheader,nounits" }, 3000);
            if (rc == 0 && !string.IsNullOrWhiteSpace(stdOut))
            {
                string first = stdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                var parts = first.Split(',', StringSplitOptions.TrimEntries);
                if (parts.Length >= 2)
                {
                    if (!string.IsNullOrWhiteSpace(parts[0])) gpuName = parts[0];
                    if (double.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out double mib))
                        vramGb = Math.Max(1, (int)Math.Round(mib / 1024.0));
                }
            }
        }

        string vendor = HardwareProfilerService.DetectGpuVendor(gpuName);
        if (vramGb == 0) vramGb = 8;

        return (gpuName, vendor, vramGb);
    }

    private static string CleanLspciGpuName(string line)
    {
        int colon = line.IndexOf(": ", StringComparison.Ordinal);
        string desc = colon >= 0 ? line[(colon + 2)..] : line;
        desc = Regex.Replace(desc, @"\s*\(rev\s+[0-9a-fA-F]+\)\s*$", "").Trim();

        // Extract concise marketing model in brackets when available, e.g. "Navi 21 [Radeon RX 6800/6800 XT / 6900 XT]"
        var brackets = Regex.Matches(desc, @"\[([^\]]+)\]");
        if (brackets.Count >= 2)
        {
            string model = brackets[^1].Groups[1].Value.Trim();
            if (desc.Contains("AMD", StringComparison.OrdinalIgnoreCase) && !model.Contains("AMD", StringComparison.OrdinalIgnoreCase))
                return $"AMD {model}";
            if (desc.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) && !model.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
                return $"NVIDIA {model}";
            return model;
        }
        return desc;
    }

    private static (string Name, int Cores, int Threads) ProbeCpu()
    {
        string name = "x64 Processor";
        int threads = Environment.ProcessorCount;
        int cores = Math.Max(1, threads / 2);

        try
        {
            if (File.Exists("/proc/cpuinfo"))
            {
                var physicalCoreIds = new HashSet<string>(StringComparer.Ordinal);
                string currentPhys = "0";
                int parsedCpuCores = 0;

                foreach (string line in File.ReadLines("/proc/cpuinfo"))
                {
                    if (line.StartsWith("model name", StringComparison.OrdinalIgnoreCase) && name == "x64 Processor")
                    {
                        int idx = line.IndexOf(':');
                        if (idx >= 0) name = line[(idx + 1)..].Trim();
                    }
                    else if (line.StartsWith("physical id", StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = line.IndexOf(':');
                        if (idx >= 0) currentPhys = line[(idx + 1)..].Trim();
                    }
                    else if (line.StartsWith("core id", StringComparison.OrdinalIgnoreCase))
                    {
                        int idx = line.IndexOf(':');
                        if (idx >= 0) physicalCoreIds.Add($"{currentPhys}:{line[(idx + 1)..].Trim()}");
                    }
                    else if (line.StartsWith("cpu cores", StringComparison.OrdinalIgnoreCase) && parsedCpuCores == 0)
                    {
                        int idx = line.IndexOf(':');
                        if (idx >= 0) int.TryParse(line[(idx + 1)..].Trim(), out parsedCpuCores);
                    }
                }

                if (physicalCoreIds.Count > 0) cores = physicalCoreIds.Count;
                else if (parsedCpuCores > 0) cores = parsedCpuCores;
            }
        }
        catch { }

        return (name, Math.Max(1, cores), Math.Max(cores, threads));
    }

    private static int ProbeRamGb()
    {
        try
        {
            if (File.Exists("/proc/meminfo"))
            {
                foreach (string line in File.ReadLines("/proc/meminfo"))
                {
                    if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
                    {
                        var m = Regex.Match(line, @"(\d+)");
                        if (m.Success && long.TryParse(m.Groups[1].Value, out long kb))
                        {
                            return Math.Max(4, (int)Math.Round(kb / (1024.0 * 1024.0)));
                        }
                    }
                }
            }
        }
        catch { }

        return 16;
    }
}
