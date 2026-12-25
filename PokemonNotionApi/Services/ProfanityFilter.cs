using System.Globalization;
using System.Text;

namespace PokemonNotionApi.Services;

/// <summary>
/// Filtro de palavrões e ofensas (português e inglês) para mensagens e textos públicos.
/// Normaliza acentos, maiúsculas, letras repetidas e "leetspeak" (p0rr4, poorrraa) e junta letras
/// separadas por pontos ou espaços (p.o.r.r.a). Compara palavra inteira, para não barrar "computador" ou "disputa".
/// </summary>
public static class ProfanityFilter
{
    // Já na forma normalizada (sem acento, minúsculas, sem letras repetidas seguidas).
    private static readonly HashSet<string> Words = new(StringComparer.Ordinal)
    {
        // português
        "porra", "caralho", "caralhos", "krl", "carai", "buceta", "boceta", "bucetas", "xoxota", "xereca", "xota",
        "puta", "putas", "puto", "putos", "putaria", "puteiro", "merda", "merdas", "foder", "fode", "fodase", "foda",
        "fodido", "fodida", "fdp", "pqp", "vsf", "vtnc", "tnc", "kct", "cacete", "arombado", "arombada", "cuzao",
        "cuzona", "bosta", "vagabunda", "vagabundo", "otario", "otaria", "babaca", "escroto", "escrota", "corno",
        "vadia", "punheta", "punheteiro", "piroca", "viado", "viadinho", "bichona", "sapatao",
        "retardado", "retardada", "mongoloide", "desgracado", "desgracada", "filhodaputa",
        "vaitomarnocu", "vaisefoder", "tomarnocu", "boquete", "siririca",
        "crioulo", "traveco", "estuprador",
        // inglês
        "fuck", "fucking", "fucker", "motherfucker", "shit", "bitch", "bastard", "asshole", "dick", "cunt", "whore",
        "slut", "nigger", "nigga", "faggot", "fag", "retard",
    };

    // Expressões de mais de uma palavra (comparadas com as palavras já normalizadas e coladas).
    private static readonly string[] Phrases = ["filhodaputa", "vaitomarnocu", "vaisefoder", "tomarnocu", "paunocu", "vtnc"];

    public static bool ContainsProfanity(string? text) => FirstMatch(text) is not null;

    /// <summary>A primeira palavra barrada (normalizada), ou null.</summary>
    public static string? FirstMatch(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var tokens = Tokenize(text);

        foreach (var token in tokens)
            if (Words.Contains(token)) return token;

        // Letras soltas em sequência ("p o r r a", "p.o.r.r.a") viram uma palavra só.
        var run = new StringBuilder();
        foreach (var token in tokens.Append(""))
        {
            if (token.Length == 1) { run.Append(token); continue; }
            if (run.Length >= 3 && Words.Contains(Collapse(run.ToString()))) return Collapse(run.ToString());
            run.Clear();
        }

        var joined = string.Concat(tokens);
        return Phrases.FirstOrDefault(joined.Contains);
    }

    private static List<string> Tokenize(string text)
    {
        var normalized = Normalize(text);
        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var c in normalized)
        {
            if (char.IsAsciiLetterLower(c)) current.Append(c);
            else if (current.Length > 0) { tokens.Add(Collapse(current.ToString())); current.Clear(); }
        }
        if (current.Length > 0) tokens.Add(Collapse(current.ToString()));
        return tokens;
    }

    private static string Normalize(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(c switch
            {
                '0' => 'o',
                '1' or '!' or '|' => 'i',
                '3' => 'e',
                '4' or '@' => 'a',
                '5' or '$' => 's',
                '7' => 't',
                '8' => 'b',
                'ç' => 'c',
                _ => c
            });
        }
        return builder.ToString();
    }

    /// <summary>"poorrraaa" → "pora"; a lista também é guardada assim ("porra" → "pora").</summary>
    private static string Collapse(string word)
    {
        var builder = new StringBuilder(word.Length);
        foreach (var c in word)
            if (builder.Length == 0 || builder[^1] != c) builder.Append(c);
        return builder.ToString();
    }

    static ProfanityFilter()
    {
        // Guarda a lista no mesmo formato que os textos comparados.
        var collapsed = Words.Select(Collapse).ToList();
        Words.Clear();
        foreach (var w in collapsed) Words.Add(w);
        for (var i = 0; i < Phrases.Length; i++) Phrases[i] = Collapse(Phrases[i]);
    }
}
