using Microsoft.Extensions.Options;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Services;

/// <summary>
/// Carta nova não espera o ciclo diário: a cada poucos minutos consulta na Liga as cartas que alguém tem
/// e que nunca foram consultadas (vindas da busca, da importação do Obsidian ou do fichário).
/// Depois disso elas seguem no ciclo de uma vez por dia do <see cref="AutomaticSyncService"/>.
/// </summary>
public sealed class NewCardPriceService(
    IServiceScopeFactory scopeFactory,
    IOptions<AutomaticSyncOptions> options,
    ILogger<NewCardPriceService> logger) : BackgroundService
{
    private const int BatchSize = 25;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.Enabled || settings.NewCardsIntervalMinutes <= 0)
        {
            logger.LogInformation("Price lookup for new cards is disabled.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(settings.NewCardsIntervalMinutes));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var result = await scope.ServiceProvider.GetRequiredService<PriceUpdateService>()
                        .UpdateAsync(PriceScope.NewCards, BatchSize, null, stoppingToken);
                    if (result.Total > 0)
                        logger.LogInformation("Preço de cartas novas: {@Result}", result);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Falha ao consultar o preço das cartas novas.");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
