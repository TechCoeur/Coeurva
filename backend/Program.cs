using System.Text;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Controllers.Admin;
using Coeurva.Api.Data;
using Coeurva.Api.DTOs.Auth;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Jobs;
using Coeurva.Api.Middleware;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using FluentValidation;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Serilog.Formatting.Compact;

// Bootstrap logger captures startup errors before DI is ready
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

var builder = WebApplication.CreateBuilder(args);

// Serilog: structured JSON in production, human-readable in development
builder.Host.UseSerilog((ctx, services, config) =>
{
    config.ReadFrom.Configuration(ctx.Configuration)
          .ReadFrom.Services(services)
          .Enrich.FromLogContext()
          .Enrich.WithProperty("Application", "Coeurva.Api")
          .Enrich.WithProperty("Environment", ctx.HostingEnvironment.EnvironmentName);

    if (ctx.HostingEnvironment.IsDevelopment())
        config.WriteTo.Console(outputTemplate:
            "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}");
    else
        config.WriteTo.Console(new CompactJsonFormatter());
});

// Sentry: exception tracking (only active when DSN is configured)
var sentryDsn = builder.Configuration["SENTRY_DSN"];
if (!string.IsNullOrWhiteSpace(sentryDsn))
{
    builder.WebHost.UseSentry(options =>
    {
        options.Dsn = sentryDsn;
        options.TracesSampleRate = builder.Configuration.GetValue<double>("Sentry:TracesSampleRate", 0.2);
        options.SendDefaultPii = false;
        options.AttachStacktrace = true;
        options.Environment = builder.Environment.EnvironmentName;
    });
}

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 10 * 1024 * 1024; // 10 MB
});

// FluentValidation — scan this assembly for all AbstractValidator<T> classes
builder.Services.AddValidatorsFromAssemblyContaining<RegisterRequestValidator>();

// Dapper — singleton connection factory (reads CONNECTION_STRING / DATABASE_URL)
builder.Services.AddSingleton<DapperContext>();

// Encryption — AES-256-GCM; throws InvalidOperationException at startup if key is missing/invalid
builder.Services.AddSingleton<IEncryptionService, EncryptionService>();
builder.Services.AddSingleton(typeof(PiiMapper<>));

// Tenant context — scoped so it lives for exactly one request
builder.Services.AddScoped<ITenantContext, TenantContext>();

// Audit service — scoped; needs IHttpContextAccessor for user/IP resolution
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<IAuditService, AuditService>();

// Error logging service — records unhandled exceptions and background job failures.
// Singleton (not scoped): it has no per-request state and is consumed directly by
// singleton BackgroundService/HostedService classes like OverdueInvoiceService.
builder.Services.AddSingleton<IErrorLoggingService, ErrorLoggingService>();
builder.Services.AddSingleton<IBackgroundJobLogService, BackgroundJobLogService>();

// Chain hash service + repositories
builder.Services.AddSingleton<IChainHashService, ChainHashService>();
builder.Services.AddSingleton<ICurrencyService, CurrencyService>();
builder.Services.AddSingleton<IFxGainLossService, FxGainLossService>();

// Exchange rate fetch service — daily pull from ExchangeRate-API, also invoked directly by the manual refresh endpoint
builder.Services.AddHttpClient("ExchangeRateApi");
builder.Services.AddSingleton<ExchangeRateFetchService>();
if (!builder.Configuration.GetValue<bool>("DISABLE_BACKGROUND_JOBS"))
    builder.Services.AddHostedService(sp => sp.GetRequiredService<ExchangeRateFetchService>());
