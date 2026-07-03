using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;

namespace Coeurva.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenantContext)
    : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<TenantInvite> TenantInvites => Set<TenantInvite>();
    public DbSet<User> Users => Set<User>();
    public DbSet<TenantUser> TenantUsers => Set<TenantUser>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<SubAccount> SubAccounts => Set<SubAccount>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Currency> Currencies => Set<Currency>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<JournalEntryLine> JournalEntryLines => Set<JournalEntryLine>();
    public DbSet<TenantSubscription> TenantSubscriptions => Set<TenantSubscription>();
    public DbSet<TenantPlanHistory> TenantPlanHistories => Set<TenantPlanHistory>();
    public DbSet<TenantBillingTransaction> TenantBillingTransactions => Set<TenantBillingTransaction>();
    public DbSet<BankTransaction> BankTransactions => Set<BankTransaction>();
    public DbSet<OnboardingToken> OnboardingTokens => Set<OnboardingToken>();
    public DbSet<OnboardingTicket> OnboardingTickets => Set<OnboardingTicket>();
    public DbSet<AppError> AppErrors => Set<AppError>();
    public DbSet<BackgroundJobLog> BackgroundJobLogs => Set<BackgroundJobLog>();
    public DbSet<PlatformIncident> PlatformIncidents => Set<PlatformIncident>();
    public DbSet<HealthSnapshot> HealthSnapshots => Set<HealthSnapshot>();
    public DbSet<AdminUser> AdminUsers => Set<AdminUser>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Load all IEntityTypeConfiguration<T> classes from this assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Inline config for legacy entities not yet migrated to configuration classes
        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.ToTable("tenants");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.Name).HasColumnName("name").IsRequired().HasMaxLength(255);
            entity.Property(e => e.Slug).HasColumnName("slug").IsRequired().HasMaxLength(100);
            entity.HasIndex(e => e.Slug).IsUnique();
            entity.Property(e => e.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            entity.Property(e => e.OwnerId).HasColumnName("owner_id");
            entity.Property(e => e.DefaultCurrency).HasColumnName("default_currency").HasMaxLength(10).HasDefaultValue("PHP");
            entity.Property(e => e.BusinessType).HasColumnName("business_type").HasMaxLength(100);
            entity.Property(e => e.Timezone).HasColumnName("timezone").HasMaxLength(100).HasDefaultValue("Asia/Manila");
            entity.Property(e => e.Tin).HasColumnName("tin").HasColumnType("text");
            entity.Property(e => e.Address).HasColumnName("address");
            entity.Property(e => e.Phone).HasColumnName("phone").HasMaxLength(30);
            entity.Property(e => e.ContactEmail).HasColumnName("contact_email").HasMaxLength(254);
            entity.Property(e => e.LogoUrl).HasColumnName("logo_url");
            entity.Property(e => e.OnboardingCompleted).HasColumnName("onboarding_completed").HasDefaultValue(false);
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.Property(e => e.SuspensionReason).HasColumnName("suspension_reason");
            entity.Property(e => e.SuspendedAt).HasColumnName("suspended_at");
            entity.Property(e => e.PlanOverrideTier).HasColumnName("plan_override_tier").HasMaxLength(50);
            entity.Property(e => e.PlanOverrideExpiresAt).HasColumnName("plan_override_expires_at");
            entity.Property(e => e.OnboardedByEmail).HasColumnName("onboarded_by_email").HasMaxLength(254);
            entity.HasMany(e => e.Invites).WithOne(i => i.Tenant).HasForeignKey(i => i.TenantId);
            entity.HasOne(e => e.Subscription).WithOne(s => s.Tenant).HasForeignKey<TenantSubscription>(s => s.TenantId);
            entity.HasMany(e => e.OnboardingTokens).WithOne(t => t.Tenant).HasForeignKey(t => t.TenantId).OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(e => e.OnboardingTickets).WithOne(t => t.Tenant).HasForeignKey(t => t.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TenantSubscription>(entity =>
        {
            entity.ToTable("tenant_subscriptions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.PlanTier).HasColumnName("plan_tier").HasMaxLength(50).HasDefaultValue("free");
            entity.Property(e => e.PayMongoSubscriptionId).HasColumnName("paymongo_subscription_id");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).HasDefaultValue("active");
            entity.Property(e => e.NextBillingDate).HasColumnName("next_billing_date");
            entity.Property(e => e.NextBillingAmountPhp).HasColumnName("next_billing_amount_php").HasColumnType("numeric(12,2)");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        modelBuilder.Entity<TenantPlanHistory>(entity =>
        {
            entity.ToTable("tenant_plan_history");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.PlanTier).HasColumnName("plan_tier").HasMaxLength(50).IsRequired();
            entity.Property(e => e.StartedAt).HasColumnName("started_at");
            entity.Property(e => e.EndedAt).HasColumnName("ended_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(e => e.TenantId);
        });

        modelBuilder.Entity<TenantBillingTransaction>(entity =>
        {
            entity.ToTable("tenant_billing_transactions");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.PayMongoPaymentId).HasColumnName("paymongo_payment_id");
            entity.Property(e => e.AmountPhp).HasColumnName("amount_php").HasColumnType("numeric(12,2)");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).HasDefaultValue("paid");
            entity.Property(e => e.ProcessedAt).HasColumnName("processed_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.HasIndex(e => e.TenantId);
        });

        modelBuilder.Entity<TenantInvite>(entity =>
        {
            entity.ToTable("tenant_invites");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Email).HasColumnName("email").IsRequired().HasMaxLength(255);
            entity.Property(e => e.Role).HasColumnName("role").HasConversion<string>();
            entity.Property(e => e.Token).HasColumnName("token");
            entity.HasIndex(e => e.Token).IsUnique();
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(20).HasDefaultValue("pending");
            entity.Property(e => e.InvitedBy).HasColumnName("invited_by");
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        modelBuilder.Entity<UserRole>(entity =>
        {
            entity.ToTable("user_roles");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.UserId).HasColumnName("user_id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Role).HasColumnName("role").HasConversion<string>();
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.HasIndex(e => new { e.UserId, e.TenantId }).IsUnique();
            entity.HasOne(e => e.Tenant).WithMany().HasForeignKey(e => e.TenantId);
        });

        modelBuilder.Entity<SubAccount>(entity =>
        {
            entity.ToTable("sub_accounts");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Name).HasColumnName("name").IsRequired().HasMaxLength(255);
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsDeleted).HasColumnName("is_deleted").HasDefaultValue(false);
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
            entity.HasOne(e => e.Tenant).WithMany().HasForeignKey(e => e.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<JournalEntryLine>(entity =>
        {
            entity.ToTable("journal_entry_lines");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.JournalEntryId).HasColumnName("journal_entry_id");
            entity.Property(e => e.ChartOfAccountId).HasColumnName("chart_of_account_id");
            entity.Property(e => e.AccountId).HasColumnName("account_id");
            entity.Property(e => e.SubAccountId).HasColumnName("sub_account_id");
            entity.Property(e => e.Debit).HasColumnName("debit").HasColumnType("numeric(18,2)");
            entity.Property(e => e.Credit).HasColumnName("credit").HasColumnType("numeric(18,2)");
            entity.Property(e => e.DebitAmount).HasColumnName("debit_amount");
            entity.Property(e => e.CreditAmount).HasColumnName("credit_amount");
            entity.Property(e => e.Description).HasColumnName("description");
            entity.Property(e => e.IsDeleted).HasColumnName("is_deleted").HasDefaultValue(false);
            entity.Property(e => e.DeletedAt).HasColumnName("deleted_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        modelBuilder.Entity<OnboardingToken>(entity =>
        {
            entity.ToTable("onboarding_tokens");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.Token).HasColumnName("token");
            entity.HasIndex(e => e.Token).IsUnique();
            entity.Property(e => e.Action).HasColumnName("action").HasMaxLength(50).IsRequired();
            entity.Property(e => e.ExpiresAt).HasColumnName("expires_at");
            entity.Property(e => e.UsedAt).HasColumnName("used_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        modelBuilder.Entity<OnboardingTicket>(entity =>
        {
            entity.ToTable("onboarding_tickets");
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Id).HasColumnName("id");
            entity.Property(e => e.TenantId).HasColumnName("tenant_id");
            entity.Property(e => e.AssignedToEmail).HasColumnName("assigned_to_email").HasMaxLength(254).IsRequired();
            entity.Property(e => e.Message).HasColumnName("message");
            entity.Property(e => e.RequestedEmail).HasColumnName("requested_email");
            entity.Property(e => e.Status).HasColumnName("status").HasMaxLength(50).HasDefaultValue("open");
            entity.Property(e => e.ResolvedAt).HasColumnName("resolved_at");
            entity.Property(e => e.CreatedAt).HasColumnName("created_at");
            entity.Property(e => e.UpdatedAt).HasColumnName("updated_at");
        });

        // Global query filters — automatically scope TenantedEntity queries to current tenant
        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            var clr = entityType.ClrType;
            if (typeof(SoftDeletableEntity).IsAssignableFrom(clr))
            {
                typeof(AppDbContext)
                    .GetMethod(nameof(ApplySoftDeleteFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                    .MakeGenericMethod(clr)
                    .Invoke(null, [modelBuilder, tenantContext]);
            }
            else if (typeof(TenantedEntity).IsAssignableFrom(clr))
            {
                typeof(AppDbContext)
                    .GetMethod(nameof(ApplyTenantFilter), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                    .MakeGenericMethod(clr)
                    .Invoke(null, [modelBuilder, tenantContext]);
            }
        }
    }

    private static void ApplyTenantFilter<T>(ModelBuilder modelBuilder, ITenantContext tenantContext)
        where T : TenantedEntity
    {
        modelBuilder.Entity<T>().HasQueryFilter(e => e.TenantId == tenantContext.TenantId);
    }

    private static void ApplySoftDeleteFilter<T>(ModelBuilder modelBuilder, ITenantContext tenantContext)
        where T : SoftDeletableEntity
    {
        modelBuilder.Entity<T>().HasQueryFilter(e => e.TenantId == tenantContext.TenantId && !e.IsDeleted);
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Modified)
                entry.Entity.UpdatedAt = DateTime.UtcNow;
        }

        foreach (var entry in ChangeTracker.Entries<TenantedEntity>())
        {
            if (entry.State == EntityState.Added && entry.Entity.TenantId == Guid.Empty)
            {
                if (tenantContext.TenantId is { } id)
                    entry.Entity.TenantId = id;
            }
        }

        return base.SaveChangesAsync(cancellationToken);
    }
}
