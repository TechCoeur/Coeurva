using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coeurva.Api.Tests;

/// <summary>
/// Covers the three BDD scenarios for Google OAuth sign-in:
///
///   Scenario 1 — New user signs in with Google and tenant is created
///   Scenario 2 — Existing user signs in with Google (no duplicate tenant)
///   Scenario 3 — Google OAuth failure or cancellation (frontend concern — see notes)
/// </summary>
public class OAuthTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()) // isolated per test
            .Options;

        return new AppDbContext(options, new TenantContext());
    }

    private static OAuthTenantService CreateService(AppDbContext db) =>
        new(db, new NoOpCoaSeeder(), NullLogger<OAuthTenantService>.Instance);

    // ── Scenario 1: New user — tenant is created ──────────────────────────────

    [Fact]
    public async Task Scenario1_NewGoogleUser_TenantIsCreated_AndIsNewIsTrue()
    {
        // Given: no Coeurva account exists for this Google user
        using var db     = CreateDb();
        var service      = CreateService(db);
        var ownerId      = Guid.NewGuid();
        const string displayName = "Juan dela Cruz";

        // When: the frontend calls POST /api/auth/ensure-tenant after OAuth succeeds
        var (isNew, tenantId, _, _) = await service.EnsureTenantAsync(ownerId, displayName, "boon.quitoriano@gmail.com");

        // Then: a new tenant is created linked to the Google account
        Assert.True(isNew);
        Assert.NotEqual(Guid.Empty, tenantId);

        var tenant = await db.Tenants.FindAsync(tenantId);
        Assert.NotNull(tenant);
        Assert.Equal(ownerId,     tenant.OwnerId);
        Assert.Equal(displayName, tenant.Name);
        Assert.True(tenant.IsActive);
        Assert.False(string.IsNullOrWhiteSpace(tenant.Slug));

        // And: the frontend would redirect to /onboarding (isNew == true signals this)
    }

    [Fact]
    public async Task Scenario1_NewGoogleUser_SlugIsUrlSafe()
    {
        // Given: a display name with spaces and special characters
        using var db = CreateDb();
        var (_, tenantId, _, _) = await CreateService(db)
            .EnsureTenantAsync(Guid.NewGuid(), "Ñoño & Co., Ltd.", "boon.quitoriano@gmail.com");

        var tenant = await db.Tenants.FindAsync(tenantId);
        Assert.NotNull(tenant);
        // Slug body is lowercase; the 6-char base64 suffix may contain uppercase
        Assert.Matches(@"^[a-z0-9\-]+-[a-zA-Z0-9]{6}$", tenant.Slug);
    }

    [Fact]
    public async Task Scenario1_NewGoogleUser_SlugContainsUniqueSuffix()
    {
        // Slugs from two tenants with the same name must differ
        using var db      = CreateDb();
        var service       = CreateService(db);
        var (_, idA, _, _) = await service.EnsureTenantAsync(Guid.NewGuid(), "Sunrise Trading", "boon.quitoriano+sunrise-a@gmail.com");
        var (_, idB, _, _) = await service.EnsureTenantAsync(Guid.NewGuid(), "Sunrise Trading", "boon.quitoriano+sunrise-b@gmail.com");

        var tenantA = await db.Tenants.FindAsync(idA);
        var tenantB = await db.Tenants.FindAsync(idB);

        Assert.NotEqual(tenantA!.Slug, tenantB!.Slug);
    }

    // ── Scenario 2: Existing user — no duplicate tenant created ──────────────

    [Fact]
    public async Task Scenario2_ExistingGoogleUser_ReturnsSameTenantId_AndIsNewIsFalse()
    {
        // Given: a tenant already exists linked to this Google email
        using var db     = CreateDb();
        var ownerId      = Guid.NewGuid();
        var existingId   = Guid.NewGuid();

        db.Tenants.Add(new Tenant
        {
            Id      = existingId,
            Name    = "Existing Corp",
            Slug    = "existing-corp-abc123",
            OwnerId = ownerId,
        });
        await db.SaveChangesAsync();

        var service = CreateService(db);

        // When: the user authenticates via Google again
        var (isNew, tenantId, _, _) = await service.EnsureTenantAsync(ownerId, "Existing Corp", "boon.quitoriano@gmail.com");

        // Then: no new tenant is created — the existing ID is returned
        Assert.False(isNew);
        Assert.Equal(existingId, tenantId);

        // And: the frontend would redirect to /dashboard (isNew == false signals this)
    }

    [Fact]
    public async Task Scenario2_CallingEnsureTenant_Twice_DoesNotCreateDuplicateTenant()
    {
        // Given: first sign-in creates the tenant
        using var db  = CreateDb();
        var service   = CreateService(db);
        var ownerId   = Guid.NewGuid();

        var (_, firstId, _, _) = await service.EnsureTenantAsync(ownerId, "Acme Corp", "boon.quitoriano@gmail.com");

        // When: ensure-tenant is called a second time (e.g. re-opening the app)
        var (isNew, secondId, _, _) = await service.EnsureTenantAsync(ownerId, "Acme Corp", "boon.quitoriano@gmail.com");

        // Then: still only one tenant exists for this owner
        Assert.False(isNew);
        Assert.Equal(firstId, secondId);

        var count = await db.Tenants.CountAsync(t => t.OwnerId == ownerId);
        Assert.Equal(1, count);
    }

    // ── Scenario 3: Google OAuth failure or cancellation (frontend) ───────────
    //
    // This scenario is enforced in the React layer:
    //
    //   • supabase.auth.signInWithOAuth() returns { error } when the OAuth flow
    //     fails (network error, Supabase misconfiguration) or the user cancels.
    //   • GoogleSignInButton catches that error and displays the fixed string
    //     "Google sign-in failed. Please try again." (not the raw Supabase message).
    //   • The user remains on the login page — no navigation occurs.
    //
    // The backend is never reached in this scenario (the JWT is never issued),
    // so there is no server-side behaviour to assert here.
    //
    // Frontend component contract (src/components/auth/GoogleSignInButton.tsx):
    //   if (error) setError('Google sign-in failed. Please try again.')
    //
    // The slug-generation edge case (empty name) IS testable here:

    [Fact]
    public async Task Scenario3_EmptyDisplayName_FallsBackToSafeSlug()
    {
        // If Google returns an empty display name, the service must not crash
        // and must produce a valid (non-empty) slug.
        using var db     = CreateDb();
        var (isNew, id, _, _)  = await CreateService(db).EnsureTenantAsync(Guid.NewGuid(), "", "boon.quitoriano@gmail.com");

        Assert.True(isNew);
        var tenant = await db.Tenants.FindAsync(id);
        Assert.NotNull(tenant);
        Assert.False(string.IsNullOrWhiteSpace(tenant.Slug));
    }

    // ── GenerateSlug unit tests ────────────────────────────────────────────────

    [Theory]
    [InlineData("Sunrise Trading Co.",  @"^sunrise-trading-co-[a-zA-Z0-9]{6}$")]
    [InlineData("Ñoño Café",            @"^[a-z0-9\-]+-[a-zA-Z0-9]{6}$")]
    [InlineData("",                     @"^business-[a-zA-Z0-9]{6}$")]
    [InlineData("  --  ",               @"^business-[a-zA-Z0-9]{6}$")]
    public void GenerateSlug_ProducesUrlSafeSlug(string name, string pattern)
    {
        var slug = OAuthTenantService.GenerateSlug(name, Guid.NewGuid());
        Assert.Matches(pattern, slug);
    }

    [Fact]
    public void GenerateSlug_LongName_IsTruncatedTo66Chars()
    {
        // max 60 chars of name + "-" + 6-char suffix = 67 chars max
        var longName = new string('a', 120);
        var slug = OAuthTenantService.GenerateSlug(longName, Guid.NewGuid());
        Assert.True(slug.Length <= 67);
    }
}

/// <summary>No-op seeder used by OAuthTests which run against an in-memory DB.</summary>
file sealed class NoOpCoaSeeder : IChartOfAccountsSeeder
{
    public Task SeedAsync(Guid tenantId, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
