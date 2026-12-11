using PokemonNotionApi.Data;

namespace PokemonNotionApi.Services;

/// <summary>
/// Completa o logo e o símbolo das coleções que já estão no app sem eles (usando <see cref="SetArtworkService"/>):
/// pouco depois de o app iniciar e depois a cada 12 horas, porque coleções novas costumam ganhar logo dias depois.
/// </summary>
public sealed class SetArtworkBackfillService(IServiceScopeFactory scopes, ILogger<SetArtworkBackfillService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
            using var timer = new PeriodicTimer(TimeSpan.FromHours(12));
            do
            {
                try { await RunAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogWarning(ex, "Falha ao completar logos de coleções.");
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var catalog = scope.ServiceProvider.GetRequiredService<ICatalogRepository>();
        var artwork = scope.ServiceProvider.GetRequiredService<SetArtworkService>();
        var sets = (await catalog.GetSetProgressAsync(null, cancellationToken))
            .Select(p => p.Set).Where(s => s.LogoUrl is null || s.SymbolUrl is null).ToList();
        foreach (var set in sets)
        {
            var (logo, symbol) = await artwork.FindAsync(set.Id, set.PrintedTotal, set.ReleaseDate, cancellationToken);
            if ((set.LogoUrl is null && logo is not null) || (set.SymbolUrl is null && symbol is not null))
            {
                await catalog.UpsertSetAsync(set with { LogoUrl = set.LogoUrl ?? logo, SymbolUrl = set.SymbolUrl ?? symbol }, cancellationToken);
                logger.LogInformation("Logo da coleção {SetId} completado por outra fonte.", set.Id);
            }
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
    }
}
