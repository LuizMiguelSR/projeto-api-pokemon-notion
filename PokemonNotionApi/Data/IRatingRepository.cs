using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public enum RateResult { Saved, NotFound, OwnBinder }

public interface IRatingRepository
{
    Task<RatingSummary> GetSummaryAsync(string kind, string slug, Guid? viewerId, Guid ownerId, CancellationToken cancellationToken);

    /// <summary>Grava (ou troca) a nota de 1 a 5. Só para fichário público, de dono ativo, que não seja do próprio usuário.</summary>
    Task<RateResult> RateAsync(string kind, string slug, Guid userId, int stars, CancellationToken cancellationToken);

    /// <summary>Fichários públicos dos dois tipos, do melhor avaliado (média bayesiana) para o pior; sem nota vão por último, por visitas.</summary>
    Task<IReadOnlyList<RankedBinder>> GetTopAsync(int limit, CancellationToken cancellationToken);

    Task DeleteForBinderAsync(string kind, string slug, CancellationToken cancellationToken);
}
