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

        // Dapper has no built-in mapping for DateOnly (added in .NET 6, after
        // Dapper's type map was written). Without this, deserializing a Postgres
        // `date` column into a DateOnly-typed record/tuple field throws
        // InvalidCastException — this was silently breaking bank reconciliation
        // matching (ReconciliationService.FindMatchesAsync) in production.
        Dapper.SqlMapper.AddTypeHandler(new DateOnlyTypeHandler());
        Dapper.SqlMapper.AddTypeHandler(new NullableDateOnlyTypeHandler());
    }

    private sealed class DateOnlyTypeHandler : Dapper.SqlMapper.TypeHandler<DateOnly>
    {
        public override void SetValue(IDbDataParameter parameter, DateOnly value) =>
            parameter.Value = value.ToDateTime(TimeOnly.MinValue);

        public override DateOnly Parse(object value) => value switch
        {
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            _ => DateOnly.FromDateTime((DateTime)Convert.ChangeType(value, typeof(DateTime)))
        };
    }

    private sealed class NullableDateOnlyTypeHandler : Dapper.SqlMapper.TypeHandler<DateOnly?>
    {
        public override void SetValue(IDbDataParameter parameter, DateOnly? value) =>
            parameter.Value = value is { } d ? d.ToDateTime(TimeOnly.MinValue) : DBNull.Value;

        public override DateOnly? Parse(object value) => value switch
        {
            null or DBNull => null,
            DateOnly d => d,
            DateTime dt => DateOnly.FromDateTime(dt),
            _ => DateOnly.FromDateTime((DateTime)Convert.ChangeType(value, typeof(DateTime)))
        };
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
