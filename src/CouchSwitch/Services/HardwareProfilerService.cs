using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CouchSwitch.Services;

public enum RenderTargetTier
{
    PerformanceUpscale = 1, // Aggressive upscaling (e.g. 1080p internal -> 4K) + Medium settings
    BalancedUpscale = 2,    // Balanced DLSS/FSR/XeSS + Medium/High settings
    QualityUpscale = 3,     // Quality DLSS/FSR/XeSS + High/Ultra settings
    NativeUltra = 4         // Native resolution (no upscaling needed) + Ultra settings
}

public record SystemHardwareSummary(
    string GpuName,
    string GpuVendor,
    int GpuVramGb,
    int GpuTier,
    string CpuName,
    int CpuCores,
    int CpuThreads,
    bool IsX3dCpu,
    string CpuTier,
    int SystemRamGb)
{
    public string ShortBadge => $"{GpuName} ({GpuVramGb}GB) • {CpuCores}C/{CpuThreads}T • {SystemRamGb}GB RAM";
}

public record EvaluatedDisplayOptimization(
    RenderTargetTier RenderTier,
    string TextureTier,
    string CrowdCpuTier,
    bool AllowRayTracing,
    string HumanSummary);

public class HardwareProfilerService
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private class MEMORYSTATUSEX
    {
        public uint dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>();
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

    private SystemHardwareSummary? _cached;

    public SystemHardwareSummary GetHardwareSummary()
    {
        if (_cached != null) return _cached;

        var (gpuName, gpuVendor, wmiVramBytes) = QueryPrimaryGpuWmi();
        int regVramGb = QueryRegistryVramGb(gpuName);
        int vramGb = regVramGb > 0
            ? regVramGb
            : wmiVramBytes > 0
                ? Math.Max(1, (int)Math.Round(wmiVramBytes / (1024.0 * 1024.0 * 1024.0)))
                : 8;

        int gpuTier = ClassifyGpuTier(gpuName, vramGb);
        var (cpuName, cores, threads) = QueryCpuWmi();
        bool isX3d = cpuName.Contains("X3D", StringComparison.OrdinalIgnoreCase);
        string cpuTier = (isX3d || (cores >= 8 && threads >= 16)) ? "High" : cores >= 6 ? "Mid" : "Low";
        int ramGb = QuerySystemRamGb();

        _cached = new SystemHardwareSummary(
            gpuName,
            gpuVendor,
            vramGb,
            gpuTier,
            cpuName,
            cores,
            threads,
            isX3d,
            cpuTier,
            ramGb);

        return _cached;
    }

    public EvaluatedDisplayOptimization EvaluateForDisplay(int width, int height, int refreshHz, string preference = "Auto")
    {
        var hw = GetHardwareSummary();
        int w = Math.Max(640, width);
        int h = Math.Max(480, height);
        int hz = Math.Clamp(refreshHz, 30, 360);

        double base1080p = 1920.0 * 1080.0;
        double pixelRatio = ((double)w * h) / base1080p; // 1.0 = 1080p, 1.78 = 1440p, 4.0 = 4K
        double hzMultiplier = hz >= 100 ? 1.35 : 1.0;
        double displayDemand = pixelRatio * hzMultiplier;

        double gpuPower = hw.GpuTier switch
        {
            5 => 5.30, // RTX 4080/4090/5080/5090, RX 7900 XTX
            4 => 2.90, // RX 6800 XT, RX 7800 XT, RX 9070, RTX 3080/4070/5070
            3 => 1.90, // RTX 3060 Ti/3070/4060, RX 6700 XT/7600, Arc B580
            2 => 1.15, // GTX 1660, RTX 2060/3050/3060, RX 6600/580
            _ => 0.65  // Handheld APUs, GTX 1650, iGPUs
        };

        // Penalize slightly if system RAM < 16GB or CPU is 4-core when targeting high refresh
        if (hw.SystemRamGb < 16) gpuPower *= 0.85;
        if (hw.CpuTier == "Low" && hz >= 90) gpuPower *= 0.85;

        double ratio = gpuPower / Math.Max(0.5, displayDemand);

        RenderTargetTier tier = ratio >= 1.30
            ? RenderTargetTier.NativeUltra
            : ratio >= 0.65
                ? RenderTargetTier.QualityUpscale
                : ratio >= 0.42
                    ? RenderTargetTier.BalancedUpscale
                    : RenderTargetTier.PerformanceUpscale;

        if (string.Equals(preference, "Quality", StringComparison.OrdinalIgnoreCase) && tier < RenderTargetTier.NativeUltra)
            tier = (RenderTargetTier)((int)tier + 1);
        else if (string.Equals(preference, "Performance", StringComparison.OrdinalIgnoreCase) && tier > RenderTargetTier.PerformanceUpscale)
            tier = (RenderTargetTier)((int)tier - 1);

        // Texture guardrail based on VRAM + System RAM + Target Resolution
        string textureTier;
        if (hw.GpuVramGb >= 12 && hw.SystemRamGb >= 16)
            textureTier = "Ultra";
        else if (hw.GpuVramGb >= 8 && hw.SystemRamGb >= 16)
            textureTier = w >= 3840 ? "High" : "Ultra";
        else if (hw.GpuVramGb >= 6 && hw.SystemRamGb >= 12)
            textureTier = "Medium";
        else
            textureTier = "Low";

        bool allowRt = (hw.GpuVendor == "NVIDIA" && hw.GpuTier >= 4 && tier >= RenderTargetTier.QualityUpscale && pixelRatio <= 4.1)
                       || (hw.GpuTier >= 4 && tier == RenderTargetTier.NativeUltra && pixelRatio <= 1.85);

        string upscalerName = hw.GpuVendor switch
        {
            "NVIDIA" => "DLSS",
            "AMD" => "FSR",
            "INTEL" => "XeSS",
            _ => "Upscale"
        };

        string resTag = FormatResolutionShort(w, h);
        string summary = tier switch
        {
            RenderTargetTier.NativeUltra => $"{resTag} Native Ultra",
            RenderTargetTier.QualityUpscale => $"{resTag} + {upscalerName} Quality",
            RenderTargetTier.BalancedUpscale => $"{resTag} + {upscalerName} Balanced",
            _ => $"{resTag} + {upscalerName} Performance"
        };

        return new EvaluatedDisplayOptimization(tier, textureTier, hw.CpuTier, allowRt, summary);
    }

    public static string FormatResolutionShort(int width, int height)
    {
        if (width >= 3800 || height >= 2100) return "4K";
        if (height == 1440 && width > 3000) return "UWQHD";
        if (height >= 1400) return "1440p";
        if (height >= 1050) return "1080p";
        if (height >= 700) return "720p";
        return $"{width}x{height}";
    }

    private static int ClassifyGpuTier(string gpuName, int vramGb)
    {
        string n = gpuName.ToUpperInvariant();

        // Integrated / Handheld APUs first
        if (n.Contains("UHD GRAPHICS") || n.Contains("IRIS") || n.Contains("VEGA 8") || n.Contains("VEGA 7") ||
            n.Contains("780M") || n.Contains("890M") || n.Contains("680M") || n.Equals("AMD RADEON(TM) GRAPHICS"))
            return 1;

        // Tier 5 — Enthusiast 4K Native/High-Refresh
        if (Regex.IsMatch(n, @"RTX\s*(5090|5080|4090|4080)") ||
            Regex.IsMatch(n, @"RX\s*(7900\s*XTX|7900\s*XT|9070\s*XT)"))
            return 5;

        // Tier 4 — High-End 1440p Ultra / 4K Quality
        if (Regex.IsMatch(n, @"RTX\s*(5070|4070|3090|3080)") ||
            Regex.IsMatch(n, @"RX\s*(9070|7900|7800|7700|6950|6900|6800)"))
            return 4;

        // Tier 3 — Solid Mid-Range
        if (Regex.IsMatch(n, @"RTX\s*(5060|4060|3070|3060\s*TI|2080|2070)") ||
            Regex.IsMatch(n, @"RX\s*(7600|6750|6700|6650|6600\s*XT|5700)") ||
            Regex.IsMatch(n, @"ARC\s*(B580|B570|A770|A750)"))
            return 3;

        // Tier 2 — Entry Dedicated
        if (Regex.IsMatch(n, @"RTX\s*(3060|3050|2060)") ||
            Regex.IsMatch(n, @"GTX\s*(1660|1080|1070|1060)") ||
            Regex.IsMatch(n, @"RX\s*(6600|6500|5600|5500|590|580|570)") ||
            Regex.IsMatch(n, @"ARC\s*(A580|A380)"))
            return 2;

        // Future/unlisted GPU fallback by VRAM capacity
        if (vramGb >= 20) return 5;
        if (vramGb >= 12) return 4;
        if (vramGb >= 8) return 3;
        if (vramGb >= 6) return 2;
        return 1;
    }

    private static (string Name, string Vendor, ulong AdapterRam) QueryPrimaryGpuWmi()
    {
        var list = new List<(string Name, ulong Ram)>();
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController");
            foreach (ManagementObject obj in searcher.Get())
            {
                string? name = obj["Name"]?.ToString()?.Trim();
                ulong ram = 0;
                if (obj["AdapterRAM"] != null)
                    ulong.TryParse(obj["AdapterRAM"].ToString(), out ram);

                if (!string.IsNullOrWhiteSpace(name))
                    list.Add((name, ram));
            }
        }
        catch { }

        var best = list.FirstOrDefault(g =>
                       !g.Name.Contains("Parsec", StringComparison.OrdinalIgnoreCase) &&
                       !g.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) &&
                       !g.Name.Contains("Remote", StringComparison.OrdinalIgnoreCase) &&
                       !g.Name.Contains("Basic Display", StringComparison.OrdinalIgnoreCase))
                   ;

        string chosenName = string.IsNullOrWhiteSpace(best.Name)
            ? (list.FirstOrDefault().Name ?? "Generic DirectX GPU")
            : best.Name;

        string vendor = "GENERIC";
        if (chosenName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || chosenName.Contains("GeForce", StringComparison.OrdinalIgnoreCase) || chosenName.Contains("RTX", StringComparison.OrdinalIgnoreCase) || chosenName.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            vendor = "NVIDIA";
        else if (chosenName.Contains("AMD", StringComparison.OrdinalIgnoreCase) || chosenName.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
            vendor = "AMD";
        else if (chosenName.Contains("Intel", StringComparison.OrdinalIgnoreCase) || chosenName.Contains("Arc", StringComparison.OrdinalIgnoreCase))
            vendor = "INTEL";

        return (chosenName, vendor, best.Ram);
    }

    private static int QueryRegistryVramGb(string gpuName)
    {
        const string displayClassKey = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";
        int maxFoundGb = 0;

        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(displayClassKey);
            if (root == null) return 0;

            foreach (string subName in root.GetSubKeyNames())
            {
                if (!subName.StartsWith('0')) continue;
                using var sub = root.OpenSubKey(subName);
                if (sub == null) continue;

                string desc = sub.GetValue("DriverDesc")?.ToString() ?? "";
                object? qwVal = sub.GetValue("HardwareInformation.qwMemorySize");
                long bytes = qwVal switch
                {
                    long l => l,
                    ulong ul => (long)ul,
                    byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                    int i => i,
                    _ => 0
                };

                if (bytes <= 0) continue;
                int gb = (int)Math.Round(bytes / (1024.0 * 1024.0 * 1024.0));

                if (!string.IsNullOrWhiteSpace(gpuName) && desc.Contains(gpuName, StringComparison.OrdinalIgnoreCase))
                    return gb;

                if (gb > maxFoundGb)
                    maxFoundGb = gb;
            }
        }
        catch { }

        return maxFoundGb;
    }

    private static (string Name, int Cores, int Threads) QueryCpuWmi()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor");
            foreach (ManagementObject obj in searcher.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? "x64 Processor";
                int cores = obj["NumberOfCores"] != null ? Convert.ToInt32(obj["NumberOfCores"]) : Environment.ProcessorCount / 2;
                int threads = obj["NumberOfLogicalProcessors"] != null ? Convert.ToInt32(obj["NumberOfLogicalProcessors"]) : Environment.ProcessorCount;
                return (name, Math.Max(1, cores), Math.Max(1, threads));
            }
        }
        catch { }

        return ("x64 Processor", Math.Max(2, Environment.ProcessorCount / 2), Environment.ProcessorCount);
    }

    private static int QuerySystemRamGb()
    {
        try
        {
            var mem = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
            {
                return Math.Max(4, (int)Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0)));
            }
        }
        catch { }
        return 16;
    }
}
