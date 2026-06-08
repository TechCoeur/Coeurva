using Coeurva.Api.Data;
using Coeurva.Api.Middleware;
using Coeurva.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Tenant context — scoped so it lives for exactly one request
builder.Services.AddScoped<ITenantContext, TenantContext>();

// Database
var connectionString = builder.Configuration["DATABASE_URL"]
    ?? throw new InvalidOperationException("DATABASE_URL is not configured.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString, npgsql =>
        npgsql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery)));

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

// Health check — exempt from tenant middleware
app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "Coeurva.Api",
    environment = app.Environment.EnvironmentName,
    timestamp = DateTime.UtcNow
}));

app.UseMiddleware<TenantMiddleware>();
app.UseAuthorization();
app.MapControllers();

app.Run();
