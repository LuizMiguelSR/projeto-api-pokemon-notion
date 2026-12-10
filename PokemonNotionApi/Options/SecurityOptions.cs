namespace PokemonNotionApi.Options;

public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    /// <summary>Chave AES-256 (base64, 32 bytes) usada para criptografar dados pessoais.</summary>
    public string DataKey { get; set; } = string.Empty;

    /// <summary>Chave HMAC (base64, 32 bytes) usada nos índices cegos (busca por e-mail sem guardá-lo em claro).</summary>
    public string IndexKey { get; set; } = string.Empty;
}
