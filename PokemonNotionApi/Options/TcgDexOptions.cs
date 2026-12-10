namespace PokemonNotionApi.Options;

public sealed class TcgDexOptions
{
    public const string SectionName = "TcgDex";
    public string BaseUrl { get; set; } = "https://api.tcgdex.net/v2/";

    /// <summary>Idioma preferido dos nomes ("pt"). Coleções sem tradução caem no idioma reserva.</summary>
    public string Language { get; set; } = "pt";
    public string FallbackLanguage { get; set; } = "en";

    /// <summary>Requisições simultâneas ao buscar o detalhe (raridade/tipo) de cada carta.</summary>
    public int DetailConcurrency { get; set; } = 6;
}
