using System.Security.Cryptography;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Microsoft.Extensions.Configuration;

namespace Coeurva.Api.Tests;

/// <summary>
/// Unit tests for PiiMapper — covers round-trip encrypt/decrypt, confirms raw DB value
/// is not plaintext, and confirms API-side value is plaintext after decryption.
///
///   Scenario 1 — Round-trip: EncryptInPlace then DecryptInPlace restores original values
///   Scenario 2 — Raw DB value is not plaintext (ciphertext bears no resemblance to the original)
///   Scenario 3 — API response contains plaintext (DecryptInPlace restores what the caller sees)
/// </summary>
public class PiiMapperTests
{
    private static PiiMapper<T> BuildMapper<T>()
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["COEURVA_ENCRYPTION_KEY"] = key })
            .Build();
        var encryption = new EncryptionService(config);
        return new PiiMapper<T>(encryption);
    }

    // ── Scenario 1: Round-trip ────────────────────────────────────────────────

    [Fact]
    public void Scenario1_Contact_RoundTrip_RestoresAllPiiFields()
    {
        // Given: a Contact with known PII values
        var mapper = BuildMapper<Contact>();
        var contact = new Contact
        {
            FirstName = "Juan",
            LastName = "Dela Cruz",
            Phone = "+639171234567",
            GovernmentId = "PSN-1234-5678",
            BankAccountNumber = "BDO-0001-2345-6789"
        };

        // When: encrypted then decrypted
        mapper.EncryptInPlace(contact);
        mapper.DecryptInPlace(contact);

        // Then: all PII values match the originals
        Assert.Equal("+639171234567", contact.Phone);
        Assert.Equal("PSN-1234-5678", contact.GovernmentId);
        Assert.Equal("BDO-0001-2345-6789", contact.BankAccountNumber);
    }

    [Fact]
    public void Scenario1_Tenant_RoundTrip_RestoresTin()
    {
        // Given: a Tenant with a TIN
        var mapper = BuildMapper<Tenant>();
        var tenant = new Tenant { Name = "Acme Corp", Tin = "123-456-789-000" };

        // When: encrypted then decrypted
        mapper.EncryptInPlace(tenant);
        mapper.DecryptInPlace(tenant);

        // Then: TIN is restored
        Assert.Equal("123-456-789-000", tenant.Tin);
    }

    [Fact]
    public void Scenario1_NullPiiFields_AreLeftNull()
    {
        // Given: a Contact with no PII values set
        var mapper = BuildMapper<Contact>();
        var contact = new Contact { FirstName = "Anonymous", LastName = "User" };

        // When: encrypted then decrypted — no exceptions, nulls stay null
        mapper.EncryptInPlace(contact);
        mapper.DecryptInPlace(contact);

        Assert.Null(contact.Phone);
        Assert.Null(contact.GovernmentId);
        Assert.Null(contact.BankAccountNumber);
    }

    // ── Scenario 2: Raw DB value is not plaintext ─────────────────────────────

    [Fact]
    public void Scenario2_AfterEncrypt_PhoneIsNotPlaintext()
    {
        // Given: a Contact with a phone number
        var mapper = BuildMapper<Contact>();
        var contact = new Contact { Phone = "+639171234567" };

        // When: EncryptInPlace is called (simulating what happens before INSERT/UPDATE)
        mapper.EncryptInPlace(contact);

        // Then: the stored value cannot be read as plaintext
        Assert.NotEqual("+639171234567", contact.Phone);
        Assert.DoesNotContain("+639171234567", contact.Phone ?? string.Empty);
    }

    [Fact]
    public void Scenario2_AfterEncrypt_TinIsNotPlaintext()
    {
        var mapper = BuildMapper<Tenant>();
        var tenant = new Tenant { Tin = "123-456-789-000" };

        mapper.EncryptInPlace(tenant);

        Assert.NotEqual("123-456-789-000", tenant.Tin);
        Assert.DoesNotContain("123-456-789-000", tenant.Tin ?? string.Empty);
    }

    [Fact]
    public void Scenario2_AfterEncrypt_GovernmentIdIsNotPlaintext()
    {
        var mapper = BuildMapper<Contact>();
        var contact = new Contact { GovernmentId = "PSN-1234-5678" };

        mapper.EncryptInPlace(contact);

        Assert.NotEqual("PSN-1234-5678", contact.GovernmentId);
        Assert.DoesNotContain("PSN-1234-5678", contact.GovernmentId ?? string.Empty);
    }

    [Fact]
    public void Scenario2_AfterEncrypt_BankAccountNumberIsNotPlaintext()
    {
        var mapper = BuildMapper<Contact>();
        var contact = new Contact { BankAccountNumber = "BDO-0001-2345-6789" };

        mapper.EncryptInPlace(contact);

        Assert.NotEqual("BDO-0001-2345-6789", contact.BankAccountNumber);
        Assert.DoesNotContain("BDO-0001-2345-6789", contact.BankAccountNumber ?? string.Empty);
    }

    // ── Scenario 3: API response contains plaintext ───────────────────────────

    [Fact]
    public void Scenario3_AfterDecrypt_ApiCallerSeesPlaintext()
    {
        // Given: a Contact fetched from the DB (PII fields contain ciphertext)
        var mapper = BuildMapper<Contact>();
        var raw = new Contact { Phone = "+639171234567", GovernmentId = "PSN-1234-5678" };
        mapper.EncryptInPlace(raw); // simulate what's stored in DB

        // When: the repository calls DecryptInPlace after SELECT
        mapper.DecryptInPlace(raw);

        // Then: the caller (API layer) sees plaintext
        Assert.Equal("+639171234567", raw.Phone);
        Assert.Equal("PSN-1234-5678", raw.GovernmentId);
    }

    [Fact]
    public void Scenario3_NonPiiFields_AreNeverModified()
    {
        // Given: a Contact with non-PII and PII fields
        var mapper = BuildMapper<Contact>();
        var contact = new Contact
        {
            FirstName = "Juan",
            LastName = "Dela Cruz",
            Email = "boon.quitoriano@gmail.com",
            Phone = "+639171234567"
        };

        // When: encrypt then decrypt
        mapper.EncryptInPlace(contact);
        mapper.DecryptInPlace(contact);

        // Then: non-PII fields are untouched
        Assert.Equal("Juan", contact.FirstName);
        Assert.Equal("Dela Cruz", contact.LastName);
        Assert.Equal("boon.quitoriano@gmail.com", contact.Email);
    }

    [Fact]
    public void Scenario3_PiiMapper_DoesNotAffectTypesWithNoPiiProperties()
    {
        // Given: a type with no [Pii] attributes
        var mapper = BuildMapper<Branch>();
        var branch = new Branch { Name = "Main Branch", Code = "HQ" };

        // When: encrypt/decrypt are no-ops for non-PII types
        mapper.EncryptInPlace(branch);
        mapper.DecryptInPlace(branch);

        Assert.Equal("Main Branch", branch.Name);
        Assert.Equal("HQ", branch.Code);
    }
}