builder.Services.AddScoped<IDashboardRepository, DashboardRepository>();
builder.Services.AddScoped<IInvoiceNumberService, InvoiceNumberService>();
builder.Services.AddScoped<IInvoiceRepository, InvoiceRepository>();
builder.Services.AddScoped<IClientRepository, ClientRepository>();
builder.Services.AddScoped<IRecurringScheduleRepository, RecurringScheduleRepository>();
builder.Services.AddScoped<IReminderRuleRepository, ReminderRuleRepository>();
builder.Services.AddScoped<IJournalEntryRepository, JournalEntryRepository>();
builder.Services.AddScoped<IPaymentRepository, PaymentRepository>();
builder.Services.AddScoped<IChartOfAccountRepository, ChartOfAccountRepository>();
builder.Services.AddScoped<IExpenseRecordRepository, ExpenseRecordRepository>();
builder.Services.AddScoped<ISettingsRepository, SettingsRepository>();
builder.Services.AddScoped<ILedgerService, LedgerService>();
builder.Services.AddScoped<IAutoJournalService, AutoJournalService>();
builder.Services.AddScoped<IPaymentRecorder, PaymentRecorder>();
builder.Services.AddScoped<IPaymentVoider, PaymentVoider>();
builder.Services.AddScoped<IAdminActivityLogger, AdminActivityLogger>();
builder.Services.AddScoped<AdminActivityFilter>();
builder.Services.AddScoped<Coeurva.Api.Services.Bills.IBillService, Coeurva.Api.Services.Bills.BillService>();

// CRVA-98 AI Analysis: fails soft (feature reports "not configured") when ANTHROPIC_API_KEY is absent.
builder.Services.Configure<Coeurva.Api.Services.Ai.AiOptions>(builder.Configuration.GetSection(Coeurva.Api.Services.Ai.AiOptions.Section));
builder.Services.AddSingleton<Coeurva.Api.Services.Ai.IAiModelClient, Coeurva.Api.Services.Ai.AnthropicAiModelClient>();
builder.Services.AddScoped<Coeurva.Api.Services.Ai.IAiDataSource, Coeurva.Api.Services.Ai.AiDataSource>();
builder.Services.AddScoped<Coeurva.Api.Services.Ai.IDashboardRepositoryAdapter, Coeurva.Api.Services.Ai.DashboardRepositoryAdapter>();
builder.Services.AddScoped<Coeurva.Api.Services.Billing.IBillingStore, Coeurva.Api.Services.Billing.BillingStore>();
builder.Services.AddScoped<Coeurva.Api.Services.Ai.AiStateStore>();
builder.Services.AddScoped<Coeurva.Api.Services.Ai.IAiStateStore>(sp => sp.GetRequiredService<Coeurva.Api.Services.Ai.AiStateStore>());
builder.Services.AddScoped<Coeurva.Api.Services.Ai.IFeatureGate>(sp => sp.GetRequiredService<Coeurva.Api.Services.Ai.AiStateStore>());
builder.Services.AddScoped<Coeurva.Api.Services.Ai.AiToolbox>();
builder.Services.AddScoped<Coeurva.Api.Services.Ai.AiAssistant>();
builder.Services.AddScoped<IIdempotencyStore, IdempotencyStore>();
builder.Services.AddScoped<IEmailSendGuard, EmailSendGuard>();
builder.Services.AddScoped<IdempotencyFilter>();
builder.Services.AddHttpClient<Coeurva.Api.Services.Payments.HitPayProvider>();
builder.Services.AddHttpClient<Coeurva.Api.Services.Payments.XenditProvider>();
builder.Services.AddTransient<Coeurva.Api.Services.Payments.IPaymentProvider>(sp => sp.GetRequiredService<Coeurva.Api.Services.Payments.XenditProvider>());
builder.Services.AddTransient<Coeurva.Api.Services.Payments.IPaymentProvider>(sp => sp.GetRequiredService<Coeurva.Api.Services.Payments.HitPayProvider>());
builder.Services.AddScoped<Coeurva.Api.Services.Payments.IPaymentProviderRegistry, Coeurva.Api.Services.Payments.PaymentProviderRegistry>();
builder.Services.AddScoped<Coeurva.Api.Services.Payments.IGatewayCredentialStore, Coeurva.Api.Services.Payments.GatewayCredentialStore>();
builder.Services.AddScoped<Coeurva.Api.Services.Payments.IPaymentConfirmationService, Coeurva.Api.Services.Payments.PaymentConfirmationService>();
builder.Services.AddScoped<IReconciliationService, ReconciliationService>();

