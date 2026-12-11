using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public interface ICatalogRepository
{
    Task UpsertSetAsync(CardSet set, CancellationToken cancellationToken);
    Task UpsertCardsAsync(IEnumerable<(Card Card, int SortOrder)> cards, CancellationToken cancellationToken);
    Task<IReadOnlyList<SetProgress>> GetSetProgressAsync(Guid? userId, CancellationToken cancellationToken);
    Task<CardSet?> GetSetAsync(string setId, CancellationToken cancellationToken);

    Task<IReadOnlyList<BinderSlot>> GetBinderAsync(string setId, Guid? userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<OwnedCard>> GetOwnedCardsAsync(Guid userId, CancellationToken cancellationToken);
    Task<Card?> GetCardAsync(string cardId, CancellationToken cancellationToken);
    Task<IReadOnlyDictionary<string, Card>> GetCardsAsync(IReadOnlyCollection<string> cardIds, CancellationToken cancellationToken);
    Task<OwnedCard?> AdjustQuantityAsync(Guid userId, string cardId, CardVariant variant, int delta, CancellationToken cancellationToken);
    Task<bool> SetQuantitiesAsync(Guid userId, string cardId, int normal, int foil, int reverse, CancellationToken cancellationToken);

    Task<BinderShare?> GetShareAsync(Guid userId, string setId, CancellationToken cancellationToken);
    Task<BinderShare> SetShareAsync(Guid userId, string setId, bool isPublic, CancellationToken cancellationToken);
    Task<(Guid OwnerId, string SetId, int Views)?> OpenSharedAsync(string slug, bool countView, CancellationToken cancellationToken);

    /// <summary>
    /// Cartas que algum usuário tem. <paramref name="checkedBefore"/>: só as não consultadas desde então;
    /// <paramref name="neverChecked"/>: só as que nunca foram consultadas (cartas novas). <paramref name="limit"/> opcional.
    /// </summary>
    Task<IReadOnlyList<PricingTarget>> GetPricingTargetsAsync(
        DateTime? checkedBefore, bool neverChecked, int? limit, CancellationToken cancellationToken);
    Task MarkPriceCheckedAsync(string cardId, CancellationToken cancellationToken);
    Task UpdatePriceAsync(string cardId, string ligaUrl, decimal? normal, decimal? foil, decimal? reverse, CancellationToken cancellationToken);
    Task SeedLigaDataAsync(string cardId, string? ligaUrl, decimal? normal, decimal? foil, decimal? reverse, CancellationToken cancellationToken);
    Task<int> MigratePriceHistoryAsync(string fromPageId, string toCardId, CancellationToken cancellationToken);
    Task<IReadOnlyList<PricePoint>> GetPriceHistoryAsync(string cardId, int limit, CancellationToken cancellationToken);

    Task<(int Sets, int Cards, int PublicBinders)> GetStatsAsync(CancellationToken cancellationToken);
    /// <summary>Usuários ativos que têm a carta (para avisar de preço novo).</summary>
    Task<IReadOnlyList<Guid>> GetOwnerIdsAsync(string cardId, CancellationToken cancellationToken);
}
