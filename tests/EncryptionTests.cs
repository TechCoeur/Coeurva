using System.Security.Cryptography;
using Coeurva.Api.Services;
using Microsoft.Extensions.Configuration;

namespace Coeurva.Api.Tests;

public class EncryptionTests
{
    private static EncryptionService BuildService(string? keyOverride = null)
    {
        var key = keyOverride ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["COEURVA_ENCRYPTION_KEY"] = key
            })
            .Build();
        return new EncryptionService(config);
    }

    [Fact]
    public void RoundTrip_PlaintextRestored()
    {
        var svc = BuildService();
        const string original = "Hello, Coeurva!";

        var encrypted = svc.Encrypt(original);
        var decrypted = svc.Decrypt(encrypted);

        Assert.Equal(original, decrypted);
    }

    [Fact]
    public void Encrypt_ProducesDifferentOutputEachCall()
    {
        var svc = BuildService();
        const string plaintext = "same input";

        var first = svc.Encrypt(plaintext);
        var second = svc.Encrypt(plaintext);

        // Random nonce means ciphertext differs on every call
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Decrypt_ThrowsOnTamperedCiphertext()
    {
        var svc = BuildService();
        var encrypted = svc.Encrypt("sensitive data");

        var bytes = Convert.FromBase64String(encrypted);
        bytes[^1] ^= 0xFF; // flip last byte
        var tampered = Convert.ToBase64String(bytes);

        Assert.Throws<AuthenticationTagMismatchException>(() => svc.Decrypt(tampered));
    }

    [Fact]
    public void Decrypt_ThrowsOnInvalidBase64()
    {
        var svc = BuildService();
        Assert.Throws<ArgumentException>(() => svc.Decrypt("not-valid-base64!!!"));
    }

    [Fact]
    public void Decrypt_ThrowsOnTruncatedPayload()
    {
        var svc = BuildService();
        // Fewer than nonce (12) + tag (16) = 28 bytes
        var tooShort = Convert.ToBase64String(new byte[10]);
        Assert.Throws<ArgumentException>(() => svc.Decrypt(tooShort));
    }

    [Fact]
    public void Startup_ThrowsWhenKeyMissing()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();

        Assert.Throws<InvalidOperationException>(() => new EncryptionService(config));
    }

    [Fact]
    public void Startup_ThrowsWhenKeyWrongLength()
    {
        // 16 bytes → not 32
        var shortKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        Assert.Throws<InvalidOperationException>(() => BuildService(shortKey));
    }

    [Fact]
    public void Startup_ThrowsWhenKeyNotValidBase64()
    {
        Assert.Throws<InvalidOperationException>(() => BuildService("not-base64!!!"));
    }
}
