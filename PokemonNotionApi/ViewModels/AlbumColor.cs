namespace PokemonNotionApi.ViewModels;

/// <summary>Cor da capa de um álbum, sempre a mesma para o mesmo id (classes .c-* do site.css).</summary>
public static class AlbumColor
{
    private static readonly string[] Palette = ["c-vermelho", "c-azul", "c-verde", "c-roxo", "c-petroleo", "c-sol"];

    // O multiplicador espalha ids parecidos (sv04, sv04.5…), para álbuns vizinhos não saírem da mesma cor.
    public static string For(string id) => Palette[id.Aggregate(0u, (hash, c) => unchecked(hash * 69 + c)) % Palette.Length];
}
