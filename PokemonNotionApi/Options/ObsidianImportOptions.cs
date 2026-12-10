namespace PokemonNotionApi.Options;

public sealed class ObsidianImportOptions
{
    public const string SectionName = "ObsidianImport";

    /// <summary>Pasta Coleções/Pokemon/Cartas do cofre (só leitura). Vazio esconde a importação no admin.</summary>
    public string CardsDirectory { get; set; } = string.Empty;
}
