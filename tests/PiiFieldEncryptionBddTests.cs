using System.Security.Cryptography;
using System.Text.Json;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Coeurva.Api.Tests;

/// <summary>
/// BDD scenarios for the PII Field Encryption feature.
///
///   Scenario 1 — Storing a tenant's TIN
///   Scenario 2 — Retrieving a tenant's TIN in the API response
///   Scenario 3 — Searching by TIN is unsupported by design
/// </summary>
public class PiiFieldEncryptionBddTests
{
    // ── Test infrastructure ────────────────────────────────────────────────────

    private static readonly Guid FixedTenantId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private sealed class StubTenantContext : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = FixedTenantId, Name = "Acme Corp", Slug = "acme" };
        public Tenant? Tenant => _tenant;
        public Guid? TenantId => _tenant.Id;
        public bool HasTenant => true;
        public void SetTenant(Tenant tenant) { /* no-op for tests */ }
        public Guid? ActiveSubAccountId => null;
        public void SetSubAccountId(Guid? subAccountId) { }
    }

    private static (AppDbContext db, PiiMapper<Tenant> mapper) BuildSut(string dbName)
    {
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["COEURVA_ENCRYPTION_KEY"] = key })
            .Build();

        var encryption = new EncryptionService(config);
        var mapper = new PiiMapper<Tenant>(encryption);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;

        var db = new AppDbContext(options, new StubTenantContext());

        return (db, mapper);
    }

    // ── Scenario 1: Storing a tenant's TIN ───────────────────────────────────

    [Fact]
    public async Task Scenario1_TinColumn_ContainsCiphertext_NotRawTin()
    {
        // Given: a tenant submits their Tax Identification Number during onboarding
        var (db, mapper) = BuildSut(nameof(Scenario1_TinColumn_ContainsCiphertext_NotRawTin));
        var tenant = new Tenant
        {
            Id       = FixedTenantId,
            Name     = "Acme Corp",
            Slug     = "acme",
            Tin      = "123-456-789-000"
        };

        // When: the tenant profile is saved — PiiMapper.EncryptInPlace runs before the Dapper INSERT
        mapper.EncryptInPlace(tenant);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        // Then: the TIN column in the database contains ciphertext, not the raw TIN
        var stored = await db.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == FixedTenantId);
        Assert.NotEqual("123-456-789-000", stored.Tin);
    }

    [Fact]
    public async Task Scenario1_StoredTin_IsValidBase64()
    {
        // Given: a tenant submits their TIN
        var (db, mapper) = BuildSut(nameof(Scenario1_StoredTin_IsValidBase64));
        var tenant = new Tenant { Id = FixedTenantId, Name = "Acme Corp", Slug = "acme", Tin = "123-456-789-000" };

        // When: saved with encryption applied
        mapper.EncryptInPlace(tenant);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        // Then: the stored value decodes as valid Base64 (confirms it is structured ciphertext)
        var stored = await db.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == FixedTenantId);
        var decoded = Convert.FromBase64String(stored.Tin!); // throws if not valid Base64
        Assert.NotEmpty(decoded);
    }

    [Fact]
    public async Task Scenario1_StoredTin_DoesNotContainPlaintextSubstring()
    {
        // Given: a tenant submits their TIN
        var (db, mapper) = BuildSut(nameof(Scenario1_StoredTin_DoesNotContainPlaintextSubstring));
        var tenant = new Tenant { Id = FixedTenantId, Name = "Acme Corp", Slug = "acme", Tin = "123-456-789-000" };

        // When: saved with encryption applied
        mapper.EncryptInPlace(tenant);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        // Then: neither the raw TIN nor any part of it appears in the stored string
        var stored = await db.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == FixedTenantId);
        Assert.DoesNotContain("123-456-789-000", stored.Tin ?? string.Empty);
    }

    [Fact]
    public void Scenario1_NullTin_IsNotEncrypted_ColumnRemainsNull()
    {
        // Given: a tenant that has not yet provided a TIN
        var (_, mapper) = BuildSut(nameof(Scenario1_NullTin_IsNotEncrypted_ColumnRemainsNull));
        var tenant = new Tenant { Name = "Draft Tenant", Slug = "draft" };

        // When: the profile is saved (EncryptInPlace is still called)
        mapper.EncryptInPlace(tenant);

        // Then: null PII fields are untouched — no NullReferenceException, column stays null
        Assert.Null(tenant.Tin);
    }

    // ── Scenario 2: Retrieving a tenant's TIN in the API response ─────────────

    [Fact]
    public async Task Scenario2_TinInApiResponse_IsPlaintext_AfterDecryption()
    {
        // Given: an encrypted TIN exists in the database
        var (db, mapper) = BuildSut(nameof(Scenario2_TinInApiResponse_IsPlaintext_AfterDecryption));
        var tenant = new Tenant { Id = FixedTenantId, Name = "Acme Corp", Slug = "acme", Tin = "123-456-789-000" };
        mapper.EncryptInPlace(tenant);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        // When: an authorized API call requests the tenant profile —
        //       the repository calls DecryptInPlace after SELECT
        var fetched = await db.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == FixedTenantId);
        mapper.DecryptInPlace(fetched);

        // Then: the TIN is decrypted by the API before inclusion in the response
        Assert.Equal("123-456-789-000", fetched.Tin);
    }

    [Fact]
    public async Task Scenario2_ApiResponse_NeverExposes_RawCiphertext()
    {
        // Given: an encrypted TIN stored in the database
        var (db, mapper) = BuildSut(nameof(Scenario2_ApiResponse_NeverExposes_RawCiphertext));
        var tenant = new Tenant { Id = FixedTenantId, Name = "Acme Corp", Slug = "acme", Tin = "123-456-789-000" };
        mapper.EncryptInPlace(tenant);
        var ciphertext = tenant.Tin!; // capture what was stored
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        // When: the repository decrypts before handing off to the controller
        var fetched = await db.Tenants.IgnoreQueryFilters().FirstAsync(t => t.Id == FixedTenantId);
        mapper.DecryptInPlace(fetched);

        // Simulate serialization — the JSON the API sends to the caller
        var json = JsonSerializer.Serialize(new { tin = fetched.Tin });

        // Then: the raw ciphertext is never exposed in any API response
        Assert.DoesNotContain(ciphertext, json);
        // And: the JSON contains the plaintext TIN
        Assert.Contains("123-456-789-000", json);
    }

    [Fact]
    public async Task Scenario2_TwoEncryptedRows_BothDecryptCorrectly()
    {
        // Given: two tenants each with a different TIN
        var (db, mapper) = BuildSut(nameof(Scenario2_TwoEncryptedRows_BothDecryptCorrectly));

        var tenantA = new Tenant { Id = Guid.NewGuid(), Name = "Acme", Slug = "acme", Tin = "111-111-111-000" };
        var tenantB = new Tenant { Id = Guid.NewGuid(), Name = "Beta", Slug = "beta", Tin = "222-222-222-000" };
        mapper.EncryptInPlace(tenantA);
        mapper.EncryptInPlace(tenantB);
        db.Tenants.AddRange(tenantA, tenantB);
        await db.SaveChangesAsync();

        // When: both are fetched and decrypted
        var rows = await db.Tenants.IgnoreQueryFilters().ToListAsync();
        foreach (var row in rows) mapper.DecryptInPlace(row);

        // Then: each row returns its own original plaintext TIN
        Assert.Contains(rows, t => t.Tin == "111-111-111-000");
        Assert.Contains(rows, t => t.Tin == "222-222-222-000");
    }

    // ── Scenario 3: Searching by TIN is unsupported by design ────────────────

    [Fact]
    public async Task Scenario3_TinSearch_FetchesAndDecryptsCandidates_NotSqlWhere()
    {
        // Given: TIN is encrypted and not queryable — the column holds opaque ciphertext
        var (db, mapper) = BuildSut(nameof(Scenario3_TinSearch_FetchesAndDecryptsCandidates_NotSqlWhere));

        var matching    = new Tenant { Id = Guid.NewGuid(), Name = "Target Co", Slug = "target", Tin = "123-456-789-000" };
        var nonMatching = new Tenant { Id = Guid.NewGuid(), Name = "Other Co",  Slug = "other",  Tin = "999-888-777-000" };
        mapper.EncryptInPlace(matching);
        mapper.EncryptInPlace(nonMatching);
        db.Tenants.AddRange(matching, nonMatching);
        await db.SaveChangesAsync();

        // When: an admin searches by TIN — the search fetches candidates and decrypts in memory,
        //       NOT by SQL WHERE on the encrypted column
        var allRows = await db.Tenants.IgnoreQueryFilters().ToListAsync(); // full candidate set
        foreach (var row in allRows) mapper.DecryptInPlace(row);
        var results = allRows.Where(t => t.Tin == "123-456-789-000").ToList();

        // Then: the correct tenant is found via in-memory comparison after decryption
        var found = Assert.Single(results);
        Assert.Equal("Target Co", found.Name);
    }

    [Fact]
    public async Task Scenario3_SqlWhereOnEncryptedColumn_CannotMatchPlaintext()
    {
        // Given: a tenant with an encrypted TIN stored in the database
        var (db, mapper) = BuildSut(nameof(Scenario3_SqlWhereOnEncryptedColumn_CannotMatchPlaintext));

        var tenant = new Tenant { Id = FixedTenantId, Name = "Acme Corp", Slug = "acme", Tin = "123-456-789-000" };
        mapper.EncryptInPlace(tenant);
        db.Tenants.Add(tenant);
        await db.SaveChangesAsync();

        // When: a naive caller attempts to filter by plaintext TIN at the ORM layer
        var directMatch = await db.Tenants
            .IgnoreQueryFilters()
            .Where(t => t.Tin == "123-456-789-000") // SQL WHERE on encrypted column
            .ToListAsync();

        // Then: no rows are returned — the plaintext cannot match stored ciphertext,
        //       confirming this search pattern is ineffective and must never be used
        Assert.Empty(directMatch);
    }

    [Fact]
    public async Task Scenario3_TinSearch_ReturnsNoFalsePositives()
    {
        // Given: multiple tenants with different TINs
        var (db, mapper) = BuildSut(nameof(Scenario3_TinSearch_ReturnsNoFalsePositives));

        var tenants = new[]
        {
            new Tenant { Id = Guid.NewGuid(), Name = "Alpha", Slug = "alpha", Tin = "100-000-000-000" },
            new Tenant { Id = Guid.NewGuid(), Name = "Beta",  Slug = "beta",  Tin = "200-000-000-000" },
            new Tenant { Id = Guid.NewGuid(), Name = "Gamma", Slug = "gamma", Tin = "300-000-000-000" },
        };
        foreach (var t in tenants) mapper.EncryptInPlace(t);
        db.Tenants.AddRange(tenants);
        await db.SaveChangesAsync();

        // When: searching for a specific TIN via in-memory decryption
        var all = await db.Tenants.IgnoreQueryFilters().ToListAsync();
        foreach (var row in all) mapper.DecryptInPlace(row);
        var results = all.Where(t => t.Tin == "200-000-000-000").ToList();

        // Then: exactly one tenant is returned — no false positives
        var found = Assert.Single(results);
        Assert.Equal("Beta", found.Name);
    }
}
