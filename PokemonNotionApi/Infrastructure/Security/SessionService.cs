using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;
using PokemonNotionApi.Data;
using PokemonNotionApi.Infrastructure.Extensions;
using PokemonNotionApi.Models;

namespace PokemonNotionApi.Infrastructure.Security;

/// <summary>Cria sessões no login, confere a cada requisição e revoga (derrubando o cache na hora).</summary>
public sealed class SessionService(ISessionRepository sessions, IMemoryCache cache, Realtime.LiveConnections live)
{
    public const string SessionClaim = "fichario:sid";
    private static readonly TimeSpan CheckCache = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(5);

    /// <summary>Registra a sessão e devolve o principal do cookie (só id do usuário, id da sessão, nome e papel).</summary>
    public async Task<ClaimsPrincipal> StartAsync(HttpContext http, UserAccount account, CancellationToken cancellationToken)
    {
        var sessionId = await sessions.CreateAsync(account.Id,
            DescribeDevice(http.Request.Headers.UserAgent.ToString()),
            MaskIp(http.Connection.RemoteIpAddress), cancellationToken);
        return new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimsPrincipalExtensions.UserIdClaim, account.Id.ToString()),
            new Claim(SessionClaim, sessionId.ToString()),
            new Claim(ClaimTypes.Name, account.Name),
            new Claim(ClaimTypes.Role, account.Role)
        ], CookieAuthenticationDefaults.AuthenticationScheme, ClaimTypes.Name, ClaimTypes.Role));
    }

    /// <summary>A sessão do cookie ainda vale para este usuário? Atualiza o "último uso" a cada 5 minutos.</summary>
    public async Task<bool> IsValidAsync(Guid userId, Guid sessionId)
    {
        var owner = await cache.GetOrCreateAsync(CacheKey(sessionId), entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CheckCache;
            return sessions.GetActiveOwnerAsync(sessionId, CancellationToken.None);
        });
        if (owner != userId) return false;

        if (!cache.TryGetValue(TouchKey(sessionId), out _))
        {
            cache.Set(TouchKey(sessionId), true, TouchEvery);
            await sessions.TouchAsync(sessionId, CancellationToken.None);
        }
        return true;
    }

    public async Task<bool> RevokeAsync(Guid userId, Guid sessionId, CancellationToken cancellationToken)
    {
        var revoked = await sessions.RevokeAsync(sessionId, userId, cancellationToken);
        cache.Remove(CacheKey(sessionId));
        live.AbortSession(sessionId);
        return revoked;
    }

    public async Task<int> RevokeAllAsync(Guid userId, Guid? except, CancellationToken cancellationToken)
    {
        var ids = await sessions.RevokeAllAsync(userId, except, cancellationToken);
        foreach (var id in ids)
        {
            cache.Remove(CacheKey(id));
            live.AbortSession(id);
        }
        return ids.Count;
    }

    public static Guid? CurrentSessionId(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(SessionClaim), out var id) ? id : null;

    /// <summary>"Chrome no Windows". Só navegador e sistema; nada que identifique a pessoa.</summary>
    public static string DescribeDevice(string userAgent)
    {
        var ua = userAgent ?? "";
        var browser =
            ua.Contains("Edg/") ? "Edge" :
            ua.Contains("OPR/") || ua.Contains("Opera") ? "Opera" :
            ua.Contains("Firefox/") ? "Firefox" :
            ua.Contains("Chrome/") || ua.Contains("CriOS/") ? "Chrome" :
            ua.Contains("Safari/") ? "Safari" :
            ua.Contains("curl/") ? "curl" : "Navegador";
        var os =
            ua.Contains("Android") ? "Android" :
            ua.Contains("iPhone") || ua.Contains("iPad") ? "iOS" :
            ua.Contains("Windows") ? "Windows" :
            ua.Contains("Mac OS X") || ua.Contains("Macintosh") ? "macOS" :
            ua.Contains("CrOS") ? "ChromeOS" :
            ua.Contains("Linux") ? "Linux" : "sistema desconhecido";
        return $"{browser} no {os}";
    }

    /// <summary>Guarda só o começo do IP (IPv4 /24, IPv6 /48): dá para reconhecer a rede sem guardar o endereço.</summary>
    public static string MaskIp(IPAddress? ip)
    {
        if (ip is null) return "desconhecido";
        if (IPAddress.IsLoopback(ip)) return "local";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var bytes = ip.GetAddressBytes();
        return bytes.Length == 4
            ? $"{bytes[0]}.{bytes[1]}.{bytes[2]}.x"
            : $"{bytes[0]:x2}{bytes[1]:x2}:{bytes[2]:x2}{bytes[3]:x2}:{bytes[4]:x2}{bytes[5]:x2}::/48";
    }

    private static string CacheKey(Guid sessionId) => $"session:{sessionId}";
    private static string TouchKey(Guid sessionId) => $"session-touch:{sessionId}";
}
