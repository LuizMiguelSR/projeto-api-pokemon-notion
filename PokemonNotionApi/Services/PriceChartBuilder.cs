using System.Globalization;
using PokemonNotionApi.Models;
using PokemonNotionApi.ViewModels;

namespace PokemonNotionApi.Services;

public static class PriceChartBuilder
{
    private const int Width = 720;
    private const int Height = 240;
    private const int Pad = 12;

    public static PriceChart? Build(IReadOnlyList<PricePoint> history)
    {
        if (history.Count < 2) return null;
        var values = history.SelectMany(p => new[] { p.Normal, p.Foil, p.Reverse }).OfType<decimal>().ToList();
        if (values.Count == 0) return null;

        var min = values.Min();
        var max = values.Max();
        if (max == min) { max += 1; min = Math.Max(0, min - 1); }
        var from = history[0].At;
        var to = history[^1].At;
        var span = Math.Max(1, (to - from).TotalSeconds);

        string Points(Func<PricePoint, decimal?> pick) => string.Join(' ', history
            .Where(p => pick(p).HasValue)
            .Select(p =>
            {
                var x = Pad + (Width - 2 * Pad) * (p.At - from).TotalSeconds / span;
                var y = Height - Pad - (double)((pick(p)!.Value - min) / (max - min)) * (Height - 2 * Pad);
                return $"{x.ToString("0.#", CultureInfo.InvariantCulture)},{y.ToString("0.#", CultureInfo.InvariantCulture)}";
            }));

        return new PriceChart(Width, Height, Points(p => p.Normal), Points(p => p.Foil), Points(p => p.Reverse),
            min, max, from, to);
    }
}
