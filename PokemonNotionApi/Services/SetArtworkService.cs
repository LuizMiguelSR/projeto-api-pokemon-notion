using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Services;

/// <summary>
/// Logo e símbolo de reserva para coleções que a TCGdex em português não tem:
/// primeiro a própria TCGdex em inglês, depois a pokemontcg.io (casando nome em inglês, total impresso e data).
/// </summary>
public sealed class SetArtworkService(HttpClient http, IOptions<TcgDexOptions> options, ILogger<SetArtworkService> logger)
{
    /// <summary>Hosts de imagem aceitos como reserva (os mesmos liberados na CSP).</summary>
    public static readonly string[] BackupImageHosts = ["https://images.pokemontcg.io/", "https://images.scrydex.com/"];
    private const string PokemonTcgApi = "https://api.pokemontcg.io/v2/sets";

    public async Task<(string? Logo, string? Symbol)> FindAsync(
        string setId, int printedTotal, DateOnly? releaseDate, CancellationToken cancellationToken)
    {
        string? logo = null, symbol = null;
        string? englishName = null;
        try
        {
            var en = await GetJsonAsync<TcgDexSet>(
                new Uri(new Uri(options.Value.BaseUrl), $"{options.Value.FallbackLanguage}/sets/{Uri.EscapeDataString(setId)}"), cancellationToken);
            englishName = en?.Name;
            logo = TcgDex(en?.Logo);
            symbol = TcgDex(en?.Symbol);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogInformation("TCGdex em inglês sem resposta para {SetId}: {Message}", setId, ex.Message);
        }
        if (logo is not null && symbol is not null) return (logo, symbol);
        if (string.IsNullOrWhiteSpace(englishName)) return (logo, symbol);

        try
        {
            var byName = await SearchAsync($"name:\"{englishName.Replace("\"", "")}\"", cancellationToken);
            var match = byName
                .Where(s => string.Equals(s.Name, englishName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(s => (s.PrintedTotal == printedTotal ? 2 : 0) + (SameDate(s.ReleaseDate, releaseDate) ? 1 : 0))
                .FirstOrDefault();
            // Nome diferente nas duas fontes ("SVP Black Star Promos" × "Scarlet & Violet Black Star Promos"):
            // procura pela data de lançamento e fica com a de mesmo total impresso.
            if (match is null && releaseDate is { } date)
            {
                var sameDay = await SearchAsync($"releaseDate:\"{date:yyyy/MM/dd}\"", cancellationToken);
                var candidates = sameDay.Where(s => s.PrintedTotal == printedTotal).ToList();
                match = candidates.Count == 1 ? candidates[0] : null;
            }
            logo ??= Backup(match?.Images?.Logo);
            symbol ??= Backup(match?.Images?.Symbol);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogInformation("pokemontcg.io sem resposta para {SetId}: {Message}", setId, ex.Message);
        }
        return (logo, symbol);
    }

    private async Task<List<PtcgSet>> SearchAsync(string query, CancellationToken cancellationToken) =>
        (await GetJsonAsync<PtcgSets>(new Uri($"{PokemonTcgApi}?q={Uri.EscapeDataString(query)}&select=id,name,printedTotal,releaseDate,images"), cancellationToken))?.Data ?? [];

    private async Task<T?> GetJsonAsync<T>(Uri url, CancellationToken cancellationToken)
    {
        // A pokemontcg.io às vezes responde 500/502 de passagem: tenta até 5 vezes, esperando cada vez mais.
        for (var attempt = 1; ; attempt++)
        {
            using var response = await http.GetAsync(url, cancellationToken);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return default;
            if ((int)response.StatusCode >= 500 && attempt < 5)
            {
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), cancellationToken);
                continue;
            }
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
        }
    }

    private static bool SameDate(string? ptcgDate, DateOnly? date) =>
        date is { } d && DateOnly.TryParseExact(ptcgDate, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var p) && p == d;

    private static string? TcgDex(string? baseUrl) =>
        baseUrl is not null && baseUrl.StartsWith(TcgDexImportService.ImageHost, StringComparison.Ordinal) ? Valid(baseUrl + ".webp") : null;

    private static string? Backup(string? url) =>
        url is not null && BackupImageHosts.Any(h => url.StartsWith(h, StringComparison.Ordinal)) ? Valid(url) : null;

    private static string? Valid(string url) => url.Length <= 512 && Uri.IsWellFormedUriString(url, UriKind.Absolute) ? url : null;

    private sealed record TcgDexSet(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("logo")] string? Logo,
        [property: JsonPropertyName("symbol")] string? Symbol);
    private sealed record PtcgSets([property: JsonPropertyName("data")] List<PtcgSet>? Data);
    private sealed record PtcgSet(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("printedTotal")] int? PrintedTotal,
        [property: JsonPropertyName("releaseDate")] string? ReleaseDate,
        [property: JsonPropertyName("images")] PtcgImages? Images);
    private sealed record PtcgImages(
        [property: JsonPropertyName("logo")] string? Logo,
        [property: JsonPropertyName("symbol")] string? Symbol);
}
