using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using PokemonNotionApi.Data;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Services;

public sealed record ObsidianCardNote(
    string File, string? NotionId, string SetName, int Number,
    int Normal, int Foil, int Reverse, string? LigaUrl,
    decimal? PriceNormal, decimal? PriceFoil, decimal? PriceReverse);

/// <summary>
/// Importa as cartas das notas do cofre (Coleções/Pokemon/Cartas, uma nota por carta, herdadas do Notion)
/// para a coleção de um usuário. Pode rodar de novo: as quantidades das notas substituem as do app.
/// </summary>
public sealed partial class ObsidianCardImportService(
    IOptions<ObsidianImportOptions> options,
    TcgDexImportService tcgDex,
    ICatalogRepository catalog,
    BackgroundJobService jobs,
    ILogger<ObsidianCardImportService> logger)
{
    public const string JobName = "import-obsidian";
    private const string LigaPrefix = "https://www.ligapokemon.com.br/";

    [GeneratedRegex(@"\A---\r?\n(.*?)\r?\n---", RegexOptions.Singleline)]
    private static partial Regex Frontmatter();

    [GeneratedRegex(@"^([^\s:#-][^:\r\n]*):[ \t]*(.*?)[ \t]*$", RegexOptions.Multiline)]
    private static partial Regex Property();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.CardsDirectory);

    /// <summary>
    /// Primeiro login do dono (e-mail de admin da configuração) sem nenhuma carta: importa as notas do cofre
    /// em segundo plano. Não faz nada se a pasta não está configurada ou se já há importação rodando.
    /// </summary>
    public async Task StartAutoImportIfEmptyAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (!IsConfigured || jobs.Running(JobName) is not null) return;
        if ((await catalog.GetOwnedCardsAsync(userId, cancellationToken)).Count > 0) return;

        logger.LogInformation("Importando automaticamente as cartas do Obsidian para o administrador {UserId}.", userId);
        jobs.Start(JobName, (services, progress, ct) =>
            services.GetRequiredService<ObsidianCardImportService>().ImportAsync(userId, progress, ct));
    }

    public async Task<object> ImportAsync(Guid userId, IProgress<JobProgress>? progress, CancellationToken cancellationToken)
    {
        var directory = options.Value.CardsDirectory;
        if (!Directory.Exists(directory))
            throw new DirectoryNotFoundException($"Pasta de cartas do Obsidian não encontrada: {directory}");

        var notes = new List<ObsidianCardNote>();
        var skipped = new List<string>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.md", SearchOption.TopDirectoryOnly))
        {
            if (new FileInfo(path).Length > 256 * 1024) { skipped.Add(Path.GetFileName(path)); continue; }
            var note = Parse(Path.GetFileName(path), await File.ReadAllTextAsync(path, cancellationToken));
            if (note is null) skipped.Add(Path.GetFileName(path));
            else notes.Add(note);
        }

        int imported = 0, historyRows = 0, processed = 0;
        var unmatched = new List<string>();
        foreach (var group in notes.GroupBy(n => n.SetName))
        {
            var setId = await tcgDex.FindSetIdByNameAsync(group.Key, cancellationToken);
            if (setId is null)
            {
                unmatched.AddRange(group.Select(n => $"{n.File} (coleção \"{group.Key}\" não encontrada na TCGdex)"));
                processed += group.Count();
                continue;
            }

            progress?.Report(new JobProgress(processed, notes.Count, $"Importando a coleção {group.Key} ({setId})…"));
            await tcgDex.EnsureSetAsync(setId, cancellationToken);
            var byNumber = (await catalog.GetBinderAsync(setId, userId, cancellationToken))
                .GroupBy(s => NumberOf(s.Card.Number))
                .ToDictionary(g => g.Key, g => g.First().Card);

            foreach (var note in group)
            {
                cancellationToken.ThrowIfCancellationRequested();
                processed++;
                if (!byNumber.TryGetValue(note.Number, out var card))
                {
                    unmatched.Add($"{note.File} (nº {note.Number} não existe em {setId})");
                    continue;
                }

                await catalog.SetQuantitiesAsync(userId, card.Id,
                    Math.Clamp(note.Normal, 0, 99), Math.Clamp(note.Foil, 0, 99), Math.Clamp(note.Reverse, 0, 99), cancellationToken);
                await catalog.SeedLigaDataAsync(card.Id, note.LigaUrl, note.PriceNormal, note.PriceFoil, note.PriceReverse, cancellationToken);
                if (note.NotionId is not null)
                    historyRows += await catalog.MigratePriceHistoryAsync(note.NotionId, card.Id, cancellationToken);
                imported++;

                if (processed % 20 == 0)
                    progress?.Report(new JobProgress(processed, notes.Count, $"{processed} de {notes.Count} notas."));
            }
        }

        logger.LogInformation("Obsidian: {Imported} cartas importadas, {Unmatched} sem correspondência, {Skipped} notas ignoradas.",
            imported, unmatched.Count, skipped.Count);
        return new { notes = notes.Count, imported, historyRows, unmatched, skipped };
    }

    /// <summary>Lê o frontmatter de uma nota de carta. Devolve null para notas sem coleção ou número.</summary>
    public static ObsidianCardNote? Parse(string file, string text)
    {
        var match = Frontmatter().Match(text);
        if (!match.Success) return null;

        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in Property().Matches(match.Groups[1].Value))
            props.TryAdd(m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim().Trim('"'));

        var setName = props.GetValueOrDefault("Set");
        if (string.IsNullOrWhiteSpace(setName) ||
            !int.TryParse(props.GetValueOrDefault("Número"), NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            return null;

        int Qty(string key) => int.TryParse(props.GetValueOrDefault(key), NumberStyles.None, CultureInfo.InvariantCulture, out var q) ? q : 0;
        decimal? Price(string key) => decimal.TryParse(props.GetValueOrDefault(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var p) && p >= 0 ? p : null;

        var liga = props.GetValueOrDefault("Liga Pokémon");
        // Só https://www.ligapokemon.com.br/… (o scraper acessa essa URL; nada de outro host).
        if (liga is not null && (liga.Length > 1024 || !liga.StartsWith(LigaPrefix, StringComparison.Ordinal) ||
                                 !Uri.TryCreate(liga, UriKind.Absolute, out var uri) ||
                                 uri.Scheme != Uri.UriSchemeHttps || uri.Host != "www.ligapokemon.com.br"))
            liga = null;

        var notionId = props.GetValueOrDefault("notion-id");
        if (notionId is not null && !Guid.TryParse(notionId, out _)) notionId = null;

        return new ObsidianCardNote(file, notionId, setName, number,
            Qty("Qtde Normal"), Qty("Qtde. Foil"), Qty("Qtde. Reverse Foil"), liga,
            Price("Valor Normal"), Price("Valor Foil"), Price("Valor Reverse Foil"));
    }

    private static int NumberOf(string number) =>
        int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
}