// Auth service — uses HttpClient to call Supabase GoTrue
builder.Services.AddHttpClient<IAuthService, AuthService>();

// Controllers that call Supabase admin API need a typed HttpClient
builder.Services.AddHttpClient<JoinController>();
builder.Services.AddHttpClient<TeamController>();
builder.Services.AddHttpClient<AdminTenantsController>();
builder.Services.AddHttpClient<OnboardingActionsController>();
builder.Services.AddHttpClient<Coeurva.Api.Controllers.Admin.AdminPortalUsersController>();

// OAuth tenant service — resolves or creates the tenant for OAuth sign-ins
builder.Services.AddScoped<IOAuthTenantService, OAuthTenantService>();
builder.Services.AddScoped<IChartOfAccountsSeeder, ChartOfAccountsSeeder>();

// Storage service — uses HttpClient to call Supabase Storage
builder.Services.AddHttpClient<IStorageService, StorageService>();

// PDF service — QuestPDF Community license (free for small businesses); fetches logo via HttpClient
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
builder.Services.AddHttpClient<IPdfService, PdfService>();

// Email service — provider selected by EMAIL_PROVIDER env var:
//   "resend"      — Resend REST API via HttpClient (default)
//   "gmail"       — Gmail SMTP with App Password
//   "gmail-oauth2"— Gmail SMTP with Service Account + domain-wide delegation (recommended for Workspace)
var emailProvider = builder.Configuration["EMAIL_PROVIDER"] ?? "resend";
if (emailProvider.Equals("gmail-oauth2", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddHttpClient<IEmailService, GmailOAuth2EmailService>();
else if (emailProvider.Equals("gmail", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IEmailService, GmailSmtpEmailService>();
else
    builder.Services.AddHttpClient<IEmailService, ResendEmailService>();

// Database
var connectionString = builder.Configuration["DATABASE_URL"]
    ?? throw new InvalidOperationException("DATABASE_URL is not configured.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
        npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));

// Health checks — database connectivity + self
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database", tags: ["ready"])
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

// JWT Bearer — validates Supabase-issued tokens (ES256, asymmetric JWKS)
var supabaseUrl = builder.Configuration["SUPABASE_URL"]
    ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");

// Fetch JWKS at startup so we have the signing keys before the first request.
// This avoids silent metadata-discovery failures on Render's network.
using var jwksHttp = new HttpClient();
var jwksJson = await jwksHttp.GetStringAsync(
    $"{supabaseUrl}/auth/v1/.well-known/jwks.json");
var jwks        = new Microsoft.IdentityModel.Tokens.JsonWebKeySet(jwksJson);
var signingKeys = jwks.GetSigningKeys();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Preserve claim names exactly as they appear in the JWT (sub, email, etc.)
        // Without this ASP.NET remaps sub → ClaimTypes.NameIdentifier, breaking TryGetOwnerId.
        options.MapInboundClaims = false;
        // Disable automatic JWKS refresh — we loaded keys at startup.
        // Without this, the handler makes a slow outbound call on every
        // kid-miss, causing 700 ms latency and silent 401s on Render.
        options.ConfigurationManager = null;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys        = signingKeys,
            IssuerSigningKeyResolver = (_, _, kid, _) =>
                signingKeys.Where(k => k.KeyId == kid),
            ValidateIssuer           = true,
            ValidIssuer              = $"{supabaseUrl}/auth/v1",
            ValidateAudience         = true,
            ValidAudience            = "authenticated",
            ValidateLifetime         = true,
            ClockSkew                = TimeSpan.FromSeconds(30),
        };

        options.Events = new JwtBearerEvents
        {
            OnAuthenticationFailed = ctx =>
            {
                var log = ctx.HttpContext.RequestServices.GetRequiredService<ILogger<Program>>();
                // Warning, not Error: expired/invalid tokens are routine client behaviour.
                // Never log the token or Authorization header itself.
                log.LogWarning("JWT authentication failed: {Message}", ctx.Exception.Message);
                return Task.CompletedTask;
            },
            OnForbidden = ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;

                // Admin routes get a distinct error shape so clients can distinguish
                // "not an admin" from a generic tenant permission failure.
                if (ctx.Request.Path.StartsWithSegments("/api/admin"))
                {
                    ctx.Response.ContentType = "application/json";
                    // Distinguish "admin without MFA" so the portal can send the agent to the MFA step.
                    var needsMfa = AdminRequirementHandler.HasAdminFlag(ctx.HttpContext.User)
                                   && !AdminRequirementHandler.HasVerifiedMfa(ctx.HttpContext.User);
                    var adminBody = System.Text.Json.JsonSerializer.Serialize(new
                    {
                        error  = "Forbidden",
                        detail = needsMfa ? "mfa_required" : "Admin access required"
                    });
                    return ctx.Response.WriteAsync(adminBody);
                }

                ctx.Response.ContentType = "application/problem+json";
                var body = System.Text.Json.JsonSerializer.Serialize(new
                {
                    type   = "https://tools.ietf.org/html/rfc7807",
                    title  = "Forbidden",
                    status = 403,
                    detail = "Insufficient permissions"
                });
                return ctx.Response.WriteAsync(body);
            }
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(Policies.OwnerOnly,       p => p.AddRequirements(new RoleRequirement(Role.Owner)));
    options.AddPolicy(Policies.AccountantOrAbove, p => p.AddRequirements(new RoleRequirement(Role.Accountant)));
    options.AddPolicy(Policies.StaffOrAbove,    p => p.AddRequirements(new RoleRequirement(Role.Staff)));
    options.AddPolicy(Policies.ViewerOrAbove,   p => p.AddRequirements(new RoleRequirement(Role.Viewer)));
    options.AddPolicy(Policies.FinanceAccess,   p => p.AddRequirements(new RoleRequirement(Role.Accountant)));
    options.AddPolicy(Policies.ReportsRead,     p => p.AddRequirements(new AnyOfRolesRequirement(Role.Owner, Role.Accountant, Role.Viewer)));
    options.AddPolicy(Policies.AdminOnly,       p => p.AddRequirements(new AdminRequirement()));
});

