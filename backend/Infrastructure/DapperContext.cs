using System.Data;
using Npgsql;

namespace Coeurva.Api.Infrastructure;

/// <summary>
/// Provides raw Npgsql connections for Dapper queries.
/// Reads CONNECTION_STRING from configuration (falls back to DATABASE_URL for local dev).
/// </summary>
public sealed class DapperContext
{
    private readonly string _connectionString;

    // Map PostgreSQL snake_case columns to C# PascalCase properties globally.
    // Without this, Dapper leaves Guid/string properties at their zero values
    // when column names differ by underscores only (e.g. tenant_id → TenantId).
    static DapperContext()
    {
        Dapper.DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public DapperContext(IConfiguration configuration)
    {
        _connectionString =
            configuration["CONNECTION_STRING"]
            ?? configuration["DATABASE_URL"]
            ?? throw new InvalidOperationException(
                "No database connection string found. Set CONNECTION_STRING (or DATABASE_URL for local dev).");
    }

    public IDbConnection CreateConnection() => new NpgsqlConnection(_connectionString);
}
