using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace PokemonNotionApi.Infrastructure.Realtime;

/// <summary>
/// Conexões em tempo real abertas, por sessão. Encerrar uma sessão (sair, "encerrar sessões", ban, exclusão)
/// derruba na hora as conexões dela: o WebSocket não depende do cookie depois de aberto.
/// </summary>
public sealed class LiveConnections
{
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, HubCallerContext>> bySession = new();

    public void Add(Guid sessionId, HubCallerContext context) =>
        bySession.GetOrAdd(sessionId, _ => new())[context.ConnectionId] = context;

    public void Remove(Guid sessionId, string connectionId)
    {
        if (!bySession.TryGetValue(sessionId, out var connections)) return;
        connections.TryRemove(connectionId, out _);
        if (connections.IsEmpty) bySession.TryRemove(sessionId, out _);
    }

    public void AbortSession(Guid sessionId)
    {
        if (!bySession.TryRemove(sessionId, out var connections)) return;
        foreach (var context in connections.Values) context.Abort();
    }
}
