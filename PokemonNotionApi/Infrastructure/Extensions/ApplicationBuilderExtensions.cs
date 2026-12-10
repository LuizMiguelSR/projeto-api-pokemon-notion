namespace PokemonNotionApi.Infrastructure.Extensions;

public static class ApplicationBuilderExtensions
{
    /// <summary>
    /// TLS pode terminar antes do último proxy: força a origem pública nas rotas do OAuth
    /// (challenge, callback e cookies de correlação).
    /// </summary>
    public static IApplicationBuilder UsePublicOriginForOAuth(this IApplicationBuilder app, string? publicBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(publicBaseUrl)) return app;

        if (!Uri.TryCreate(publicBaseUrl, UriKind.Absolute, out var origin) ||
            (origin.Scheme != Uri.UriSchemeHttps && origin.Scheme != Uri.UriSchemeHttp))
            throw new InvalidOperationException("App:PublicBaseUrl must be an absolute HTTP or HTTPS URL.");

        // Sem ":443"/":80": o Google compara o redirect_uri exatamente com o cadastrado.
        var host = origin.IsDefaultPort ? new HostString(origin.Host) : new HostString(origin.Host, origin.Port);

        return app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/auth") || context.Request.Path == "/signin-google")
            {
                context.Request.Scheme = origin.Scheme;
                context.Request.Host = host;
            }
            await next(context);
        });
    }
}
