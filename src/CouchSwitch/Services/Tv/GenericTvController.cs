using CouchSwitch.Models;

namespace CouchSwitch.Services.Tv;

public class GenericTvController : ITvController
{
    public Task WakeAndSwitchInputAsync(SmartTvConfig config, CancellationToken ct = default) => Task.CompletedTask;
    public Task ConfirmInputAsync(SmartTvConfig config, CancellationToken ct = default) => Task.CompletedTask;
    public Task SleepTvAsync(SmartTvConfig config, CancellationToken ct = default) => Task.CompletedTask;
}
