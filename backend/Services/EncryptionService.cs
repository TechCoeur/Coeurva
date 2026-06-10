using System.Security.Cryptography;
using System.Text;

namespace Coeurva.Api.Services;

public sealed class EncryptionService : IEncryptionService
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly byte[] _key;

    public EncryptionService(IConfiguration configuration)
    {
        var raw = configuration["COEURVA_ENCRYPTION_KEY"]
            ?? throw new InvalidOperationException("COEURVA_ENCRYPTION_KEY is not set.");

        byte[] key;
        try
        {
            key = Convert.FromBase64String(raw);
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("COEURVA_ENCRYPTION_KEY is not valid Base64.");
        }

        if (key.Length != 32)
            throw new InvalidOperationException(
                $"COEURVA_ENCRYPTION_KEY must decode to exactly 32 bytes (got {key.Length}).");

        _key = key;
    }

    public string Encrypt(string plaintext)
    {
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = new byte[NonceSize];
        RandomNumberGenerator.Fill(nonce);

        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag);

        // Layout: nonce (12) + tag (16) + ciphertext
        var result = new byte[NonceSize + TagSize + ciphertext.Length];
        nonce.CopyTo(result, 0);
        tag.CopyTo(result, NonceSize);
        ciphertext.CopyTo(result, NonceSize + TagSize);

        return Convert.ToBase64String(result);
    }

    public string Decrypt(string ciphertext)
    {
        byte[] data;
        try
        {
            data = Convert.FromBase64String(ciphertext);
        }
        catch (FormatException)
        {
            throw new ArgumentException("Ciphertext is not valid Base64.", nameof(ciphertext));
        }

        if (data.Length < NonceSize + TagSize)
            throw new ArgumentException("Ciphertext is too short.", nameof(ciphertext));

        var nonce = data[..NonceSize];
        var tag = data[NonceSize..(NonceSize + TagSize)];
        var encrypted = data[(NonceSize + TagSize)..];
        var plaintext = new byte[encrypted.Length];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, encrypted, tag, plaintext);

        return Encoding.UTF8.GetString(plaintext);
    }
}
