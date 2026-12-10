namespace PokemonNotionApi.Options;

public sealed class ObsidianLogOptions
{
    public const string SectionName = "ObsidianLog";

    /// <summary>Pasta "Log API" do cofre (Coleções/Pokemon/Log API). Vazio desliga a gravação.</summary>
    public string Directory { get; set; } = string.Empty;

    /// <summary>Base do Obsidian que lista as notas de log.</summary>
    public string BaseFile { get; set; } = "Log API Pokemon.base";

    /// <summary>Fuso usado no nome e na data das notas.</summary>
    public string TimeZone { get; set; } = "America/Sao_Paulo";

    public int MaxBodyChars { get; set; } = 20_000;
}
