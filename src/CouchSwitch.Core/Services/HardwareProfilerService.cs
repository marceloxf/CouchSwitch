using System.Text.RegularExpressions;
using CouchSwitch.Models;

namespace CouchSwitch.Services;

public enum RenderTargetTier
{
    PerformanceUpscale = 1, // Aggressive upscaling + Medium settings
    BalancedUpscale = 2,    // Balanced DLSS/FSR/XeSS + Medium/High settings
    QualityUpscale = 3,     // Quality DLSS/FSR/XeSS + High/Ultra settings
    NativeUltra = 4         // Native resolution + Ultra settings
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
    private readonly IHardwareProbe _probe;
    private SystemHardwareSummary? _cached;

    public HardwareProfilerService(IHardwareProbe probe)
    {
        _probe = probe;
    }

    public SystemHardwareSummary GetHardwareSummary()
    {
        if (_cached != null) return _cached;

        RawHardwareInfo raw = _probe.Probe();
        int vramGb = raw.GpuVramGb > 0 ? raw.GpuVramGb : 8;
        int gpuTier = ClassifyGpuTier(raw.GpuName, vramGb);
        int cores = Math.Max(1, raw.CpuCores);
        int threads = Math.Max(cores, raw.CpuThreads);
        bool isX3d = raw.CpuName.Contains("X3D", StringComparison.OrdinalIgnoreCase);
        string cpuTier = (isX3d || (cores >= 8 && threads >= 16)) ? "High" : cores >= 6 ? "Mid" : "Low";
        int ramGb = Math.Max(4, raw.SystemRamGb);

        _cached = new SystemHardwareSummary(
            raw.GpuName,
            raw.GpuVendor,
            vramGb,
            gpuTier,
            raw.CpuName,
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
        double pixelRatio = ((double)w * h) / base1080p;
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

    public static string DetectGpuVendor(string gpuName)
    {
        if (gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("RTX", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("GTX", StringComparison.OrdinalIgnoreCase))
            return "NVIDIA";

        if (gpuName.Contains("AMD", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("ATI", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("Navi", StringComparison.OrdinalIgnoreCase))
            return "AMD";

        if (gpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase) ||
            gpuName.Contains("Arc", StringComparison.OrdinalIgnoreCase))
            return "INTEL";

        return "GENERIC";
    }

    private static int ClassifyGpuTier(string gpuName, int vramGb)
    {
        string n = gpuName.ToUpperInvariant();

        if (n.Contains("UHD GRAPHICS") || n.Contains("IRIS") || n.Contains("VEGA 8") || n.Contains("VEGA 7") ||
            n.Contains("780M") || n.Contains("890M") || n.Contains("680M") || n.Equals("AMD RADEON(TM) GRAPHICS"))
            return 1;

        if (Regex.IsMatch(n, @"RTX\s*(5090|5080|4090|4080)") ||
            Regex.IsMatch(n, @"RX\s*(7900\s*XTX|7900\s*XT|9070\s*XT)"))
            return 5;

        if (Regex.IsMatch(n, @"RTX\s*(5070|4070|3090|3080)") ||
            Regex.IsMatch(n, @"RX\s*(9070|7900|7800|7700|6950|6900|6800)"))
            return 4;

        if (Regex.IsMatch(n, @"RTX\s*(5060|4060|3070|3060\s*TI|2080|2070)") ||
            Regex.IsMatch(n, @"RX\s*(7600|6750|6700|6650|6600\s*XT|5700)") ||
            Regex.IsMatch(n, @"ARC\s*(B580|B570|A770|A750)"))
            return 3;

        if (Regex.IsMatch(n, @"RTX\s*(3060|3050|2060)") ||
            Regex.IsMatch(n, @"GTX\s*(1660|1080|1070|1060)") ||
            Regex.IsMatch(n, @"RX\s*(6600|6500|5600|5500|590|580|570)") ||
            Regex.IsMatch(n, @"ARC\s*(A580|A380)"))
            return 2;

        if (vramGb >= 20) return 5;
        if (vramGb >= 12) return 4;
        if (vramGb >= 8) return 3;
        if (vramGb >= 6) return 2;
        return 1;
    }
}
