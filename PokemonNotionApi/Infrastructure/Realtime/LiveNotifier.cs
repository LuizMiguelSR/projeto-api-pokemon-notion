using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Caching.Memory;
using PokemonNotionApi.Data;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Infrastructure.Realtime;

/// <summary>Avisos em tempo real. Falhar aqui nunca derruba a ação: o dado já foi gravado.</summary>
public sealed class LiveNotifier(
    IHubContext<FicharioHub> hub,
    IMessageRepository messages,
    IUserRepository users,
    IMemoryCache cache,
    ILogger<LiveNotifier> logger)
{
    public static string UnreadCacheKey(Guid userId) => $"unread:{userId}";
    public const string OpenReportsCacheKey = "reports:open";

    public async Task MessageSentAsync(Guid conversationId, Guid senderId, Guid recipientId, ChatMessage message,
        CancellationToken cancellationToken)
    {
        await SafeAsync(async () =>
        {
            var senderName = await users.GetPublicNameAsync(senderId, cancellationToken) ?? "Alguém";
            object Payload(bool mine) => new
            {
                conversationId,
                id = message.Id,
                mine,
                senderName,
                body = message.Body,
                createdAt = message.CreatedAt,
                contextPath = message.ContextPath,
                cards = message.Cards.Select(c => new { id = c.Id, name = c.Name, imageUrl = c.ImageUrl })
            };
            await hub.Clients.Group(FicharioHub.UserGroup(recipientId)).SendAsync("message", Payload(false), cancellationToken);
            await hub.Clients.Group(FicharioHub.UserGroup(senderId)).SendAsync("message", Payload(true), cancellationToken);
            await UnreadChangedAsync(recipientId, cancellationToken);
        });
    }

    /// <summary>Quem leu: atualiza o contador dele; quem enviou: mostra "lida".</summary>
    public async Task ConversationReadAsync(Guid conversationId, Guid readerId, Guid otherId, CancellationToken cancellationToken)
    {
        await SafeAsync(async () =>
        {
            await hub.Clients.Group(FicharioHub.UserGroup(otherId)).SendAsync("read", conversationId, cancellationToken);
            await UnreadChangedAsync(readerId, cancellationToken);
        });
    }

    public async Task UnreadChangedAsync(Guid userId, CancellationToken cancellationToken)
    {
        cache.Remove(UnreadCacheKey(userId));
        await SafeAsync(async () =>
        {
            var count = await messages.UnreadCountAsync(userId, cancellationToken);
            await hub.Clients.Group(FicharioHub.UserGroup(userId)).SendAsync("unread", count, cancellationToken);
        });
    }

    public async Task ReportsChangedAsync(IReportRepository reports, CancellationToken cancellationToken)
    {
        cache.Remove(OpenReportsCacheKey);
        await SafeAsync(async () =>
        {
            var open = await reports.OpenCountAsync(cancellationToken);
            await hub.Clients.Group(FicharioHub.AdminsGroup).SendAsync("reports", open, cancellationToken);
        });
    }

    /// <summary>Preço novo de uma carta: avisa quem a tem.</summary>
    public async Task PriceUpdatedAsync(ICatalogRepository catalog, string cardId, string name,
        decimal? normal, decimal? foil, decimal? reverse, CancellationToken cancellationToken)
    {
        await SafeAsync(async () =>
        {
            var owners = await catalog.GetOwnerIdsAsync(cardId, cancellationToken);
            if (owners.Count == 0) return;
            await hub.Clients.Groups(owners.Select(FicharioHub.UserGroup).ToList())
                .SendAsync("price", new { cardId, name, normal, foil, reverse }, cancellationToken);
        });
    }

    private async Task SafeAsync(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Falha ao enviar aviso em tempo real.");
        }
    }
}
