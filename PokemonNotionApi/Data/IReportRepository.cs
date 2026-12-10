using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public enum ReportResult { Created, AlreadyReported, NotFound, Self }

public interface IReportRepository
{
    Task<ReportResult> ReportMessageAsync(Guid reporterId, long messageId, string reason, string? details, CancellationToken cancellationToken);
    Task<ReportResult> ReportBinderAsync(Guid reporterId, string kind, string slug, string reason, string? details, CancellationToken cancellationToken);

    /// <summary>Denúncias para o admin: abertas primeiro, com o conteúdo denunciado.</summary>
    Task<IReadOnlyList<ReportView>> ListAsync(bool onlyOpen, CancellationToken cancellationToken);
    Task<int> OpenCountAsync(CancellationToken cancellationToken);

    /// <summary>Usuário denunciado numa denúncia ainda aberta, ou null.</summary>
    Task<Guid?> GetOpenReportedUserAsync(long reportId, CancellationToken cancellationToken);

    /// <summary>Fecha a denúncia. Devolve o usuário denunciado.</summary>
    Task<Guid?> ResolveAsync(long reportId, Guid adminId, string resolution, CancellationToken cancellationToken);

    /// <summary>Ao banir alguém, fecha todas as denúncias abertas contra ele.</summary>
    Task ResolveAllForUserAsync(Guid reportedUserId, Guid adminId, string resolution, CancellationToken cancellationToken);
}