builder.Services.AddSingleton<IAuthorizationHandler, RoleRequirementHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, AnyOfRolesRequirementHandler>();
builder.Services.AddSingleton<IAuthorizationHandler, AdminRequirementHandler>();

// Integration-test hosts boot the whole app against a shared database. Background workers there only contend for
// Hangfire's distributed locks (38s timeouts per boot) and race the tests, so they can be switched off.
var backgroundJobsEnabled = !builder.Configuration.GetValue<bool>("DISABLE_BACKGROUND_JOBS");

// Hangfire — background jobs backed by the existing Supabase PostgreSQL
if (backgroundJobsEnabled)
{
builder.Services.AddHangfire(config => config
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(options => options.UseNpgsqlConnection(connectionString)));

builder.Services.AddHangfireServer(options =>
{
    options.WorkerCount = 2; // keep footprint small on Render free tier
    options.Queues = ["default"];
});
}

// Job classes resolved via DI
builder.Services.AddScoped<DatabaseCleanupJob>();

// Daily sweep that flips overdue invoices — runs at 01:00 UTC via PeriodicTimer
if (backgroundJobsEnabled)
{
    builder.Services.AddHostedService<OverdueInvoiceService>();
    builder.Services.AddHostedService<RecurringInvoiceService>();
    builder.Services.AddHostedService<PaymentReminderService>();
}

