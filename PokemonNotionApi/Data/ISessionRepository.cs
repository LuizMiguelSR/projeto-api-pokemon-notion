using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public interface ISessionRepository
{
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromDays(14);
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(30);
    public const int MaxActivePerUser = 10;

    Task<Guid> CreateAsync(Guid userId, string device, string ipPrefix, CancellationToken cancellationToken);

    /// <summary>Dono da sessão, se ela está ativa (não revogada, não vencida, sem passar do tempo ocioso).</summary>
    Task<Guid?> GetActiveOwnerAsync(Guid sessionId, CancellationToken cancellationToken);

    Task TouchAsync(Guid sessionId, CancellationToken cancellationToken);
    Task<IReadOnlyList<UserSession>> ListActiveAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> RevokeAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Revoga todas as sessões do usuário, menos <paramref name="except"/>. Devolve os ids revogados.</summary>
    Task<IReadOnlyList<Guid>> RevokeAllAsync(Guid userId, Guid? except, CancellationToken cancellationToken);
}
