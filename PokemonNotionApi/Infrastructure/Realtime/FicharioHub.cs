using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Infrastructure.Security;

namespace PokemonNotionApi.Infrastructure.Realtime;

/// <summary>
/// Canal em tempo real (WebSocket). O servidor só manda a cada usuário o que é dele (grupo "u:{id}");
/// o navegador só pode avisar que leu uma conversa da qual participa.
/// </summary>
[Authorize(Policy = ServiceCollectionExtensions.MemberPolicy)]
public sealed class FicharioHub(LiveConnections live, IMessageRepository messages, LiveNotifier notifier) : Hub
{
    public const string Path = "/tempo-real";
    public const string AdminsGroup = "admins";
    public static string UserGroup(Guid userId) => $"u:{userId}";

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext();
        // Contra sequestro de WebSocket por outro site: a origem tem que ser o próprio site.
        if (http is not null && http.Request.Headers.Origin is { Count: > 0 } origin &&
            (!Uri.TryCreate(origin.ToString(), UriKind.Absolute, out var o) ||
             !string.Equals(o.Authority, http.Request.Host.Value, StringComparison.OrdinalIgnoreCase)))
        {
            Context.Abort();
            return;
        }
        if (Context.User?.GetUserId() is not { } userId || SessionService.CurrentSessionId(Context.User) is not { } sessionId)
        {
            Context.Abort();
            return;
        }

        live.Add(sessionId, Context);
        await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(userId));
        if (Context.User.IsAdmin()) await Groups.AddToGroupAsync(Context.ConnectionId, AdminsGroup);
        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        if (SessionService.CurrentSessionId(Context.User!) is { } sessionId) live.Remove(sessionId, Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    /// <summary>Quem está com a conversa aberta avisa que leu a mensagem que acabou de chegar.</summary>
    public async Task MarkRead(Guid conversationId)
    {
        var userId = Context.User!.GetUserId()!.Value;
        var other = await messages.MarkReadAsync(conversationId, userId, Context.ConnectionAborted);
        if (other is not null) await notifier.ConversationReadAsync(conversationId, userId, other.Value, CancellationToken.None);
    }
}
