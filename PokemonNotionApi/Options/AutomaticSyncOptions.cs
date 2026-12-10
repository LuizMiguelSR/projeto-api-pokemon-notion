namespace PokemonNotionApi.Options;

public sealed class AutomaticSyncOptions
{
    public const string SectionName = "AutomaticSync";
    public bool Enabled { get; set; } = true;
    /// <summary>Ciclo diário: cada carta é consultada no máximo uma vez a cada 20 h.</summary>
    public double IntervalHours { get; set; } = 24;
    /// <summary>De quanto em quanto tempo procurar cartas recém-adicionadas sem preço (0 desliga).</summary>
    public double NewCardsIntervalMinutes { get; set; } = 5;
}
