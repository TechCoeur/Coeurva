using System.Security.Cryptography;
using Coeurva.Api.Services;
using Microsoft.Extensions.Configuration;

namespace Coeurva.Api.Tests;

/// <summary>
/// Covers the three BDD scenarios for the Encryption Utility Service:
///
///   Scenario 1 — Encrypting a sensitive field value
///   Scenario 2 — Decrypting a previously encrypted value
///   Scenario 3 — Missing or invalid key throws a startup exception
/// </summary>
public class EncryptionTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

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

    // ── Scenario 1: Encrypting a sensitive field value ───────────────────────

    [Fact]
    public void Scenario1_Encrypt_ReturnsValidBase64()
    {
        // Given: the EncryptionService is registered in the DI container
        var svc = BuildService();

        // When: a service calls EncryptionService.Encrypt("123-456-789")
        var ciphertext = svc.Encrypt("123-456-789");

        // Then: the returned value is a Base64-encoded ciphertext
        var bytes = Convert.FromBase64String(ciphertext); // throws if not valid Base64
        Assert.NotEmpty(bytes);
    }

    [Fact]
    public void Scenario1_Encrypt_CiphertextDoesNotContainPlaintext()
    {
        // Given: the EncryptionService is registered in the DI container
        var svc = BuildService();

        // When: a service calls EncryptionService.Encrypt("123-456-789")
        var ciphertext = svc.Encrypt("123-456-789");

        // Then: the original value cannot be read from the ciphertext without the key
        Assert.DoesNotContain("123-456-789", ciphertext);
        var raw = Convert.FromBase64String(ciphertext);
        var rawStr = System.Text.Encoding.Latin1.GetString(raw);
        Assert.DoesNotContain("123-456-789", rawStr);
    }

    [Fact]
    public void Scenario1_Encrypt_ProducesUniqueCiphertextEachCall()
    {
        // Given: the EncryptionService is registered in the DI container
        var svc = BuildService();

        // When: the same plaintext is encrypted twice
        var first  = svc.Encrypt("123-456-789");
        var second = svc.Encrypt("123-456-789");

        // Then: a random nonce ensures no two outputs are identical
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Scenario1_Encrypt_TamperedCiphertextIsRejected()
    {
        // Given: a valid ciphertext produced by the service
        var svc = BuildService();
        var ciphertext = svc.Encrypt("123-456-789");

        // When: a byte in the ciphertext is flipped (simulating corruption or tampering)
        var bytes = Convert.FromBase64String(ciphertext);
        bytes[^1] ^= 0xFF;
        var tampered = Convert.ToBase64String(bytes);

        // Then: the GCM authentication tag mismatch is detected and an exception is thrown
        Assert.Throws<AuthenticationTagMismatchException>(() => svc.Decrypt(tampered));
    }

    // ── Scenario 2: Decrypting a previously encrypted value ──────────────────

    [Fact]
    public void Scenario2_Decrypt_RestoresOriginalPlaintext()
    {
        // Given: an encrypted ciphertext stored in the database
        var svc = BuildService();
        var stored = svc.Encrypt("123-456-789");

        // When: EncryptionService.Decrypt(ciphertext) is called
        var plaintext = svc.Decrypt(stored);

        // Then: the returned value matches the original plaintext
        Assert.Equal("123-456-789", plaintext);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Hello, World!")]
    [InlineData("Special chars: @#$%^&*()")]
    [InlineData("Unicode: 你好世界 🌏")]
    public void Scenario2_Decrypt_RoundTripsArbitraryPlaintext(string original)
    {
        // Given: an encrypted ciphertext for various plaintext values
        var svc = BuildService();
        var stored = svc.Encrypt(original);

        // When: EncryptionService.Decrypt(ciphertext) is called
        var plaintext = svc.Decrypt(stored);

        // Then: the returned value matches the original plaintext
        Assert.Equal(original, plaintext);
    }

    // ── Scenario 3: Missing or invalid key throws a startup exception ─────────

    [Fact]
    public void Scenario3_MissingKey_ThrowsDescriptiveStartupException()
    {
        // Given: the encryption key environment variable is missing
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();

        // When: the application starts (EncryptionService is constructed)
        var ex = Assert.Throws<InvalidOperationException>(() => new EncryptionService(config));

        // Then: a startup exception is thrown with a descriptive message before any requests are served
        Assert.Contains("COEURVA_ENCRYPTION_KEY", ex.Message);
    }

    [Fact]
    public void Scenario3_KeyWrongLength_ThrowsDescriptiveStartupException()
    {
        // Given: the key decodes to fewer than 32 bytes (not AES-256 compatible)
        var shortKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));

        // When: the application starts
        var ex = Assert.Throws<InvalidOperationException>(() => BuildService(shortKey));

        // Then: the exception message describes the length requirement
        Assert.Contains("32", ex.Message);
    }

    [Fact]
    public void Scenario3_KeyNotValidBase64_ThrowsDescriptiveStartupException()
    {
        // Given: the key environment variable contains a non-Base64 value
        // When: the application starts
        var ex = Assert.Throws<InvalidOperationException>(() => BuildService("not-valid-base64!!!"));

        // Then: the exception message is descriptive
        Assert.Contains("COEURVA_ENCRYPTION_KEY", ex.Message);
    }
}
