using Microsoft.Extensions.Caching.Memory;
using MySqlConnector;
using PokemonNotionApi.Data;

namespace PokemonNotionApi.Services;

public sealed record SiteTheme(string Id, string Name, string Greeting, string Period);

/// <summary>
/// Temas sazonais. No modo automático o tema sai da data (fuso de São Paulo); o admin pode fixar um tema
/// ou desligar. A escolha fica na tabela site_settings, com cache de 1 minuto.
/// </summary>
public sealed class SeasonalThemeService(Database db, IMemoryCache cache, ILogger<SeasonalThemeService> logger)
{
    public const string Auto = "auto";
    public const string None = "none";
    private const string SettingName = "theme";
    private const string CacheKey = "site-theme-setting";

    public static readonly IReadOnlyList<SiteTheme> All =
    [
        new("natal", "Natal", "Boas festas!", "1 a 26/12"),
        new("ano-novo", "Ano Novo", "Feliz Ano Novo!", "27/12 a 6/1"),
        new("pascoa", "Páscoa", "Feliz Páscoa!", "10 dias antes até 1 dia depois da Páscoa"),
        new("halloween", "Halloween", "Feliz Halloween!", "15/10 a 2/11"),
        new("verao", "Verão", "Bom verão!", "21/12 a 20/3"),
        new("inverno", "Inverno", "Bom inverno!", "21/6 a 22/9"),
    ];

    private static readonly TimeZoneInfo SaoPaulo = FindZone();

    public static SiteTheme? Find(string? id) => All.FirstOrDefault(t => t.Id == id);

    /// <summary>Tema do calendário para o dia (datas comemorativas antes das estações).</summary>
    public static SiteTheme? ForDate(DateOnly day)
    {
        var (m, d) = (day.Month, day.Day);
        var easter = EasterSunday(day.Year);
        if (m == 12 && d <= 26) return Find("natal");
        if ((m == 12 && d >= 27) || (m == 1 && d <= 6)) return Find("ano-novo");
        if (day >= easter.AddDays(-10) && day <= easter.AddDays(1)) return Find("pascoa");
        if ((m == 10 && d >= 15) || (m == 11 && d <= 2)) return Find("halloween");
        if (m is 1 or 2 || (m == 3 && d <= 20)) return Find("verao");
        if ((m == 6 && d >= 21) || m is 7 or 8 || (m == 9 && d <= 22)) return Find("inverno");
        return null;
    }

    public static DateOnly Today() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, SaoPaulo).DateTime);

    /// <summary>Tema a usar agora. <paramref name="preview"/> (só admin) mostra outro tema sem gravar.</summary>
    public async Task<SiteTheme?> GetCurrentAsync(string? preview, CancellationToken cancellationToken)
    {
        if (preview is not null) return preview == None ? null : Find(preview) ?? ForDate(Today());
        var setting = await GetSettingAsync(cancellationToken);
        return setting switch
        {
            None => null,
            Auto => ForDate(Today()),
            _ => Find(setting) ?? ForDate(Today())
        };
    }

    public async Task<string> GetSettingAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(CacheKey, out string? cached) && cached is not null) return cached;
        var value = Auto;
        try
        {
            await using var connection = await db.OpenAsync(cancellationToken);
            await using var command = new MySqlCommand("SELECT value FROM site_settings WHERE name = @name;", connection);
            command.Parameters.AddWithValue("@name", SettingName);
            if (await command.ExecuteScalarAsync(cancellationToken) is string stored) value = stored;
        }
        catch (Exception ex) when (ex is MySqlException or InvalidOperationException)
        {
            // Sem banco, o site continua no automático em vez de cair.
            logger.LogWarning(ex, "Não foi possível ler o tema do site; usando o automático.");
        }
        cache.Set(CacheKey, value, TimeSpan.FromMinutes(1));
        return value;
    }

    public async Task<bool> SetSettingAsync(string value, CancellationToken cancellationToken)
    {
        if (value != Auto && value != None && Find(value) is null) return false;
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var command = new MySqlCommand("""
            INSERT INTO site_settings (name, value, updated_at) VALUES (@name, @value, @now)
            ON DUPLICATE KEY UPDATE value = VALUES(value), updated_at = VALUES(updated_at);
            """, connection);
        command.Parameters.AddWithValue("@name", SettingName);
        command.Parameters.AddWithValue("@value", value);
        command.Parameters.AddWithValue("@now", DateTime.UtcNow);
        await command.ExecuteNonQueryAsync(cancellationToken);
        cache.Remove(CacheKey);
        return true;
    }

    /// <summary>Domingo de Páscoa (algoritmo gregoriano de Meeus/Jones/Butcher).</summary>
    public static DateOnly EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }

    private static TimeZoneInfo FindZone()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("America/Sao_Paulo"); }
        catch (TimeZoneNotFoundException) { return TimeZoneInfo.CreateCustomTimeZone("BRT", TimeSpan.FromHours(-3), "BRT", "BRT"); }
    }
}
