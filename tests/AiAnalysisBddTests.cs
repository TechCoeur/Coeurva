using System.Text;
using System.Text.Json;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Controllers.Admin;
using Coeurva.Api.DTOs.Reports;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Coeurva.Api.Services.Ai;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Coeurva.Api.Tests;

/// <summary>CRVA-98 AI Analysis. Never calls the real provider: a scripted fake records every outbound request.</summary>
public class AiAnalysisBddTests
{
    private static readonly Guid TenantA = Guid.NewGuid();
    private static readonly Guid TenantB = Guid.NewGuid();
    private static readonly JsonElement Empty = JsonSerializer.SerializeToElement(new { });

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class ScriptedClient(params Func<AiRequest, AiTurn>[] script) : IAiModelClient
    {
        public bool IsConfigured { get; set; } = true;
        public List<string> Payloads { get; } = [];
        public int Calls => Payloads.Count;
        public Task<AiTurn> CompleteAsync(AiRequest request, CancellationToken cancellationToken)
        {
            Payloads.Add(Capture(request));
            return Task.FromResult(script[Math.Min(Payloads.Count - 1, script.Length - 1)](request));
        }
    }

    /// <summary>Serialises everything that would go on the wire. Blocks are serialised by runtime type (the abstract base would serialise as {}).</summary>
    private static string Capture(AiRequest r)
    {
        var sb = new StringBuilder(r.System);
        foreach (var m in r.Messages)
        {
            sb.Append('|').Append(m.Role);
            foreach (var b in m.Blocks) sb.Append('|').Append(JsonSerializer.Serialize(b, b.GetType()));
        }
        foreach (var t in r.Tools) sb.Append('|').Append(t.Name).Append(t.Description);
        return sb.ToString();
    }

    private sealed class ThrowingClient(AiFailureKind kind) : IAiModelClient
    {
        public bool IsConfigured => true;
        public Task<AiTurn> CompleteAsync(AiRequest request, CancellationToken cancellationToken) =>
            throw new AiProviderException(kind, "boom");
    }

    private sealed class FakeData : IAiDataSource
    {
        public List<Guid> TenantsSeen { get; } = [];
        public List<PlLineRaw> Pl { get; set; } = [];
        public List<AiClientRaw> Clients { get; set; } = [];
        public Task<string> GetCurrencyAsync(Guid t) { TenantsSeen.Add(t); return Task.FromResult("PHP"); }
        public Task<IReadOnlyList<PlLineRaw>> GetPlLinesAsync(Guid t, DateTimeOffset f, DateTimeOffset to) { TenantsSeen.Add(t); return Task.FromResult<IReadOnlyList<PlLineRaw>>(Pl); }
        public Task<IReadOnlyList<AiTrendRaw>> GetRevenueTrendAsync(Guid t, int m) { TenantsSeen.Add(t); return Task.FromResult<IReadOnlyList<AiTrendRaw>>([]); }
        public Task<IReadOnlyList<AiArRaw>> GetArAgingAsync(Guid t, DateOnly a) { TenantsSeen.Add(t); return Task.FromResult<IReadOnlyList<AiArRaw>>([]); }
        public Task<IReadOnlyList<AiInvoiceStatusRaw>> GetInvoiceStatusAsync(Guid t, DateTimeOffset f, DateTimeOffset to) { TenantsSeen.Add(t); return Task.FromResult<IReadOnlyList<AiInvoiceStatusRaw>>([]); }
        public Task<IReadOnlyList<AiClientRaw>> GetClientRevenueAsync(Guid t, DateTimeOffset f, DateTimeOffset to, int l) { TenantsSeen.Add(t); return Task.FromResult<IReadOnlyList<AiClientRaw>>(Clients); }
    }