// CORS — allow frontend origins configured via env var
var corsOrigins = builder.Configuration["CORS_ORIGINS"]?.Split(',') ?? [];
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(corsOrigins)
              .AllowAnyHeader()
              .AllowAnyMethod());
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseCors();

// Baseline security headers on every response; admin API responses are never cached
// (they contain cross-tenant data and must not linger in browser or proxy caches).
app.Use(async (ctx, next) =>
{
    ctx.Response.OnStarting(() =>
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        if (ctx.Request.Path.StartsWithSegments("/api/admin"))
            h["Cache-Control"] = "no-store";
        return Task.CompletedTask;
    });
    await next();
});
app.UseSerilogRequestLogging(opts =>
{
    opts.MessageTemplate = "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    // Skip noisy health-check logs
    opts.GetLevel = (ctx, _, _) =>
        ctx.Request.Path.StartsWithSegments("/health")
            ? Serilog.Events.LogEventLevel.Debug
            : Serilog.Events.LogEventLevel.Information;
});

// Liveness — is the process up? (no DB call, Render uses this for health check path)
app.MapHealthChecks("/health", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live"),
    ResponseWriter = async (ctx, report) =>
    {
        ctx.Response.ContentType = "application/json";
        var result = System.Text.Json.JsonSerializer.Serialize(new
        {
            status  = report.Status.ToString().ToLowerInvariant(),
            service = "Coeurva.Api",
            environment = app.Environment.EnvironmentName,
            timestamp   = DateTime.UtcNow
        });
        await ctx.Response.WriteAsync(result);
    }
});

// Readiness — is the process ready to serve traffic? (includes DB connectivity)
app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready"),
    ResponseWriter = async (ctx, report) =>
    {
        ctx.Response.ContentType = "application/json";
        var checks = report.Entries.Select(e => new
        {
            name     = e.Key,
            status   = e.Value.Status.ToString().ToLowerInvariant(),
            duration = e.Value.Duration.TotalMilliseconds,
            error    = e.Value.Exception?.Message
        });
        var result = System.Text.Json.JsonSerializer.Serialize(new
        {
            status  = report.Status.ToString().ToLowerInvariant(),
            checks,
            totalDuration = report.TotalDuration.TotalMilliseconds
        });
        await ctx.Response.WriteAsync(result);
    }
});

// Auth pipeline: authenticate → resolve tenant → add role claim → authorize
// TenantMiddleware and RoleMiddleware must run BEFORE UseAuthorization so that
// the TenantRole claim exists when policy handlers evaluate the request.
app.UseAuthentication();
app.UseMiddleware<TenantMiddleware>();
app.UseMiddleware<RoleMiddleware>();
app.UseMiddleware<AdminActiveGuardMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseAuthorization();

if (backgroundJobsEnabled)
{
    // Hangfire dashboard — basic-auth protected, no tenant/role middleware applies
    app.UseHangfireDashboard("/hangfire", new DashboardOptions
    {
        Authorization = [new HangfireDashboardAuthFilter(app.Configuration)],
        AppPath = null
    });

    // Register recurring jobs
    RecurringJob.AddOrUpdate<DatabaseCleanupJob>(
        "database-cleanup",
        job => job.ExecuteAsync(),
        Cron.Daily(hour: 2)); // runs at 02:00 UTC daily
}

app.MapControllers();

// Auto-apply pending EF Core migrations at startup.
// Runs before Render marks the service healthy, so traffic never hits a stale schema.
// Test hosts (DISABLE_AUTO_MIGRATE) share an already-migrated database; dozens of parallel hosts all migrating
// contend on the migration history table and time out.
if (!app.Configuration.GetValue<bool>("DISABLE_AUTO_MIGRATE"))
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
}

app.Run();

// Expose for WebApplicationFactory in integration tests
public partial class Program { }
