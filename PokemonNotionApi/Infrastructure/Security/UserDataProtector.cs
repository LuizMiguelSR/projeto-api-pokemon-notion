using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using PokemonNotionApi.Options;

namespace PokemonNotionApi.Infrastructure.Security;

/// <summary>
/// Criptografia de dados pessoais em repouso (AES-256-GCM) e índices cegos (HMAC-SHA256).
/// O texto cifrado é amarrado ao usuário e ao campo via dados associados, então um valor
/// copiado para outra linha ou coluna não decifra.
/// </summary>
public sealed class UserDataProtector
{
    private const byte Version = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _dataKey;
    private readonly byte[] _indexKey;

    public UserDataProtector(IOptions<SecurityOptions> options, IHostEnvironment environment, ILogger<UserDataProtector> logger)
    {
        var value = options.Value;
        if (string.IsNullOrWhiteSpace(value.DataKey) || string.IsNullOrWhiteSpace(value.IndexKey))
        {
            if (!environment.IsDevelopment())
                throw new InvalidOperationException(
                    "Configure Security:DataKey e Security:IndexKey (32 bytes em base64 cada). Gere com: openssl rand -base64 32");

            logger.LogWarning("Security:DataKey/IndexKey ausentes. Usando chaves fixas de desenvolvimento; não use em produção.");
            _dataKey = SHA256.HashData("dev-data-key-fichario"u8);
            _indexKey = SHA256.HashData("dev-index-key-fichario"u8);
            return;
        }

        _dataKey = ParseKey(value.DataKey, nameof(value.DataKey));
        _indexKey = ParseKey(value.IndexKey, nameof(value.IndexKey));
        if (CryptographicOperations.FixedTimeEquals(_dataKey, _indexKey))
            throw new InvalidOperationException("Security:DataKey e Security:IndexKey precisam ser diferentes.");
    }

    public byte[] Encrypt(string plaintext, Guid userId, string field)
    {
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[1 + NonceSize + TagSize + plain.Length];
        output[0] = Version;
        var nonce = output.AsSpan(1, NonceSize);
        var tag = output.AsSpan(1 + NonceSize, TagSize);
        var cipher = output.AsSpan(1 + NonceSize + TagSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_dataKey, TagSize);
        aes.Encrypt(nonce, plain, cipher, tag, Aad(userId, field));
        CryptographicOperations.ZeroMemory(plain);
        return output;
    }

    public string Decrypt(byte[] payload, Guid userId, string field)
    {
        if (payload.Length < 1 + NonceSize + TagSize || payload[0] != Version)
            throw new CryptographicException("Formato de dado criptografado inválido.");

        var plain = new byte[payload.Length - 1 - NonceSize - TagSize];
        using var aes = new AesGcm(_dataKey, TagSize);
        aes.Decrypt(
            payload.AsSpan(1, NonceSize),
            payload.AsSpan(1 + NonceSize + TagSize),
            payload.AsSpan(1 + NonceSize, TagSize),
            plain,
            Aad(userId, field));
        return Encoding.UTF8.GetString(plain);
    }

    /// <summary>Hash determinístico com chave, para buscar sem guardar o valor em claro.</summary>
    public byte[] BlindIndex(string purpose, string value) =>
        HMACSHA256.HashData(_indexKey, Encoding.UTF8.GetBytes($"{purpose}:{value.Trim().ToLowerInvariant()}"));

    private static byte[] Aad(Guid userId, string field) => Encoding.UTF8.GetBytes($"{userId:N}:{field}");

    private static byte[] ParseKey(string base64, string name)
    {
        byte[] key;
        try { key = Convert.FromBase64String(base64); }
        catch (FormatException) { throw new InvalidOperationException($"Security:{name} não é base64 válido."); }
        if (key.Length != 32) throw new InvalidOperationException($"Security:{name} precisa ter 32 bytes.");
        return key;
    }
}
