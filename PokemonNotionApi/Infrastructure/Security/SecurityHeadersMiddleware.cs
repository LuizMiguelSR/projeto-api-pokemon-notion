namespace PokemonNotionApi.Infrastructure.Security;

/// <summary>
/// Cabeçalhos de segurança (CSP, anti-clickjacking, etc.) e bloqueio de crawlers de IA.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    private const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "script-src 'self'; " +
        "style-src 'self'; " +
        "img-src 'self' data: https://assets.tcgdex.net https://images.pokemontcg.io https://images.scrydex.com; " +
        "font-src 'self'; " +
        "connect-src 'self'; " +
        "form-action 'self' https://accounts.google.com; " +
        "frame-ancestors 'none'; " +
        "base-uri 'none'; " +
        "object-src 'none'";

    // Crawlers de IA conhecidos (treino e coleta). Recebem 403. O robots.txt também os bloqueia.
    private static readonly string[] AiCrawlers =
    [
        "GPTBot", "ChatGPT-User", "OAI-SearchBot", "ClaudeBot", "Claude-Web", "anthropic-ai", "CCBot",
        "Google-Extended", "PerplexityBot", "Bytespider", "Amazonbot", "Applebot-Extended", "cohere-ai",
        "Diffbot", "FacebookBot", "meta-externalagent", "ImagesiftBot", "Omgilibot", "Timpibot", "YouBot"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        var userAgent = context.Request.Headers.UserAgent.ToString();
        if (AiCrawlers.Any(bot => userAgent.Contains(bot, StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), interest-cohort=()";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";
        headers["X-Robots-Tag"] = "noai, noimageai";
        if (!context.Request.Path.StartsWithSegments("/swagger"))
            headers.ContentSecurityPolicy = ContentSecurityPolicy;

        await next(context);
    }
}

public static class SecurityHeadersExtensions
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.UseMiddleware<SecurityHeadersMiddleware>();
}