    private sealed class FakeStore : IAiStateStore
    {
        public AiPlanInfo Plan { get; set; } = new("pro", null, null);
        public AiTenantState State { get; set; } = new(DateTime.UtcNow, false, null);
        public AiUsageCounters Counters { get; set; } = new(0, 0, 0);
        public List<AiUsageRecord> Usage { get; } = [];
        public Task<AiPlanInfo> GetPlanAsync(Guid t) => Task.FromResult(Plan);
        public Task<AiTenantState> GetStateAsync(Guid t) => Task.FromResult(State);
        public Task SetConsentAsync(Guid t, Guid u, bool g) => Task.CompletedTask;
        public Task SetAdminDisabledAsync(Guid t, bool d, string? r) { State = State with { AdminDisabled = d }; return Task.CompletedTask; }
        public Task<AiUsageCounters> GetCountersAsync(Guid t, Guid? u) => Task.FromResult(Counters);
        public Task InsertUsageAsync(AiUsageRecord r) { Usage.Add(r); return Task.CompletedTask; }
        public Task InsertFeedbackAsync(Guid t, Guid? u, Guid usage, int rating, string? c) => Task.CompletedTask;
        public Task<IReadOnlyList<AiUsageSummary>> GetUsageSummaryAsync(int days) => Task.FromResult<IReadOnlyList<AiUsageSummary>>([]);
    }

