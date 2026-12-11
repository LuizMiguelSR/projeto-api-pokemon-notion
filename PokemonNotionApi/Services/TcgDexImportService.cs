using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using PokemonNotionApi.Data;
using PokemonNotionApi.Models;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Services;

/// <summary>Importa coleções e cartas da API pública TCGdex (nomes em português quando houver).</summary>
public sealed record TcgDexSet(string Id, string Name, int? Official = null, int? Total = null);
public sealed record TcgDexSearchResult(string Id, string SetId, string Number, string Name, string? ImageUrl, string SetName);

public sealed partial class TcgDexImportService(
    HttpClient http,
    ICatalogRepository catalog,
    IMemoryCache cache,
    IOptions<TcgDexOptions> options,
    SetArtworkService artwork,
    ILogger<TcgDexImportService> logger)
{
    // Uma importação por coleção de cada vez, mesmo com vários usuários adicionando cartas ao mesmo tempo.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> SetLocks = new();

    public const string ImageHost = "https://assets.tcgdex.net/";

    [GeneratedRegex(@"^[a-z0-9][a-z0-9.\-]{0,19}$")]
    public static partial Regex SetIdPattern();

    [GeneratedRegex(@"^(\D*)(\d+)")]
    private static partial Regex NumberPattern();

    // "Mew ex (152/128)", "Mew ex 152/128", "Mew ex #152", "152/128": nome, número e total impresso na carta.
    [GeneratedRegex(@"^(?<name>.*?)(?:^|[\s(#]+)(?<num>[A-Za-z]{0,4}\d{1,4})(?:\s*/\s*(?<total>\d{1,4}))?\)?$")]
    private static partial Regex NumberedQueryPattern();

    /// <summary>Todas as coleções da TCGdex (id e nome no idioma preferido), em cache por 12 horas.</summary>
    public async Task<IReadOnlyList<TcgDexSet>> GetSetsAsync(CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync("tcgdex:sets", async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(12);
            var list = await GetAsync<List<ApiSetBrief>>($"{options.Value.Language}/sets", cancellationToken) ?? [];
            return (IReadOnlyList<TcgDexSet>)list.Select(s => new TcgDexSet(s.Id, s.Name, s.CardCount?.Official, s.CardCount?.Total)).ToList();
        }) ?? [];

    /// <summary>Procura o id da coleção pelo nome (ignora maiúsculas e acentos).</summary>
    public async Task<string?> FindSetIdByNameAsync(string name, CancellationToken cancellationToken)
    {
        var key = Normalize(name);
        return (await GetSetsAsync(cancellationToken)).FirstOrDefault(s => Normalize(s.Name) == key)?.Id;
    }

    /// <summary>
    /// Busca cartas em todas as coleções da TCGdex pelo nome, aceitando também o número da carta
    /// ("Mew ex (152/128)", "Mew ex 152", "152/128"). Sem resultado em português, tenta o idioma reserva.
    /// </summary>
    public async Task<IReadOnlyList<TcgDexSearchResult>> SearchAsync(string query, CancellationToken cancellationToken)
    {
        query = query.Trim();
        if (query.Length is < 2 or > 60) return [];
        var (name, number, total) = ParseQuery(query);
        var sets = (await GetSetsAsync(cancellationToken)).ToDictionary(s => s.Id);
        var found = await SearchOnceAsync(name, number, total, sets, cancellationToken);
        // "Pikachu 25" pode ser o nome de verdade: sem resultado pelo número, tenta o texto todo como nome.
        if (found.Count == 0 && number is not null && query.Length >= 2)
            found = await SearchOnceAsync(query, null, null, sets, cancellationToken);
        return found;
    }

    private async Task<IReadOnlyList<TcgDexSearchResult>> SearchOnceAsync(
        string name, string? number, int? total, Dictionary<string, TcgDexSet> sets, CancellationToken cancellationToken)
    {

        foreach (var language in new[] { options.Value.Language, options.Value.FallbackLanguage }.Distinct())
        {
            var filter = name.Length >= 2 ? $"name={Uri.EscapeDataString(name)}" : $"localId={Uri.EscapeDataString(number!)}";
            var cards = await GetAsync<List<ApiCardBrief>>(
                $"{language}/cards?{filter}&pagination:itemsPerPage={(number is null ? 60 : 250)}", cancellationToken) ?? [];
            var found = cards
                .Select(c => (Card: c, SetId: SetIdOf(c.Id, c.LocalId)))
                .Where(x => x.SetId is not null && SetIdPattern().IsMatch(x.SetId))
                .Where(x => number is null || SameNumber(x.Card.LocalId, number))
                .Where(x => total is null || !sets.TryGetValue(x.SetId!, out var s) || s.Official == total || s.Total == total)
                .Take(60)
                .Select(x => new TcgDexSearchResult(x.Card.Id, x.SetId!, x.Card.LocalId, x.Card.Name,
                    Image(x.Card.Image, "/low.webp"), sets.TryGetValue(x.SetId!, out var s) ? s.Name : x.SetId!))
                .ToList();
            if (found.Count > 0) return found;
        }
        return [];
    }

    /// <summary>Separa nome, número e total ("Mew ex (152/128)" → "Mew ex", "152", 128).</summary>
    internal static (string Name, string? Number, int? Total) ParseQuery(string query)
    {
        var m = NumberedQueryPattern().Match(query.Trim());
        // Sem barra, só trata como número se vier depois de um nome ("Mew ex 152") ou com "#".
        if (!m.Success || (!m.Groups["total"].Success && !query.Contains('#') && m.Groups["name"].Value.Trim().Length < 2))
            return (query.Trim(), null, null);
        int? total = m.Groups["total"].Success ? int.Parse(m.Groups["total"].Value, CultureInfo.InvariantCulture) : null;
        return (m.Groups["name"].Value.Trim().TrimEnd('(', '#', '-').Trim(), m.Groups["num"].Value, total);
    }

    private static bool SameNumber(string localId, string number)
    {
        if (string.Equals(localId, number, StringComparison.OrdinalIgnoreCase)) return true;
        return int.TryParse(localId, NumberStyles.None, CultureInfo.InvariantCulture, out var a)
            && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var b) && a == b;
    }

    /// <summary>Garante que a carta (e a coleção inteira dela) está no catálogo local.</summary>
    public async Task<bool> EnsureCardAsync(string cardId, CancellationToken cancellationToken)
    {
        if (await catalog.GetCardAsync(cardId, cancellationToken) is not null) return true;

        var detail = await GetAsync<ApiCard>($"{options.Value.Language}/cards/{Uri.EscapeDataString(cardId)}", cancellationToken);
        var setId = detail?.Set?.Id;
        if (setId is null || !SetIdPattern().IsMatch(setId)) return false;

        await EnsureSetAsync(setId, cancellationToken);
        return await catalog.GetCardAsync(cardId, cancellationToken) is not null;
    }

    /// <summary>Importa a coleção se ela ainda não estiver no catálogo.</summary>
    public async Task EnsureSetAsync(string setId, CancellationToken cancellationToken)
    {
        var gate = SetLocks.GetOrAdd(setId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (await catalog.GetSetAsync(setId, cancellationToken) is null)
                await ImportSetAsync(setId, null, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<object> ImportSetAsync(string setId, IProgress<JobProgress>? progress, CancellationToken cancellationToken)
    {
        if (!SetIdPattern().IsMatch(setId)) throw new ArgumentException("Código de coleção inválido.", nameof(setId));

        var language = options.Value.Language;
        var set = await GetAsync<ApiSet>($"{language}/sets/{setId}", cancellationToken);
        if (set is null)
        {
            language = options.Value.FallbackLanguage;
            set = await GetAsync<ApiSet>($"{language}/sets/{setId}", cancellationToken)
                ?? throw new InvalidOperationException($"Coleção {setId} não encontrada na TCGdex.");
        }

        var cardSet = new CardSet(
            set.Id, Clip(set.Name, 128), Clip(set.Serie?.Name ?? "", 128),
            DateOnly.TryParseExact(set.ReleaseDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
            set.CardCount?.Official ?? set.Cards.Count, set.CardCount?.Total ?? set.Cards.Count,
            Image(set.Logo, ".webp"), Image(set.Symbol, ".webp"));
        // Sem logo ou símbolo em português: tenta a TCGdex em inglês e a pokemontcg.io.
        if (cardSet.LogoUrl is null || cardSet.SymbolUrl is null)
        {
            var (logo, symbol) = await artwork.FindAsync(cardSet.Id, cardSet.PrintedTotal, cardSet.ReleaseDate, cancellationToken);
            cardSet = cardSet with { LogoUrl = cardSet.LogoUrl ?? logo, SymbolUrl = cardSet.SymbolUrl ?? symbol };
        }
        await catalog.UpsertSetAsync(cardSet, cancellationToken);

        // A listagem da coleção não traz raridade/tipo: busca o detalhe de cada carta, com paralelismo limitado.
        var total = set.Cards.Count;
        var done = 0;
        var cards = new (Card, int)[total];
        await Parallel.ForEachAsync(Enumerable.Range(0, total),
            new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(options.Value.DetailConcurrency, 1, 16), CancellationToken = cancellationToken },
            async (i, ct) =>
            {
                var brief = set.Cards[i];
                ApiCard? detail = null;
                try { detail = await GetAsync<ApiCard>($"{language}/cards/{Uri.EscapeDataString(brief.Id)}", ct); }
                catch (HttpRequestException ex) { logger.LogWarning("Detalhe de {CardId} indisponível: {Message}", brief.Id, ex.Message); }

                cards[i] = (new Card(
                    Clip(brief.Id, 48), set.Id, Clip(brief.LocalId, 16), Clip(brief.Name, 128),
                    detail?.Rarity is { } r ? Clip(r, 64) : null,
                    Clip(detail?.Types?.FirstOrDefault() ?? detail?.Category ?? "", 64),
                    Image(brief.Image, "/low.webp"), Image(brief.Image, "/high.webp"),
                    null, null, null, null), SortOrder(brief.LocalId));

                var count = Interlocked.Increment(ref done);
                if (count % 10 == 0 || count == total)
                    progress?.Report(new JobProgress(count, total, $"{count} de {total} cartas lidas."));
            });

        await catalog.UpsertCardsAsync(cards, cancellationToken);
        logger.LogInformation("Coleção {SetId} importada com {Count} cartas ({Language}).", setId, total, language);
        return new { set = cardSet.Name, setId, language, cards = total };
    }

    /// <summary>GET com até 3 tentativas para 5xx e timeouts.</summary>
    private async Task<T?> GetAsync<T>(string path, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(new Uri(new Uri(options.Value.BaseUrl), path), cancellationToken);
                if (response.StatusCode == HttpStatusCode.NotFound) return default;
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
            }
            catch (Exception ex) when (attempt < 3 && !cancellationToken.IsCancellationRequested &&
                (ex is TaskCanceledException || (ex is HttpRequestException h && (h.StatusCode is null || (int)h.StatusCode >= 500))))
            {
                logger.LogWarning("TCGdex falhou ({Message}); tentativa {Attempt}/3.", ex.Message, attempt);
                await Task.Delay(TimeSpan.FromSeconds(2 * attempt), cancellationToken);
            }
        }
    }

    /// <summary>Só aceita imagens do CDN da TCGdex (o mesmo liberado na CSP).</summary>
    private static string? Image(string? baseUrl, string suffix)
    {
        if (baseUrl is null || !baseUrl.StartsWith(ImageHost, StringComparison.Ordinal)) return null;
        var url = baseUrl + suffix;
        return url.Length <= 512 && Uri.IsWellFormedUriString(url, UriKind.Absolute) ? url : null;
    }

    /// <summary>"006" → 6, "TG05" → 10005: subconjuntos e promos vão para o fim.</summary>
    private static int SortOrder(string number)
    {
        var match = NumberPattern().Match(number);
        if (!match.Success) return 99_999;
        var n = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return match.Groups[1].Value.Length == 0 ? n : 10_000 + n;
    }

    /// <summary>"sv03.5-006" com localId "006" → "sv03.5".</summary>
    private static string? SetIdOf(string cardId, string localId) =>
        cardId.EndsWith("-" + localId, StringComparison.Ordinal) ? cardId[..^(localId.Length + 1)] : null;

    private static string Normalize(string value) =>
        new string(value.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .ToArray()).Trim().ToLowerInvariant();

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];

    private sealed record ApiSerie([property: JsonPropertyName("name")] string? Name);
    private sealed record ApiCount(
        [property: JsonPropertyName("official")] int? Official,
        [property: JsonPropertyName("total")] int? Total);
    private sealed record ApiCardBrief(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("localId")] string LocalId,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("image")] string? Image);
    private sealed record ApiSet(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("releaseDate")] string? ReleaseDate,
        [property: JsonPropertyName("logo")] string? Logo,
        [property: JsonPropertyName("symbol")] string? Symbol,
        [property: JsonPropertyName("serie")] ApiSerie? Serie,
        [property: JsonPropertyName("cardCount")] ApiCount? CardCount,
        [property: JsonPropertyName("cards")] List<ApiCardBrief> Cards);
    private sealed record ApiSetBrief(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("cardCount")] ApiCount? CardCount);
    private sealed record ApiSetRef([property: JsonPropertyName("id")] string? Id);
    private sealed record ApiCard(
        [property: JsonPropertyName("set")] ApiSetRef? Set,
        [property: JsonPropertyName("rarity")] string? Rarity,
        [property: JsonPropertyName("category")] string? Category,
        [property: JsonPropertyName("types")] List<string>? Types);
}
