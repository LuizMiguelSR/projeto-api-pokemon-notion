using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PokemonNotionApi.Data;

public static class SlugGenerator
{
    private const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    /// <summary>"Meus Charizards" → "meus-charizards-k3x9q2m7ab". A parte aleatória impede adivinhar links.</summary>
    public static string New(string label)
    {
        var ascii = new string(label.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-')
            .ToArray());
        var prefix = string.Join('-', ascii.Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (prefix.Length > 20) prefix = prefix[..20].TrimEnd('-');

        Span<char> random = stackalloc char[10];
        for (var i = 0; i < random.Length; i++) random[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return prefix.Length == 0 ? new string(random) : $"{prefix}-{new string(random)}";
    }
}
