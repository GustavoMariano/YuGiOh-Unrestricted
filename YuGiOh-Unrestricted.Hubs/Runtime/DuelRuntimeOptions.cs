using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace YuGiOh_Unrestricted.Hubs.Runtime;

public sealed class DuelRuntimeOptions
{
    public int RetentionSeconds { get; set; } = 1800;
    public int ReconnectingSeconds { get; set; } = 20;
    public int SweepSeconds { get; set; } = 5;
    public int SendTimeoutSeconds { get; set; } = 5;
}

public sealed class DuelExpiryService(MatchRuntime runtime, TimeProvider clock, IOptions<DuelRuntimeOptions> options,
    ILogger<DuelExpiryService> logger) : BackgroundService
{
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await runtime.DisposeAsync();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.SweepSeconds), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await runtime.SweepAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogError(error, "The duel cleanup pass failed."); }
        }
    }
}
