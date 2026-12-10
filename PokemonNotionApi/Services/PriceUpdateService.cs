using PokemonNotionApi.Data;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Services;

public sealed record PriceUpdateResult(int Total, int Updated, int NotFound, int Failed);

public enum PriceScope
{
    /// <summary>Todas as cartas que alguém tem (botão do admin).</summary>
    All,
    /// <summary>Ciclo diário: só as não consultadas nas últimas 20 h.</summary>
    Daily,
    /// <summary>Cartas recém-adicionadas que nunca foram consultadas.</summary>
    NewCards
}

/// <summary>Atualiza os preços (Liga Pokémon) das cartas que pelo menos um usuário tem.</summary>
public sealed class PriceUpdateService(
    ICatalogRepository catalog,
    CardPriceHistoryRepository history,
    LigaPokemonScraperService liga,
    Infrastructure.Realtime.LiveNotifier live,
    ILogger<PriceUpdateService> logger)
{
    /// <summary>Uma consulta à Liga por vez no app inteiro (ciclo diário, cartas novas e botão do admin).</summary>
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static readonly TimeSpan DailyWindow = TimeSpan.FromHours(20);

    public Task<PriceUpdateResult> UpdateAllAsync(IProgress<JobProgress>? progress, CancellationToken cancellationToken) =>
        UpdateAsync(PriceScope.All, null, progress, cancellationToken);

    public async Task<PriceUpdateResult> UpdateAsync(
        PriceScope scope, int? limit, IProgress<JobProgress>? progress, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken);
        try
        {
            return await RunAsync(scope, limit, progress, cancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    private async Task<PriceUpdateResult> RunAsync(
        PriceScope scope, int? limit, IProgress<JobProgress>? progress, CancellationToken cancellationToken)
    {
        var targets = await catalog.GetPricingTargetsAsync(
            scope == PriceScope.Daily ? DateTime.UtcNow - DailyWindow : null,
            scope == PriceScope.NewCards, limit, cancellationToken);
        int updated = 0, notFound = 0, failed = 0;
        progress?.Report(new JobProgress(0, targets.Count, "Consultando preços na Liga Pokémon."));

        for (var i = 0; i < targets.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = targets[i];
            try
            {
                var url = target.LigaUrl;
                if (url is null)
                {
                    var found = await liga.SearchCardAsync(target.Name, target.Number, target.PrintedTotal.ToString(), cancellationToken);
                    url = found?.SourceUrl;
                }

                if (url is null)
                {
                    notFound++;
                    await catalog.MarkPriceCheckedAsync(target.CardId, cancellationToken);
                    continue;
                }

                var card = await liga.GetCardAsync(url, cancellationToken);
                if (card is null)
                {
                    notFound++;
                    await catalog.MarkPriceCheckedAsync(target.CardId, cancellationToken);
                    continue;
                }

                await catalog.UpdatePriceAsync(target.CardId, url,
                    card.PriceValue, card.FoilPriceValue, card.ReverseFoilPriceValue, cancellationToken);
                await live.PriceUpdatedAsync(catalog, target.CardId, target.Name,
                    card.PriceValue, card.FoilPriceValue, card.ReverseFoilPriceValue, cancellationToken);
                await history.SaveAsync(new CardPriceSnapshot
                {
                    PageId = target.CardId,
                    CardName = target.Name,
                    CardNumber = target.Number,
                    SourceUrl = url,
                    ImageUrl = target.ImageUrl,
                    NormalPrice = card.PriceValue,
                    FoilPrice = card.FoilPriceValue,
                    ReverseFoilPrice = card.ReverseFoilPriceValue
                }, cancellationToken);
                updated++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                logger.LogWarning(ex, "Falha ao atualizar o preço de {CardId}.", target.CardId);
                // Marca mesmo assim: a carta volta na próxima rodada diária, sem ficar presa num laço de erro.
                await catalog.MarkPriceCheckedAsync(target.CardId, CancellationToken.None);
            }
            finally
            {
                progress?.Report(new JobProgress(i + 1, targets.Count,
                    $"{i + 1} de {targets.Count}. Atualizadas: {updated}. Não encontradas: {notFound}. Falhas: {failed}."));
            }
        }

        return new PriceUpdateResult(targets.Count, updated, notFound, failed);
    }
}
