using CouchSwitch.Models;

namespace CouchSwitch.Services.Tv;

public record DiscoveredTvDevice(string Name, string IpAddress, string MacAddress)
{
    public override string ToString() => string.IsNullOrWhiteSpace(MacAddress)
        ? $"{Name} ({IpAddress})"
        : $"{Name} ({IpAddress} — {MacAddress})";
}

public record HdmiInputOption(string Label, string Uri)
{
    public override string ToString() => Label;
}

public interface ITvController
{
    Task WakeAndSwitchInputAsync(SmartTvConfig config, CancellationToken ct = default);
    Task ConfirmInputAsync(SmartTvConfig config, CancellationToken ct = default);
    Task SleepTvAsync(SmartTvConfig config, CancellationToken ct = default);
}
