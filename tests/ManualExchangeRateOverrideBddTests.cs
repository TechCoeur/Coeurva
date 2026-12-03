using System.Security.Claims;
using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Invoices;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Manual Exchange Rate Override (CRVA-84) — controller contract, no database required.
///
///   Scenario: User overrides the rate on a USD invoice
///     Then both custom and live rates are stored on the invoice
///   Scenario: Override applies only to that invoice
///     When I create a new invoice Then it uses the live rate, not 58.50
///
/// (PHP equivalent arithmetic and the PDF label are covered in ForeignCurrencyInvoiceBddTests.)
/// </summary>
public class ManualExchangeRateOverrideBddTests
{
    private sealed class CapturingInvoiceRepository : IInvoiceRepository
    {
        public List<Invoice> Inserted { get; } = [];

        public Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken cancellationToken = default)
        {
            invoice.Id = Guid.NewGuid();
            Inserted.Add(invoice);
            return Task.FromResult(invoice);
        }

        public Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken ct = default) => Task.FromResult<Invoice?>(null);
        public Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken ct = default) => Task.FromResult<Invoice?>(null);
        public Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken ct = default) => Task.FromResult<IEnumerable<Invoice>>([]);
        public Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency, decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes, IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken ct = default) => Task.FromResult(true);
        public Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken ct = default) => Task.FromResult<IEnumerable<Invoice>>([]);
        public Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken ct = default) => Task.FromResult(true);
    }

    private sealed class FixedRatesCurrencyService(decimal usd) : ICurrencyService
    {
        public long ToPhpCentavos(decimal amount, string? currency = null) => 0;
        public long ConvertToPhp(long amount, string currency, Dictionary<string, decimal> rates) => 0;
        public string FormatAmount(long centavos, string currency) => "";
        public Task<Dictionary<string, decimal>> GetLatestRatesAsync() =>
            Task.FromResult(new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase) { ["PHP"] = 1m, ["USD"] = usd });
        public Task<DateTime?> GetRateLastUpdatedAsync() => Task.FromResult<DateTime?>(DateTime.UtcNow);
    }

    private sealed class NoopAudit : IAuditService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(int page, int pageSize, Guid? userId = null, string? entityType = null, DateTime? from = null, DateTime? to = null, CancellationToken cancellationToken = default)
            => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }

    private sealed class NoopEmail : IEmailService
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NoopJournal : IAutoJournalService
    {
        public Task GenerateInvoiceJournalAsync(Guid invoiceId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
        public Task GeneratePaymentJournalAsync(Guid paymentId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
    }

    private sealed class StubTenant(Guid id) : ITenantContext
    {
        public Tenant? Tenant => new() { Id = id, Name = "Acme", Slug = "acme" };
        public Guid? TenantId => id;
        public bool HasTenant => true;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? i) { }
    }

    private static (InvoicesController controller, CapturingInvoiceRepository repo) Build(decimal liveUsd = 56m)
    {
        var repo = new CapturingInvoiceRepository();
        var controller = new InvoicesController(
            repo, new NoopAudit(), new StubTenant(Guid.NewGuid()), new NoopEmail(), new NoopJournal(),
            null!, new FixedRatesCurrencyService(liveUsd), null!, null!);

        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", Guid.NewGuid().ToString())], "Test"));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } };
        return (controller, repo);
    }

    /// <summary>
    /// Create() ends with a Dapper client-name lookup, the only database touch. The invoice is already handed to
    /// the repository by then, so that post-insert lookup is allowed to fail without a database.
    /// </summary>
    private static async Task CreateAsync(InvoicesController controller, CreateInvoiceRequest request)
    {
        try { await controller.Create(request); }
        catch (NullReferenceException) { /* no DapperContext in this test */ }
    }

    private static CreateInvoiceRequest Request(string currency, decimal? @override = null) =>
        new(Guid.NewGuid(), currency, 0m, 0m, null, null,
            [new CreateInvoiceLineRequest("Consulting", 1, 1000m)], @override);

    [Fact]
    public async Task Override_StoresCustomRateAndKeepsLiveRate()
    {
        var (controller, repo) = Build(liveUsd: 56m);

        await CreateAsync(controller, Request("USD", @override: 58.50m));

        var invoice = Assert.Single(repo.Inserted);
        Assert.Equal(58.50m, invoice.FxRateUsed);
        Assert.Equal("manual", invoice.FxRateSource);
        Assert.Equal(56m, invoice.FxRateLive); // both custom and live rates stored
    }

    [Fact]
    public async Task Override_AppliesOnlyToThatInvoice()
    {
        var (controller, repo) = Build(liveUsd: 56m);

        await CreateAsync(controller, Request("USD", @override: 58.50m));
        await CreateAsync(controller, Request("USD")); // a new invoice, no override

        Assert.Equal(2, repo.Inserted.Count);
        var second = repo.Inserted[1];
        Assert.Equal(56m, second.FxRateUsed);
        Assert.Equal("live", second.FxRateSource);
        Assert.Equal(56m, second.FxRateLive);
    }

    [Fact]
    public async Task Override_IsIgnoredForPhpInvoices()
    {
        var (controller, repo) = Build();

        await CreateAsync(controller, Request("PHP", @override: 58.50m));

        var invoice = Assert.Single(repo.Inserted);
        Assert.Null(invoice.FxRateUsed);
        Assert.Null(invoice.FxRateSource);
    }

    [Fact]
    public async Task NonPositiveOverride_FallsBackToLiveRate()
    {
        var (controller, repo) = Build(liveUsd: 56m);

        await CreateAsync(controller, Request("USD", @override: 0m));

        var invoice = Assert.Single(repo.Inserted);
        Assert.Equal(56m, invoice.FxRateUsed);
        Assert.Equal("live", invoice.FxRateSource);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Validator_RejectsNonPositiveOverrideOnUpdate(double rate)
    {
        var request = new UpdateInvoiceRequest(Guid.NewGuid(), "USD", 0m, 0m, null, null,
            [new UpdateInvoiceLineRequest("x", 1, 1)], (decimal)rate);

        var result = new UpdateInvoiceRequestValidator().Validate(request);

        Assert.Contains(result.Errors, e => e.PropertyName == nameof(UpdateInvoiceRequest.FxRateOverride));
    }
}
