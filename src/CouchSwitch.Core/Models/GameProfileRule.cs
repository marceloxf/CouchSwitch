using System.Text.Json.Serialization;

namespace CouchSwitch.Models;

public class GameProfileDefinition
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("configPath")]
    public string ConfigPath { get; set; } = "";

    [JsonPropertyName("linuxConfigPath")]
    public string? LinuxConfigPath { get; set; }

    [JsonPropertyName("steamAppId")]
    public string? SteamAppId { get; set; }

    [JsonPropertyName("format")]
    public string Format { get; set; } = "regex"; // "regex" | "cyberpunk_json"

    [JsonPropertyName("processNames")]
    public List<string> ProcessNames { get; set; } = new();

    // Adaptive hardware/resolution rules applied on both Desk and Couch based on target screen and hardware
    [JsonPropertyName("adaptiveRules")]
    public List<ProfilePatchRule> AdaptiveRules { get; set; } = new();

    // Mode-specific rules (e.g. Headphones vs TV Speakers, or explicit overrides)
    [JsonPropertyName("deskRules")]
    public List<ProfilePatchRule> DeskRules { get; set; } = new();

    [JsonPropertyName("couchRules")]
    public List<ProfilePatchRule> CouchRules { get; set; } = new();
}

public class ProfilePatchRule
{
    [JsonPropertyName("gpuVendor")]
    public string? GpuVendor { get; set; } // null = Any, "AMD", "NVIDIA", "INTEL"

    [JsonPropertyName("renderTiers")]
    public List<string>? RenderTiers { get; set; } // "NativeUltra", "QualityUpscale", "BalancedUpscale", "PerformanceUpscale"

    [JsonPropertyName("textureTiers")]
    public List<string>? TextureTiers { get; set; } // "Ultra", "High", "Medium", "Low"

    [JsonPropertyName("cpuTiers")]
    public List<string>? CpuTiers { get; set; } // "High", "Mid", "Low"

    [JsonPropertyName("allowRayTracing")]
    public bool? AllowRayTracing { get; set; }

    [JsonPropertyName("minVramGb")]
    public int? MinVramGb { get; set; }

    [JsonPropertyName("maxVramGb")]
    public int? MaxVramGb { get; set; }

    [JsonPropertyName("minRamGb")]
    public int? MinRamGb { get; set; }

    // Regex mode
    [JsonPropertyName("pattern")]
    public string? Pattern { get; set; }

    [JsonPropertyName("replacement")]
    public string? Replacement { get; set; }

    // Cyberpunk JSON mode
    [JsonPropertyName("group")]
    public string? Group { get; set; }

    [JsonPropertyName("option")]
    public string? Option { get; set; }

    [JsonPropertyName("value")]
    public string? Value { get; set; }

    [JsonPropertyName("index")]
    public int? Index { get; set; }

    [JsonPropertyName("boolValue")]
    public bool? BoolValue { get; set; }
}
