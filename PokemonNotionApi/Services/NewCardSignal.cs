namespace PokemonNotionApi.Services;

/// <summary>
/// Aviso de que alguém acabou de pôr uma carta na coleção: acorda o <see cref="NewCardPriceService"/>
/// para consultar o preço na hora, sem esperar o próximo ciclo de minutos.
/// </summary>
public sealed class NewCardSignal
{
    private readonly SemaphoreSlim gate = new(0, 1);

    public void Poke()
    {
        try { gate.Release(); }
        catch (SemaphoreFullException) { } // já tem um aviso pendente
    }

    /// <returns>true se foi acordado por um aviso; false se o tempo acabou.</returns>
    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => gate.WaitAsync(timeout, cancellationToken);
}
