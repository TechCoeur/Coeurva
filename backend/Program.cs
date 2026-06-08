using System.Text;
using Coeurva.Api.Authorization;
using Coeurva.Api.Data;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Jobs;
using Coeurva.Api.Middleware;
using Coeurva.Api.Services;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 10 * 1024 * 1024; // 10 MB
});

// Tenant context — scoped so it lives for exactly one request
builder.Services.AddScoped<ITenantContext, TenantContext>();

// Auth service — uses HttpClient to call Supabase GoTrue
builder.Services.AddHttpClient<IAuthService, AuthService>();

// Storage service — uses HttpClient to call Supabase Storage
builder.Services.AddHttpClient<IStorageService, StorageService>();

// Database
var connectionString = builder.Configuration["DATABASE_URL"]
    ?? throw new InvalidOperationException("DATABASE_URL is not configured.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
        npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));

// JWT Bearer — validates Supabase-issued tokens
var supabaseUrl = builder.Configuration["SUPABASE_URL"]
    ?? throw new InvalidOperationException("SUPABASE_URL is not configured.");
var jwtSecret = builder.Configuration["SUPABASE_JWT_SECRET"]
    ?? throw new InvalidOperationException("SUPABASE_JWT_SECRET is not configured.");

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(jwtSecret)),
            ValidateIssuer = true,
            ValidIssuer = $"{supabaseUrl}/auth/v1",
            ValidateAudience = true,
            ValidAudience = "authenticated",
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(Policies.OwnerOnly,       p => p.AddRequirements(new RoleRequirement(Role.Owner)));
    options.AddPolicy(Policies.AccountantOrAbove, p => p.AddRequirements(new RoleRequirement(Role.Accountant)));
    options.AddPolicy(Policies.StaffOrAbove,    p => p.AddRequirements(new RoleRequirement(Role.Staff)));
    options.AddPolicy(Policies.ViewerOrAbove,   p => p.AddRequirements(new RoleRequirement(Role.Viewer)));
});

builder.Services.AddSingleton<IAuthorizationHandler, RoleRequirementHandler>();

// Hangfire — background jobs backed by the existing Supabase PostgreSQL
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

// Job classes resolved via DI
builder.Services.AddScoped<DatabaseCleanupJob>();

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

// Health check — public, no auth or tenant required
app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "Coeurva.Api",
    environment = app.Environment.EnvironmentName,
    timestamp = DateTime.UtcNow
}));

// Auth runs before tenant so the JWT claim is available if needed later
app.UseAuthentication();
app.UseAuthorization();

app.UseMiddleware<TenantMiddleware>();
app.UseMiddleware<RoleMiddleware>();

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

app.MapControllers();

app.Run();
