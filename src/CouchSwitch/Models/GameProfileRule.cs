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

    [JsonPropertyName("format")]
    public string Format { get; set; } = "regex"; // "regex" | "cyberpunk_json"

    [JsonPropertyName("processNames")]
    public List<string> ProcessNames { get; set; } = new();

    [JsonPropertyName("deskRules")]
    public List<ProfilePatchRule> DeskRules { get; set; } = new();

    [JsonPropertyName("couchRules")]
    public List<ProfilePatchRule> CouchRules { get; set; } = new();
}

public class ProfilePatchRule
{
    [JsonPropertyName("gpuVendor")]
    public string? GpuVendor { get; set; } // null = Any, "AMD", "NVIDIA", "INTEL"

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
