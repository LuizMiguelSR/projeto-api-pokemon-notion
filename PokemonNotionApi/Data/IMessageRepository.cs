using PokemonNotionApi.Models;

namespace PokemonNotionApi.Data;

public interface IMessageRepository
{
    public const int MaxBodyLength = 1000;
    public const int MaxCards = 20;
    public const int MaxPerHour = 30;

    /// <summary>Envia para outra pessoa (cria a conversa se preciso). Conta banida não envia nem recebe.</summary>
    Task<(SendResult Result, Guid? ConversationId, ChatMessage? Message)> SendAsync(
        Guid senderId, Guid recipientId, string body, IReadOnlyCollection<string> cardIds,
        string? contextKind, string? contextSlug, CancellationToken cancellationToken);

    Task<IReadOnlyList<ConversationSummary>> ListConversationsAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Mensagens da conversa (só para quem participa) e marca as recebidas como lidas.</summary>
    Task<(Guid OtherUserId, IReadOnlyList<ChatMessage> Messages)?> OpenAsync(
        Guid conversationId, Guid userId, CancellationToken cancellationToken);

    Task<Guid?> GetOtherParticipantAsync(Guid conversationId, Guid userId, CancellationToken cancellationToken);
    /// <summary>Marca como lidas as mensagens recebidas na conversa. Devolve o outro participante, ou null se não participa.</summary>
    Task<Guid?> MarkReadAsync(Guid conversationId, Guid userId, CancellationToken cancellationToken);

    Task<int> UnreadCountAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Remetente de uma mensagem que <paramref name="recipientId"/> recebeu (para denunciar), ou null.</summary>
    Task<Guid?> GetSenderForRecipientAsync(long messageId, Guid recipientId, CancellationToken cancellationToken);
}
