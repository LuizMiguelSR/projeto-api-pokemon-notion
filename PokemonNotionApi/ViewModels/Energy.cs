using System.Globalization;
using System.Text;

namespace PokemonNotionApi.ViewModels;

/// <summary>Classe CSS da bolinha de energia a partir do tipo da carta ("Psíquico" → "e-psiquico").</summary>
public static class Energy
{
    private static readonly HashSet<string> Known =
        ["planta", "fogo", "agua", "eletrico", "psiquico", "lutador", "sombrio", "metal", "dragao", "incolor", "energia", "treinador"];

    public static string Class(string? type)
    {
        if (string.IsNullOrWhiteSpace(type)) return "e-incolor";
        var normalized = type.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        var key = sb.ToString();
        return Known.Contains(key) ? "e-" + key : "e-incolor";
    }
}
