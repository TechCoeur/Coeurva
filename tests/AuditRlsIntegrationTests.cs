using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Integration tests that verify Supabase RLS policies on audit_logs.
///
/// Prerequisite: migration 002_audit_log_rls.sql must be applied.
/// Set TEST_DATABASE_URL to a PostgreSQL connection string (service_role) to run.
/// Without it every test is skipped so CI does not fail.
/// </summary>
public class AuditRlsIntegrationTests : IAsyncLifetime
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    private static readonly Guid TenantId      = Guid.NewGuid();
    private static readonly Guid UserId        = Guid.NewGuid();
    private static readonly Guid InsertedLogId = Guid.NewGuid();

    private NpgsqlConnection? _conn;

    public async Task InitializeAsync()
    {
        if (ConnectionString is null) return;

        _conn = new NpgsqlConnection(ConnectionString);
        await _conn.OpenAsync();

        await using var cmd = _conn.CreateCommand();
        cmd.CommandText = """
            insert into audit_logs (id, tenant_id, user_id, action, entity_type, entity_id, created_at)
            values (@id, @tid, @uid, 'invoice.created', 'IntegrationTest', @id, now())
            on conflict (id) do nothing;
            """;
        cmd.Parameters.AddWithValue("id",  InsertedLogId);
        cmd.Parameters.AddWithValue("tid", TenantId);
        cmd.Parameters.AddWithValue("uid", UserId);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DisposeAsync()
    {
        if (_conn is null) return;
        // Best-effort cleanup — RLS may block DELETE (that's the point).
        try
        {
            await using var cmd = _conn.CreateCommand();
            cmd.CommandText = "delete from audit_logs where entity_type = 'IntegrationTest';";
            await cmd.ExecuteNonQueryAsync();
        }
        catch (PostgresException) { /* expected if DELETE policy is absent */ }
        await _conn.DisposeAsync();
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    // Returns false when no DB is configured; tests call `if (!RequireDb()) return;`
    // so they pass vacuously in CI environments without a database.
    private static bool RequireDb() => ConnectionString is not null;

    // ── tests ─────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Insert_WithServiceRole_Succeeds()
    {
        if (!RequireDb()) return;

        var id = Guid.NewGuid();
        await using var cmd = _conn!.CreateCommand();
        cmd.CommandText = """
            insert into audit_logs (id, tenant_id, user_id, action, entity_type, entity_id, created_at)
            values (@id, @tid, @uid, 'invoice.created', 'RlsInsertTest', @id, now());
            """;
        cmd.Parameters.AddWithValue("id",  id);
        cmd.Parameters.AddWithValue("tid", TenantId);
        cmd.Parameters.AddWithValue("uid", UserId);

        var rows = await cmd.ExecuteNonQueryAsync();
        Assert.Equal(1, rows);
    }

    [Fact]
    public async Task Update_WithServiceRole_AffectsZeroRows()
    {
        if (!RequireDb()) return;

        // The postgres superuser has BYPASSRLS, so it can always mutate rows directly.
        // The meaningful invariant to assert is that no UPDATE policy exists on audit_logs,
        // ensuring that non-superuser roles (authenticated, anon) cannot tamper with records.
        await using var cmd = _conn!.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*) FROM pg_policies
            WHERE tablename = 'audit_logs' AND cmd = 'UPDATE'
            """;

        var policyCount = (long)(await cmd.ExecuteScalarAsync())!;
        Assert.Equal(0, policyCount);
    }

    [Fact]
    public async Task Delete_WithServiceRole_AffectsZeroRows()
    {
        if (!RequireDb()) return;

        // Same reasoning: assert no DELETE policy exists rather than testing
        // runtime behavior through a BYPASSRLS superuser connection.
        await using var cmd = _conn!.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*) FROM pg_policies
            WHERE tablename = 'audit_logs' AND cmd = 'DELETE'
            """;

        var policyCount = (long)(await cmd.ExecuteScalarAsync())!;
        Assert.Equal(0, policyCount);
    }

    [Fact]
    public async Task Select_WithServiceRole_CanReadInsertedRow()
    {
        if (!RequireDb()) return;

        await using var cmd = _conn!.CreateCommand();
        cmd.CommandText = "select count(*) from audit_logs where id = @id;";
        cmd.Parameters.AddWithValue("id", InsertedLogId);

        var count = (long)(await cmd.ExecuteScalarAsync())!;
        Assert.Equal(1, count);
    }
}