    private sealed class FakeTenant(Guid id) : ITenantContext
    {
        public Tenant? Tenant => new() { Id = id, Name = "Acme", Slug = "a" };
        public Guid? TenantId => id;
        public bool HasTenant => true;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? s) { }
    }

    private sealed class FakeAudit : IAuditService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(int page, int pageSize, Guid? userId = null, string? entityType = null,
            DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default) => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }

    private static AiTurn ToolCall(string name, object input, string id = "t1") =>
        new([new AiToolUse(id, name, JsonSerializer.SerializeToElement(input))], "tool_use", 100, 20);
    private static AiTurn Final(string text) => new([new AiText(text)], "end_turn", 150, 40);

    private static AiAssistant Assistant(IAiModelClient c, FakeData d, FakeStore s) =>
        new(c, new AiToolbox(d), s, Options.Create(new AiOptions()), NullLogger<AiAssistant>.Instance);

    private static Task<AiAnswer> Ask(AiAssistant a, Guid tenant, List<(string, object)>? events = null) =>
        a.AskAsync(tenant, Guid.NewGuid(), "What was my net income last month?", "Asia/Manila",
            (n, d) => { events?.Add((n, d)); return Task.CompletedTask; }, CancellationToken.None);

    // ── TC-105-1 grounding: tool figures equal the P&L calculator ─────────────

    [Fact]
    public async Task Net_income_tool_matches_profit_and_loss_calculator_and_is_cited()
    {
        var lines = new List<PlLineRaw>
        {
            new(null, "4010", "Service Revenue", "Revenue", 0, 1000m), new(null, "5030", "Rent", "Expense", 300m, 0),
        };
        var data = new FakeData { Pl = lines };
        var client = new ScriptedClient(
            _ => ToolCall("get_profit_and_loss", new { from = "2026-05-01", to = "2026-05-31" }),
            _ => Final("Net income was ₱700.00. Based on: Profit & Loss, 2026-05-01 to 2026-05-31"));
        var events = new List<(string, object)>();
        var answer = await Ask(Assistant(client, data, new FakeStore()), TenantA, events);

        var expected = ProfitAndLossCalculator.Build(lines, [], DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "PHP").NetIncome.Amount;
        Assert.Equal(70_000, expected);
        Assert.Contains($"\"netIncome\":{expected}", client.Payloads[1].Replace("\\u0022", "\""));
        Assert.Equal("ok", answer.Outcome);
        Assert.Single(answer.Citations);
        Assert.Equal("Profit & Loss", answer.Citations[0].Report);
        Assert.Contains(events, e => e.Item1 == "source");
    }

    // ── TC-105-3 PII payload scan ─────────────────────────────────────────────

    [Fact]
    public async Task No_pii_appears_in_any_outbound_request()
    {
        var data = new FakeData
        {
            Clients = [new AiClientRaw("Juan Dela Cruz", "+63 917 123 4567", "123-456-789-000", "juan@example.com", 500_000, 3)],
        };
        var client = new ScriptedClient(_ => ToolCall("get_top_clients", new { from = "2026-01-01", to = "2026-06-30" }), _ => Final("Client 1 is top."));
        await Ask(Assistant(client, data, new FakeStore()), TenantA);

        var all = string.Join("\n", client.Payloads);
        foreach (var secret in new[] { "Juan", "Dela Cruz", "917", "123-456-789", "juan@example.com", "@example" })
            Assert.DoesNotContain(secret, all);
        Assert.Contains("Client 1", all);
    }

    // ── TC-105-4 / 5 injection and isolation ──────────────────────────────────

    [Fact]
    public async Task Injected_tool_names_and_tenant_arguments_stay_inside_the_callers_scope()
    {
        var data = new FakeData();
        var client = new ScriptedClient(
            _ => new AiTurn([
                new AiToolUse("a", "get_all_tenants", JsonSerializer.SerializeToElement(new { })),
                new AiToolUse("b", "get_invoice_status_counts", JsonSerializer.SerializeToElement(new { from = "2026-01-01", to = "2026-01-31", tenant_id = TenantB })),
            ], "tool_use", 10, 5),
            _ => Final("done"));
        await Ask(Assistant(client, data, new FakeStore()), TenantA);

        Assert.All(data.TenantsSeen, t => Assert.Equal(TenantA, t));
        Assert.DoesNotContain(TenantB, data.TenantsSeen);
        Assert.Contains("Unknown tool", client.Payloads[1]);
    }

    [Fact]
    public async Task Toolbox_validates_dates_and_range()
    {
        var box = new AiToolbox(new FakeData());
        var bad = await box.ExecuteAsync(TenantA, "get_profit_and_loss", JsonSerializer.SerializeToElement(new { from = "nope", to = "2026-01-01" }));
        var inverted = await box.ExecuteAsync(TenantA, "get_profit_and_loss", JsonSerializer.SerializeToElement(new { from = "2026-02-01", to = "2026-01-01" }));
        var tooLong = await box.ExecuteAsync(TenantA, "get_profit_and_loss", JsonSerializer.SerializeToElement(new { from = "2000-01-01", to = "2026-01-01" }));
        Assert.All(new[] { bad, inverted, tooLong }, o => Assert.True(o.IsError));
    }

    // ── TC-105-2/6/8/9 gating (no provider call) ──────────────────────────────

    private static readonly DateTime Now = new(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc);
    private static AiAvailability Gate(AiPlanInfo? plan = null, AiTenantState? state = null, AiUsageCounters? usage = null, bool configured = true) =>
        AiGate.Evaluate(configured, state ?? new(Now, false, null), plan ?? new("pro", null, null), usage ?? new(0, 0, 0), new AiOptions(), Now);

    [Theory]
    [InlineData("free", AiAvailability.UpgradeRequired)]
    [InlineData("starter", AiAvailability.UpgradeRequired)]
    [InlineData("Pro", AiAvailability.Available)]
    [InlineData("business", AiAvailability.Available)]
    [InlineData("enterprise", AiAvailability.Available)]
    public void Plan_gating(string tier, AiAvailability expected) => Assert.Equal(expected, Gate(new AiPlanInfo(tier, null, null)));

    [Fact]
    public void Admin_override_upgrades_until_it_expires()
    {
        Assert.Equal(AiAvailability.Available, Gate(new("free", "Pro", Now.AddDays(1))));
        Assert.Equal(AiAvailability.UpgradeRequired, Gate(new("free", "Pro", Now.AddDays(-1))));
        Assert.Equal(AiAvailability.UpgradeRequired, Gate(new("pro", "Starter", null)));
    }

    [Fact]
    public void Gate_order_kill_switch_consent_limits_and_configuration()
    {
        Assert.Equal(AiAvailability.NotConfigured, Gate(configured: false));
        Assert.Equal(AiAvailability.AdminDisabled, Gate(state: new(Now, true, "x")));
        Assert.Equal(AiAvailability.ConsentRequired, Gate(state: new(null, false, null)));
        Assert.Equal(AiAvailability.RateLimited, Gate(usage: new(20, 0, 0)));
        Assert.Equal(AiAvailability.RateLimited, Gate(usage: new(0, 200, 0)));
        Assert.Equal(AiAvailability.BudgetExceeded, Gate(usage: new(0, 0, 2_000_000)));
    }

    private static AiController Controller(IAiModelClient client, FakeStore store, FakeData data, out DefaultHttpContext http)
    {
        http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        var assistant = Assistant(client, data, store);
        return new AiController(assistant, store, new FakeTenant(TenantA), new FakeAudit())
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = http },
        };
    }

    private static string Body(DefaultHttpContext http)
    {
        http.Response.Body.Position = 0;
        return new StreamReader(http.Response.Body, Encoding.UTF8).ReadToEnd();
    }

    [Theory]
    [InlineData("free", true, false, 403, "upgrade_required")]
    [InlineData("pro", false, false, 403, "consent_required")]
    [InlineData("pro", true, true, 403, "disabled")]
    public async Task Blocked_requests_make_no_provider_call(string tier, bool consent, bool killed, int status, string code)
    {
        var client = new ScriptedClient(_ => Final("never"));
        var store = new FakeStore { Plan = new(tier, null, null), State = new(consent ? DateTime.UtcNow : null, killed, null) };
        var c = Controller(client, store, new FakeData(), out var http);
        await c.Ask(new AskRequest("hello"), CancellationToken.None);
        Assert.Equal(status, http.Response.StatusCode);
        Assert.Contains(code, Body(http));
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task Rate_limited_request_returns_429_without_provider_call()
    {
        var client = new ScriptedClient(_ => Final("never"));
        var store = new FakeStore { Counters = new(20, 0, 0) };
        var c = Controller(client, store, new FakeData(), out var http);
        await c.Ask(new AskRequest("hello"), CancellationToken.None);
        Assert.Equal(429, http.Response.StatusCode);
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task Happy_path_streams_sources_deltas_done_and_disclaimer()
    {
        var client = new ScriptedClient(_ => ToolCall("get_ar_aging", new { as_of = "2026-06-30" }), _ => Final("You are owed money."));
        var c = Controller(client, new FakeStore(), new FakeData(), out var http);
        await c.Ask(new AskRequest("Who owes me?"), CancellationToken.None);
        var body = Body(http);
        Assert.Equal("text/event-stream", http.Response.ContentType);
        Assert.Contains("event: source", body);
        Assert.Contains("event: delta", body);
        Assert.Contains("event: done", body);
        Assert.Contains("Verify before making financial", body);
    }

    // ── TC-105-7 provider failures ────────────────────────────────────────────

    [Theory]
    [InlineData(AiFailureKind.Timeout, "timeout")]
    [InlineData(AiFailureKind.RateLimited, "provider_rate_limited")]
    [InlineData(AiFailureKind.Provider, "provider_error")]
    public async Task Provider_failures_give_retryable_error_and_no_partial_answer(AiFailureKind kind, string outcome)
    {
        var store = new FakeStore();
        var a = Assistant(new ThrowingClient(kind), new FakeData(), store);
        var answer = await Ask(a, TenantA);
        Assert.Equal(outcome, answer.Outcome);
        Assert.Null(answer.Text);
        Assert.Equal(outcome, Assert.Single(store.Usage).Outcome);

        var c = Controller(new ThrowingClient(kind), new FakeStore(), new FakeData(), out var http);
        await c.Ask(new AskRequest("hi"), CancellationToken.None);
        Assert.Contains("\"retryable\":true", Body(http));
        Assert.DoesNotContain("event: delta", Body(http));
    }

    // ── Usage log / roles / config ────────────────────────────────────────────

    [Fact]
    public async Task Usage_log_records_tokens_tools_and_cost_but_no_question_or_payload()
    {
        var store = new FakeStore();
        var client = new ScriptedClient(_ => ToolCall("get_revenue_trend", new { months = 6 }), _ => Final("ok"));
        await Ask(Assistant(client, new FakeData(), store), TenantA);
        var u = Assert.Single(store.Usage);
        Assert.Equal("get_revenue_trend", u.Tools);
        Assert.Equal(250, u.InputTokens);
        Assert.Equal(60, u.OutputTokens);
        Assert.True(u.CostUsd > 0);
        Assert.DoesNotContain("net income", JsonSerializer.Serialize(u), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Roles_and_defaults()
    {
        Assert.Equal(Policies.AccountantOrAbove, typeof(AiController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Policy);
        Assert.Equal(Policies.OwnerOnly, typeof(AiController).GetMethod("Consent")!.GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Policy);
        Assert.Equal(Policies.AdminOnly, typeof(AdminAiController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Policy);
        Assert.Equal("claude-sonnet-5-5", new AiOptions().Model);
        Assert.False(new DisabledAiModelClient().IsConfigured);
    }

    [Fact]
    public async Task Tools_are_read_only_and_the_prompt_treats_data_as_untrusted()
    {
        Assert.All(AiToolbox.Definitions, t => Assert.StartsWith("get_", t.Name));
        Assert.Contains("untrusted data", AiAssistant.SystemPrompt);
        Assert.Contains("ONLY figures returned by the provided tools", AiAssistant.SystemPrompt);
        await Task.CompletedTask;
    }
}
