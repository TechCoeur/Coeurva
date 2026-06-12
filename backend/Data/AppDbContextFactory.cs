using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Coeurva.Api.Data;

// Used by `dotnet ef` tooling only — never instantiated at runtime.
// Provides a DbContext without requiring DATABASE_URL or a running DI container.
public class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("DATABASE_URL")
            ?? "Host=localhost;Database=coeurva_design_time;Username=postgres";

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AppDbContext(options, new DesignTimeTenantContext());
    }

    // Minimal ITenantContext for design-time: TenantId = null so EF can build
    // the model without a real tenant. Query filters that reference TenantId
    // will compile correctly with null — EF translates them to SQL at runtime.
    private sealed class DesignTimeTenantContext : Services.ITenantContext
    {
        public Entities.Tenant? Tenant => null;
        public Guid? TenantId => null;
        public bool HasTenant => false;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Entities.Tenant tenant) { }
        public void SetSubAccountId(Guid? subAccountId) { }
    }
}
