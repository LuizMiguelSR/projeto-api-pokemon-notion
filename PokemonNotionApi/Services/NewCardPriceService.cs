using Microsoft.Extensions.Options;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Services;

/// <summary>
/// Carta nova não espera o ciclo diário: consulta na Liga as cartas que alguém tem e que nunca foram
/// consultadas. Roda na hora quando alguém adiciona uma carta (<see cref="NewCardSignal"/>) e, de reserva,
/// a cada poucos minutos (importação do Obsidian, fichários etc.).
/// Depois disso elas seguem no ciclo de uma vez por dia do <see cref="AutomaticSyncService"/>.
/// </summary>
public sealed class NewCardPriceService(
    IServiceScopeFactory scopeFactory,
    NewCardSignal signal,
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

        var interval = TimeSpan.FromMinutes(settings.NewCardsIntervalMinutes);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // Acordado por uma carta adicionada: espera um pouco para juntar os cliques seguidos (+Normal, +Foil…).
                if (await signal.WaitAsync(interval, stoppingToken))
                    await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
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
