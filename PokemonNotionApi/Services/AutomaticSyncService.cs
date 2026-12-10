using Microsoft.Extensions.Options;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Services;

public sealed class AutomaticSyncService(
    IServiceScopeFactory scopeFactory,
    IOperationLog operationLog,
    IOptions<AutomaticSyncOptions> options,
    ILogger<AutomaticSyncService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled)
        {
            logger.LogInformation("Automatic card price synchronization is disabled.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(settings.IntervalHours));
        try
        {
            // Run at startup, then on each interval. Await each run to avoid overlap.
            do
            {
                try
                {
                    logger.LogInformation("Starting automatic card price synchronization.");
                    using var scope = scopeFactory.CreateScope();
                    var prices = scope.ServiceProvider.GetRequiredService<PriceUpdateService>();
                    var result = await prices.UpdateAsync(PriceScope.Daily, null, null, stoppingToken);
                    logger.LogInformation("Automatic card price synchronization finished: {@Result}", result);
                    await operationLog.WriteAsync("Sincronizacao", result.Failed == 0, result, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    await operationLog.WriteAsync("Sincronizacao", false, new { error = ex.GetType().Name, ex.Message }, stoppingToken);
                    logger.LogError(ex,
                        "Automatic card price synchronization failed. The next scheduled run will still execute.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal shutdown: cancellation also stops an active Scrapling process.
        }
    }
}
