namespace PokemonNotionApi.Infrastructure.Extensions;

public static class UrlSafety
{
    /// <summary>Só caminhos locais ("/x"), nunca "//host" ou "/\host": evita open redirect.</summary>
    public static bool IsLocalUrl(string? url) =>
        !string.IsNullOrEmpty(url) && url[0] == '/' &&
        (url.Length == 1 || (url[1] != '/' && url[1] != '\\')) &&
        !url.Contains("://", StringComparison.Ordinal);
}
