using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Clients;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Client Address Book
///
///   Scenario: User creates a new client
///     Given I am on the Clients page
///     When I fill in name, email, address, TIN and save
///     Then the client appears in the list and is selectable in invoice creation
///
///   Scenario: Client details auto-populate invoice fields
///     Given I select "Acme Corp" from the client dropdown
///     Then name, email, and address auto-populate the Bill To section
///
///   Scenario: User archives a client
///     Given a client has no outstanding invoices
///     When I click Archive
///     Then the client disappears from active list and invoice creation selectors
///     And historical invoices are unaffected
///
/// Skipped unless TEST_DATABASE_URL is set, same as the other *BddTests in this project.
/// </summary>
public class ClientAddressBookBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class StubTenantContext(Guid tenantId, string businessName) : ITenantContext
    {
        private readonly Tenant _tenant = new() { Id = tenantId, Name = businessName, Slug = "test" };
        public Tenant? Tenant => _tenant;
        public Guid? TenantId => tenantId;
        public bool HasTenant => true;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? id) { }
    }

    private sealed class NoopAuditService : IAuditService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
            int page, int pageSize,
            Guid? userId = null, string? entityType = null,
            DateTime? from = null, DateTime? to = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }

    private sealed class NoopEmailService : IEmailService
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class NoopAutoJournalService : IAutoJournalService
    {
        public Task GenerateInvoiceJournalAsync(Guid invoiceId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
        public Task GeneratePaymentJournalAsync(Guid paymentId, Guid createdBy, NpgsqlTransaction tx) => Task.CompletedTask;
    }

    private sealed class NoopPdfService : IPdfService
    {
        public Task<byte[]> GenerateInvoicePdfAsync(Guid invoiceId, Guid tenantId, CancellationToken cancellationToken = default)
            => Task.FromResult(Array.Empty<byte>());
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static DapperContext BuildDapperContext() =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DATABASE_URL"] = ConnectionString })
            .Build());

    private static async Task<Guid> SeedTenantAsync(NpgsqlConnection conn)
    {
        var tenantId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@TenantId, 'Acme Corp', @Slug, now(), now())
            """,
            new { TenantId = tenantId, Slug = $"client-address-book-test-{tenantId:N}" });
        return tenantId;
    }

    private static IEncryptionService BuildEncryptionService()
    {
        var key = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["COEURVA_ENCRYPTION_KEY"] = key })
            .Build();
        return new EncryptionService(config);
    }

    private static ClientsController BuildClientsController(Guid tenantId, string businessName) =>
        new(
            new ClientRepository(BuildDapperContext(), new StubTenantContext(tenantId, businessName), BuildEncryptionService()),
            new NoopAuditService(),
            new StubTenantContext(tenantId, businessName),
            BuildDapperContext());

    private static InvoicesController BuildInvoicesController(Guid tenantId, string businessName) =>
        new(
            new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), new StubTenantContext(tenantId, businessName), new InvoiceNumberService()),
            new NoopAuditService(),
            new StubTenantContext(tenantId, businessName),
            new NoopEmailService(),
            new NoopAutoJournalService(),
            new NoopPdfService(),
            null!,
            new ConfigurationBuilder().Build(),
            BuildDapperContext())
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };

    private static async Task<Guid> SeedInvoiceForClientAsync(Guid tenantId, Guid clientId, string businessName)
    {
        var repository = new InvoiceRepository(BuildDapperContext(), new ChainHashService(BuildDapperContext()), new StubTenantContext(tenantId, businessName), new InvoiceNumberService());

        var invoice = new Invoice
        {
            TenantId   = tenantId,
            ClientId   = clientId,
            Currency   = "PHP",
            TaxRate    = 0m,
            DiscountAmount = 0m,
            IssuedDate = DateTimeOffset.UtcNow,
        };

        var lines = new List<InvoiceLineItem> { new() { Description = "Consulting", Quantity = 1, UnitPrice = 5_000m } };
        var created = await repository.InsertAsync(invoice, lines);
        return created.Id;
    }

    private static async Task CleanupAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM invoice_status_history WHERE invoice_id IN (SELECT id FROM invoices WHERE tenant_id = @TenantId);
            DELETE FROM invoice_line_items  WHERE tenant_id = @TenantId;
            DELETE FROM invoices            WHERE tenant_id = @TenantId;
            DELETE FROM invoice_sequences   WHERE tenant_id = @TenantId;
            DELETE FROM contacts            WHERE tenant_id = @TenantId;
            DELETE FROM tenants             WHERE id        = @TenantId;
            """,
            new { TenantId = tenantId });
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — User creates a new client
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario1_CreateClientWithNameEmailAddressAndTin_AppearsInListAndSearchableForInvoices()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);

        try
        {
            // Given: I am on the Clients page
            var controller = BuildClientsController(tenantId, "Acme Corp");

            // When: I fill in name, email, address, TIN and save
            var request = new CreateClientRequest("Acme Corp", "boon.quitoriano@gmail.com", "0917-555-0100", "123 Makati Ave", "123-456-789-000", null);
            var createResult = await controller.Create(request, CancellationToken.None);

            var created = Assert.IsType<CreatedAtActionResult>(createResult);
            var response = Assert.IsType<ClientResponse>(created.Value);
            Assert.Equal("Acme Corp", response.Name);

            // Then: the client appears in the list...
            var listResult = await controller.GetAll(search: null, page: 1, limit: 20, cancellationToken: CancellationToken.None);
            var listOk = Assert.IsType<OkObjectResult>(listResult);
            var listResponse = Assert.IsType<ClientListResponse>(listOk.Value);
            Assert.Contains(listResponse.Items, c => c.Id == response.Id && c.Name == "Acme Corp");

            // ...and is selectable in invoice creation (the same search endpoint the invoice combobox calls)
            var searchResult = await controller.GetAll(search: "Acme", page: 1, limit: 20, cancellationToken: CancellationToken.None);
            var searchOk = Assert.IsType<OkObjectResult>(searchResult);
            var searchResponse = Assert.IsType<ClientListResponse>(searchOk.Value);
            Assert.Contains(searchResponse.Items, c => c.Id == response.Id);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Client details auto-populate invoice fields
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario2_SelectingClientFromDropdown_ReturnsNameEmailAndAddressForBillToSection()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);

        try
        {
            var controller = BuildClientsController(tenantId, "Acme Corp");
            var created = await controller.Create(
                new CreateClientRequest("Acme Corp", "boon.quitoriano@gmail.com", "0917-555-0100", "123 Makati Ave", "123-456-789-000", null),
                CancellationToken.None);
            var clientId = Assert.IsType<ClientResponse>(Assert.IsType<CreatedAtActionResult>(created).Value).Id;

            // Given: I select "Acme Corp" from the client dropdown
            var getResult = await controller.GetById(clientId, CancellationToken.None);

            // Then: name, email, and address auto-populate the Bill To section
            var ok = Assert.IsType<OkObjectResult>(getResult);
            var detail = Assert.IsType<ClientDetailResponse>(ok.Value);
            Assert.Equal("Acme Corp", detail.Name);
            Assert.Equal("boon.quitoriano@gmail.com", detail.Email);
            Assert.Equal("123 Makati Ave", detail.Address);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — User archives a client
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_ArchiveClientWithNoOutstandingInvoices_HiddenFromActiveViewsButHistoryUnaffected()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        var tenantId = await SeedTenantAsync(conn);

        try
        {
            var clientsController = BuildClientsController(tenantId, "Acme Corp");
            var created = await clientsController.Create(
                new CreateClientRequest("Acme Corp", "boon.quitoriano@gmail.com", null, null, null, null),
                CancellationToken.None);
            var clientId = Assert.IsType<ClientResponse>(Assert.IsType<CreatedAtActionResult>(created).Value).Id;

            // Historical invoice created against this client before archiving, then paid off
            // (i.e. it has no outstanding balance by the time we archive).
            var invoiceId = await SeedInvoiceForClientAsync(tenantId, clientId, "Acme Corp");
            await conn.ExecuteAsync(
                "UPDATE invoices SET status = 'paid', paid_at = now(), outstanding_balance = 0 WHERE id = @Id",
                new { Id = invoiceId });

            // Given: a client has no outstanding invoices
            // When: I click Archive
            var archiveResult = await clientsController.Update(clientId, new UpdateClientRequest(null, null, null, null, null, null, Archive: true), CancellationToken.None);
            Assert.IsType<NoContentResult>(archiveResult);

            // Then: the client disappears from active list and invoice creation selectors
            var listResult = await clientsController.GetAll(search: null, page: 1, limit: 20, cancellationToken: CancellationToken.None);
            var listResponse = Assert.IsType<ClientListResponse>(Assert.IsType<OkObjectResult>(listResult).Value);
            Assert.DoesNotContain(listResponse.Items, c => c.Id == clientId);

            var searchResult = await clientsController.GetAll(search: "Acme", page: 1, limit: 20, cancellationToken: CancellationToken.None);
            var searchResponse = Assert.IsType<ClientListResponse>(Assert.IsType<OkObjectResult>(searchResult).Value);
            Assert.DoesNotContain(searchResponse.Items, c => c.Id == clientId);

            // And: historical invoices are unaffected — the invoice still exists and still
            // resolves the (now-archived) client's name for display.
            var invoicesController = BuildInvoicesController(tenantId, "Acme Corp");
            var invoiceResult = await invoicesController.GetById(invoiceId, CancellationToken.None);
            var invoiceResponse = Assert.IsType<Coeurva.Api.DTOs.Invoices.InvoiceResponse>(Assert.IsType<OkObjectResult>(invoiceResult).Value);
            Assert.Equal("paid", invoiceResponse.Status);
            Assert.Equal("Acme Corp", invoiceResponse.ClientName);
        }
        finally
        {
            await CleanupAsync(conn, tenantId);
        }
    }
}
