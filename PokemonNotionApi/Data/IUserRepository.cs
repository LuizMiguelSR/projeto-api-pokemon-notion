using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public interface IUserRepository
{
    /// <summary>
    /// Login pelo Google. Conta existente entra direto; conta nova só é criada com um convite válido
    /// (consumido na mesma transação) ou se o e-mail é de administrador.
    /// </summary>
    Task<SignInResult> SignInFromGoogleAsync(string googleSubject, string email, string name, bool isAdmin,
        string? inviteCode, CancellationToken cancellationToken);
    Task<(string Role, bool Active)?> GetAccessAsync(Guid userId, CancellationToken cancellationToken);
    Task<IReadOnlyList<AppUser>> ListAsync(CancellationToken cancellationToken);
    Task<AppUser?> GetAsync(Guid userId, CancellationToken cancellationToken);
    Task<string?> GetPublicNameAsync(Guid userId, CancellationToken cancellationToken);
    Task SetActiveAsync(Guid userId, bool active, CancellationToken cancellationToken);

    /// <summary>E-mail decifrado (só para conferir a conta dona; nunca exibido inteiro).</summary>
    Task<string?> GetEmailAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Exclui a conta e tudo dela (cartas, fichários, notas, convites, sessões).</summary>
    Task<bool> DeleteAsync(Guid userId, CancellationToken cancellationToken);
}
