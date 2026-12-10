using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public enum AddToBinderResult { Added, AlreadyThere, NotOwned, BinderNotFound, BinderFull }

public interface ICustomBinderRepository
{
    public const int MaxCardsPerBinder = 900;
    public const int MaxBindersPerUser = 50;

    Task<IReadOnlyList<CustomBinder>> ListAsync(Guid userId, CancellationToken cancellationToken);
    Task<CustomBinder?> GetAsync(Guid binderId, Guid userId, CancellationToken cancellationToken);
    Task<Guid?> CreateAsync(Guid userId, string name, string? description, CancellationToken cancellationToken);
    Task<bool> UpdateAsync(Guid binderId, Guid userId, string name, string? description, CancellationToken cancellationToken);
    Task<bool> DeleteAsync(Guid binderId, Guid userId, CancellationToken cancellationToken);
    Task<CustomBinder?> SetPublicAsync(Guid binderId, Guid userId, bool isPublic, CancellationToken cancellationToken);

    Task<IReadOnlyList<BinderSlot>> GetCardsAsync(Guid binderId, Guid ownerId, CancellationToken cancellationToken);
    Task<AddToBinderResult> AddCardAsync(Guid binderId, Guid userId, string cardId, CancellationToken cancellationToken);
    Task<bool> RemoveCardAsync(Guid binderId, Guid userId, string cardId, CancellationToken cancellationToken);

    /// <summary>Fichário público pelo slug; conta a visualização.</summary>
    Task<CustomBinder?> OpenPublicAsync(string slug, bool countView, CancellationToken cancellationToken);
}
