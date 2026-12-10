using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Services;

public interface IOperationLog
{
    /// <summary>Grava uma nota de log para a execução de uma tarefa (sincronização, importação...).</summary>
    Task WriteAsync(string title, bool success, object details, CancellationToken cancellationToken = default);

    /// <summary>Acrescenta um erro à nota diária de erros.</summary>
    Task AppendErrorAsync(string category, string message, Exception? exception, CancellationToken cancellationToken = default);
}

/// <summary>
/// Grava os logs da API como notas no cofre do Obsidian (pasta Log API), no mesmo formato
/// das notas que já existem: frontmatter com base/Status/Data e o JSON no corpo.
/// </summary>
public sealed class ObsidianLogService : IOperationLog
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly ObsidianLogOptions _options;
    private readonly TimeZoneInfo _timeZone;
    private readonly SemaphoreSlim _errorLock = new(1, 1);

    // Sem ILogger aqui: o provider de erros depende deste serviço (evita dependência circular e loop de log).
    public ObsidianLogService(IOptions<ObsidianLogOptions> options)
    {
        _options = options.Value;
        _timeZone = TimeZoneInfo.TryFindSystemTimeZoneById(_options.TimeZone, out var tz) ? tz : TimeZoneInfo.Utc;
    }

    private bool Enabled => !string.IsNullOrWhiteSpace(_options.Directory);

    public async Task WriteAsync(string title, bool success, object details, CancellationToken cancellationToken = default)
    {
        if (!Enabled) return;
        try
        {
            var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _timeZone);
            var body = details as string ?? JsonSerializer.Serialize(details, Json);
            var fileName = $"{SafeName(title)} {now:yyyy-MM-dd HHmmss}.md";
            await WriteAtomicAsync(fileName, Frontmatter(success ? "Sucesso" : "Erro", now) + Truncate(body) + "\n", cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Não foi possível gravar o log no Obsidian ({_options.Directory}): {ex.Message}");
        }
    }

    public async Task AppendErrorAsync(string category, string message, Exception? exception, CancellationToken cancellationToken = default)
    {
        if (!Enabled) return;
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _timeZone);
        var path = Path.Combine(_options.Directory, $"Erros {now:yyyy-MM-dd}.md");
        var entry = new StringBuilder()
            .Append("\n## ").Append(now.ToString("HH:mm:ss")).Append(" · ").Append(category).Append('\n')
            .Append(message).Append('\n');
        if (exception is not null)
            entry.Append("```\n").Append(Truncate(exception.ToString(), 4_000)).Append("\n```\n");

        await _errorLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_options.Directory);
            if (!File.Exists(path))
                await File.WriteAllTextAsync(path, Frontmatter("Erro", now), cancellationToken);
            await File.AppendAllTextAsync(path, entry.ToString(), cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Não registra via ILogger para não entrar em loop com o provider de erros.
            Console.Error.WriteLine($"Falha ao gravar erro no Obsidian: {ex.Message}");
        }
        finally
        {
            _errorLock.Release();
        }
    }

    private string Frontmatter(string status, DateTimeOffset now) =>
        $"""
        ---
        base: "[[{_options.BaseFile}]]"
        Status: {status}
        Data: {now:yyyy-MM-ddTHH:mm:ss}
        ---

        """;

    private async Task WriteAtomicAsync(string fileName, string content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_options.Directory);
        var target = Path.Combine(_options.Directory, fileName);
        var temp = Path.Combine(_options.Directory, $".{Guid.NewGuid():N}.tmp");
        await File.WriteAllTextAsync(temp, content, new UTF8Encoding(false), cancellationToken);
        File.Move(temp, target, overwrite: true);
    }

    private string Truncate(string body, int? max = null)
    {
        var limit = max ?? _options.MaxBodyChars;
        return body.Length <= limit
            ? body
            : body[..limit] + "\n... log truncado; consulte docker logs para detalhes completos.";
    }

    /// <summary>Título vem só do código, mas filtra mesmo assim: nada de "/", ".." ou caracteres inválidos.</summary>
    private static string SafeName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|', '#', '^', '[', ']']).ToHashSet();
        var clean = new string(title.Where(c => !invalid.Contains(c)).ToArray()).Trim(' ', '.');
        return clean.Length == 0 ? "Log" : clean[..Math.Min(clean.Length, 60)];
    }
}

/// <summary>Leva os erros (LogLevel.Error ou acima) da aplicação para a nota diária de erros no Obsidian.</summary>
public sealed class ObsidianErrorLoggerProvider(IOperationLog log) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new ObsidianErrorLogger(categoryName, log);
    public void Dispose() { }

    private sealed class ObsidianErrorLogger(string category, IOperationLog log) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error && !category.StartsWith(typeof(ObsidianLogService).FullName!);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            _ = log.AppendErrorAsync(category, formatter(state, exception), exception);
        }
    }
}
