using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers.Admin;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;

namespace Coeurva.Api.Tests;

/// <summary>CRVA-101 Error Log + Activity Log — redaction, fingerprinting, append-only API surface, role matrix wiring.</summary>
public class AdminLogsBddTests
{
    // TC-L-1 redaction (AC-L-1)
    [Theory]
    [InlineData("Auth failed for eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NSJ9.c2lnbmF0dXJl here", "eyJhbGci")]
    [InlineData("Header Authorization: Bearer abcdef1234567890ABCDEF", "abcdef1234567890")]
    [InlineData("failed for juan.delacruz@example.com on save", "juan.delacruz")]
    [InlineData("TIN 123-456-789-000 is invalid", "123-456-789")]
    [InlineData("TIN 123456789 is invalid", "123456789")]
    [InlineData("card 4111 1111 1111 1111 declined", "4111")]
    [InlineData("account 001234567890123 not found", "001234567890123")]
    [InlineData("call +639171234567 or 09171234567", "9171234567")]
    [InlineData("connection string password=Sup3rS3cret! failed", "Sup3rS3cret")]
    [InlineData("api_key: sk_live_abcdef", "sk_live")]
    [InlineData("{\"token\":\"abc123def456\"}", "abc123def456")]
    public void Secrets_and_pii_never_survive_redaction(string input, string secret)
    {
        var output = LogRedactor.Redact(input)!;
        Assert.DoesNotContain(secret, output);
        Assert.Contains(LogRedactor.Mask, output);
    }

    [Fact]
    public void Ordinary_diagnostic_text_is_left_readable()
    {
        const string text = "NullReferenceException at InvoicesController.Create line 42 for route /invoices";
        Assert.Equal(text, LogRedactor.Redact(text));
        Assert.Null(LogRedactor.Redact(null));
        Assert.Equal(10, LogRedactor.Redact(new string('a', 50), 10)!.Length);
    }

    // TC-L-2 grouping (AC-L-2)
    [Fact]
    public void Same_error_with_different_ids_and_numbers_shares_a_fingerprint()
    {
        var a = LogRedactor.Fingerprint("SqlException", "/invoices/3f2504e0-4f89-11d3-9a0c-0305e82c3301", "Timeout on invoice 1001");
        var b = LogRedactor.Fingerprint("SqlException", "/invoices/9b2504e0-4f89-11d3-9a0c-0305e82c3999", "Timeout on invoice 2002");
        Assert.Equal(a, b);
        Assert.Equal(16, a.Length);
    }

    [Fact]
    public void Different_type_or_route_gives_a_different_fingerprint()
    {
        var baseFp = LogRedactor.Fingerprint("SqlException", "/invoices", "Timeout");
        Assert.NotEqual(baseFp, LogRedactor.Fingerprint("NullReferenceException", "/invoices", "Timeout"));
        Assert.NotEqual(baseFp, LogRedactor.Fingerprint("SqlException", "/payments", "Timeout"));
    }

    // TC-L-5 append-only (AC-L-5)
    [Fact]
    public void Log_endpoints_expose_no_update_or_delete_verbs()
    {
        var verbs = typeof(AdminLogsController).GetMethods().SelectMany(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), true).Cast<HttpMethodAttribute>())
            .SelectMany(a => a.HttpMethods).Distinct().ToList();
        Assert.DoesNotContain("PUT", verbs);
        Assert.DoesNotContain("PATCH", verbs);
        Assert.DoesNotContain("DELETE", verbs);
        Assert.Contains("GET", verbs);
    }

    [Fact]
    public void Migration_blocks_update_and_delete_outside_the_retention_job()
    {
        var src = File.ReadAllText(Path.Combine(RepoRoot(), "backend/Data/Migrations/20260803090000_AddAdminLogs.cs"));
        Assert.Contains("BEFORE UPDATE OR DELETE ON public.admin_activity_logs", src);
        Assert.Contains("append-only", src);
        Assert.Contains("coeurva.retention", src);
        var job = File.ReadAllText(Path.Combine(RepoRoot(), "backend/Jobs/DatabaseCleanupJob.cs"));
        Assert.Contains("set_config('coeurva.retention', 'on', true)", job);
    }

    // TC-L-4/6 role matrix (AC-L-4, AC-L-6)
    [Fact]
    public void Logs_api_requires_the_admin_policy_which_enforces_mfa()
    {
        Assert.Equal(Policies.AdminOnly, typeof(AdminLogsController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Policy);
    }

    [Fact]
    public void Export_and_stack_traces_are_gated_by_portal_role_in_code()
    {
        var src = File.ReadAllText(Path.Combine(RepoRoot(), "backend/Controllers/Admin/AdminLogsController.cs"));
        Assert.Contains("if (await RoleAsync() != \"admin\") return Forbid();", src);
        Assert.Contains("if (await RoleAsync() == \"admin\")", src);
    }

    // TC-L-3 admin mutations are recorded (AC-L-3)
    [Theory]
    [InlineData(typeof(AdminTenantsController))]
    [InlineData(typeof(AdminPortalUsersController))]
    [InlineData(typeof(AdminAiController))]
    public void Admin_controllers_that_mutate_are_recorded_in_the_activity_log(Type controller) =>
        Assert.Contains(controller.GetCustomAttributes(true), a => a is AdminActivityAttribute);

    [Fact]
    public void Triage_is_itself_recorded()
    {
        Assert.Contains(typeof(AdminLogsController).GetMethod(nameof(AdminLogsController.Triage))!.GetCustomAttributes(true), a => a is AdminActivityAttribute);
    }

    [Theory]
    [InlineData("=HYPERLINK(\"http://evil\")", "\"'=HYPERLINK")]
    [InlineData("+cmd", "'+cmd")]
    [InlineData("@SUM(A1)", "'@SUM")]
    [InlineData("plain", "plain")]
    [InlineData("a,b", "\"a,b\"")]
    public void Csv_export_neutralises_formula_injection(string input, string expectedStart) =>
        Assert.StartsWith(expectedStart, AdminLogsController.Csv(input));

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "backend"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("repo root not found");
    }
}
