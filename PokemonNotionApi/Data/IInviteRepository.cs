using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public interface IInviteRepository
{
    public const int MaxPendingPerUser = 10;
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>Cria um convite e devolve o código (só aparece aqui; no banco fica o hash). Null se passou do limite.</summary>
    Task<string?> CreateAsync(Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Invite>> ListAsync(Guid userId, CancellationToken cancellationToken);
    Task<bool> RevokeAsync(Guid inviteId, Guid userId, CancellationToken cancellationToken);

    /// <summary>Quem convidou, se o código está válido (não usado, não vencido, autor ativo).</summary>
    Task<Guid?> GetPendingInviterAsync(string code, CancellationToken cancellationToken);
}
