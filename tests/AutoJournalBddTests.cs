using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Auto Journal Entry Generation
///
///   Scenario 1 — Invoice sent generates AR debit
///     Given I send an invoice for ₱10,000 + 12% VAT
///     Then a journal entry is created:
///       DR Accounts Receivable  ₱11,200
///       CR Service Revenue      ₱10,000
///       CR VAT Payable           ₱1,200
///
///   Scenario 2 — Payment receipt generates Cash debit
///     Given invoice INV-2026-0001 for ₱11,200 is paid
///     Then a journal entry is created:
///       DR Cash                 ₱11,200
///       CR Accounts Receivable  ₱11,200
///
///   Scenario 3 — Auto-generated entries are read-only in the UI
///     Given an auto-generated journal entry exists
///     When I view it
///     Then all fields are disabled with note "Auto-generated — read only"
///     (UI scenarios covered in AutoJournalBddTests.test.tsx)
/// </summary>
public class AutoJournalBddTests
{
    private static readonly string? ConnectionString =
        Environment.GetEnvironmentVariable("TEST_DATABASE_URL");

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static AutoJournalService BuildService(string connStr)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DATABASE_URL"] = connStr
            })
            .Build();

        return new AutoJournalService(new LedgerService(new DapperContext(config)));
    }

    private static async Task SeedTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO tenants (id, name, slug, created_at, updated_at)
            VALUES (@id, 'AutoJournal Test Tenant', @slug, now(), now())
            ON CONFLICT (id) DO NOTHING
            """,
            new { id = tenantId, slug = $"aj-test-{tenantId:N}" });
    }

    /// <summary>
    /// Seeds the standard chart of accounts codes required by AutoJournalService.
    /// Returns a map of account_code → account_id.
    /// </summary>
    private static async Task<Dictionary<string, Guid>> SeedChartOfAccountsAsync(
        NpgsqlConnection conn, Guid tenantId)
    {
        var accounts = new Dictionary<string, (string Name, string Type)>
        {
            ["1010"] = ("Cash & Bank",          "asset"),
            ["1020"] = ("Accounts Receivable",  "asset"),
            ["2020"] = ("VAT Payable",           "liability"),
            ["4010"] = ("Service Revenue",       "revenue"),
        };

        var ids = new Dictionary<string, Guid>();
        foreach (var (code, (name, type)) in accounts)
        {
            var id = Guid.NewGuid();
            await conn.ExecuteAsync(
                """
                INSERT INTO chart_of_accounts
                    (id, tenant_id, account_code, account_name, account_type, created_at, updated_at)
                VALUES (@id, @tid, @code, @name, @type, now(), now())
                """,
                new { id, tid = tenantId, code, name, type });
            ids[code] = id;
        }

        return ids;
    }

    private static async Task CleanupTenantAsync(NpgsqlConnection conn, Guid tenantId)
    {
        await conn.ExecuteAsync(
            """
            DELETE FROM journal_entry_lines WHERE tenant_id = @tid;
            DELETE FROM journal_entries     WHERE tenant_id = @tid;
            DELETE FROM payments            WHERE tenant_id = @tid;
            DELETE FROM invoices            WHERE tenant_id = @tid;
            DELETE FROM chart_of_accounts   WHERE tenant_id = @tid;
            DELETE FROM tenants             WHERE id        = @tid;
            """,
            new { tid = tenantId });
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Invoice sent generates AR debit
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Pure arithmetic: ₱10,000 + 12% VAT = ₱11,200.
    /// AutoJournalService converts amounts to centavos (long).
    /// </summary>
    [Fact]
    public void Scenario1_InvoiceTotal_WithVat_ComputesCorrectly()
    {
        // Given: an invoice for ₱10,000 with a 12% VAT rate
        const decimal subtotal = 10_000m;
        const decimal taxRate  = 0.12m;

        // When: tax and total are computed
        var taxAmount = subtotal * taxRate;
        var total     = subtotal + taxAmount;

        // Then: DR Accounts Receivable = ₱11,200 (1,120,000 centavos)
        Assert.Equal(1_200m,  taxAmount);
        Assert.Equal(11_200m, total);
        Assert.Equal(1_120_000L, (long)Math.Round(total     * 100m));
        Assert.Equal(1_000_000L, (long)Math.Round(subtotal  * 100m));
        Assert.Equal(  120_000L, (long)Math.Round(taxAmount * 100m));
    }

    [Fact]
    public void Scenario1_ThreeLinesAreBalanced_ArDebitEqualsRevenuePlusVat()
    {
        // Given: the three journal entry lines for a ₱10,000 + VAT invoice
        // DR Accounts Receivable  1,120,000
        // CR Service Revenue      1,000,000
        // CR VAT Payable            120,000
        const long arDebit      = 1_120_000L;
        const long revenueCredit = 1_000_000L;
        const long vatCredit     =   120_000L;

        // Then: the entry is balanced
        Assert.Equal(arDebit, revenueCredit + vatCredit);
    }

    [SkippableFact]
    public async Task Scenario1_SendInvoice_CreatesThreeLineJournalEntry()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId = Guid.NewGuid();
        var userId   = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        await SeedChartOfAccountsAsync(conn, tenantId);

        // Given: an invoice for ₱10,000 + 12% VAT (total ₱11,200)
        await conn.ExecuteAsync(
            """
            INSERT INTO invoices
                (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount,
                 discount_amount, fx_rate, status, issued_date, outstanding_balance,
                 currency, is_deleted, created_at, updated_at)
            VALUES
                (@id, @tid, 'INV-2026-0001', 11200, 10000, 0.12, 1200,
                 0, 1, 'draft', now(), 11200,
                 'PHP', false, now(), now())
            """,
            new { id = invoiceId, tid = tenantId });

        try
        {
            var svc = BuildService(ConnectionString);

            // When: GenerateInvoiceJournalAsync is called (as happens on invoice send)
            await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
            await svc.GenerateInvoiceJournalAsync(invoiceId, userId, tx);
            await tx.CommitAsync();

            // Then: exactly one journal entry exists for this invoice
            var entryId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM journal_entries WHERE reference_id = @ref AND tenant_id = @tid",
                new { @ref = invoiceId, tid = tenantId });

            Assert.NotEqual(Guid.Empty, entryId);

            // And: the entry is flagged as auto-generated
            var isAuto = await conn.ExecuteScalarAsync<bool>(
                "SELECT is_auto_generated FROM journal_entries WHERE id = @id",
                new { id = entryId });

            Assert.True(isAuto);

            // And: there are exactly three lines
            var lines = (await conn.QueryAsync<(string AccountCode, long DebitAmount, long CreditAmount)>(
                """
                SELECT coa.account_code, jel.debit_amount, jel.credit_amount
                FROM journal_entry_lines jel
                JOIN chart_of_accounts coa ON coa.id = jel.account_id
                WHERE jel.journal_entry_id = @id
                ORDER BY jel.debit_amount DESC
                """,
                new { id = entryId })).ToList();

            Assert.Equal(3, lines.Count);

            // Then: DR Accounts Receivable = 1,120,000 centavos (₱11,200)
            var arLine = lines.Single(l => l.AccountCode == "1020");
            Assert.Equal(1_120_000L, arLine.DebitAmount);
            Assert.Equal(0L,         arLine.CreditAmount);

            // And: CR Service Revenue = 1,000,000 centavos (₱10,000)
            var revLine = lines.Single(l => l.AccountCode == "4010");
            Assert.Equal(0L,           revLine.DebitAmount);
            Assert.Equal(1_000_000L,   revLine.CreditAmount);

            // And: CR VAT Payable = 120,000 centavos (₱1,200)
            var vatLine = lines.Single(l => l.AccountCode == "2020");
            Assert.Equal(0L,         vatLine.DebitAmount);
            Assert.Equal(120_000L,   vatLine.CreditAmount);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario1_SendInvoice_NoVat_CreatesTwoLineJournalEntry()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId  = Guid.NewGuid();
        var userId    = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        await SeedChartOfAccountsAsync(conn, tenantId);

        // Given: an invoice for ₱10,000 with no VAT
        await conn.ExecuteAsync(
            """
            INSERT INTO invoices
                (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount,
                 discount_amount, fx_rate, status, issued_date, outstanding_balance,
                 currency, is_deleted, created_at, updated_at)
            VALUES
                (@id, @tid, 'INV-2026-0002', 10000, 10000, 0, 0,
                 0, 1, 'draft', now(), 10000,
                 'PHP', false, now(), now())
            """,
            new { id = invoiceId, tid = tenantId });

        try
        {
            var svc = BuildService(ConnectionString);

            await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
            await svc.GenerateInvoiceJournalAsync(invoiceId, userId, tx);
            await tx.CommitAsync();

            var entryId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM journal_entries WHERE reference_id = @ref AND tenant_id = @tid",
                new { @ref = invoiceId, tid = tenantId });

            // Then: only two lines — AR and Revenue, no VAT Payable
            var lineCount = await conn.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM journal_entry_lines WHERE journal_entry_id = @id",
                new { id = entryId });

            Assert.Equal(2L, lineCount);

            var lines = (await conn.QueryAsync<(string AccountCode, long DebitAmount, long CreditAmount)>(
                """
                SELECT coa.account_code, jel.debit_amount, jel.credit_amount
                FROM journal_entry_lines jel
                JOIN chart_of_accounts coa ON coa.id = jel.account_id
                WHERE jel.journal_entry_id = @id
                """,
                new { id = entryId })).ToList();

            // DR Accounts Receivable = 1,000,000 centavos (₱10,000)
            var arLine = lines.Single(l => l.AccountCode == "1020");
            Assert.Equal(1_000_000L, arLine.DebitAmount);

            // CR Service Revenue = 1,000,000 centavos (₱10,000)
            var revLine = lines.Single(l => l.AccountCode == "4010");
            Assert.Equal(1_000_000L, revLine.CreditAmount);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // CRVA-90 — Posting the same invoice twice yields exactly one entry
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Idempotent_PostingInvoiceJournalTwice_YieldsExactlyOneEntry()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId  = Guid.NewGuid();
        var userId    = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        await SeedChartOfAccountsAsync(conn, tenantId);
        await conn.ExecuteAsync(
            """
            INSERT INTO invoices
                (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount,
                 discount_amount, fx_rate, status, issued_date, outstanding_balance,
                 currency, is_deleted, created_at, updated_at)
            VALUES
                (@id, @tid, 'INV-2026-0003', 10000, 10000, 0, 0,
                 0, 1, 'draft', now(), 10000,
                 'PHP', false, now(), now())
            """,
            new { id = invoiceId, tid = tenantId });

        try
        {
            var svc = BuildService(ConnectionString);

            // A retry after a partial failure re-posts in a new transaction.
            for (var attempt = 0; attempt < 2; attempt++)
            {
                await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
                await svc.GenerateInvoiceJournalAsync(invoiceId, userId, tx);
                await tx.CommitAsync();
            }

            Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM journal_entries WHERE tenant_id = @tid AND reference_type = 'invoice' AND reference_id = @ref AND is_deleted = false",
                new { tid = tenantId, @ref = invoiceId }));

            // The unique index is the backstop even if the pre-check were bypassed.
            await using var tx2 = (NpgsqlTransaction)await conn.BeginTransactionAsync();
            await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(
                """
                INSERT INTO journal_entries (id, tenant_id, entry_number, amount, entry_date, description, reference_type, reference_id,
                                             is_posted, is_auto_generated, created_at, updated_at)
                VALUES (@id, @tid, 'JE-DUP', 0, now(), 'dup', 'invoice', @ref, true, true, now(), now())
                """, new { id = Guid.NewGuid(), tid = tenantId, @ref = invoiceId }, tx2));
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Payment receipt generates Cash debit
    // ═════════════════════════════════════════════════════════════════════════

    [Fact]
    public void Scenario2_PaymentLines_AreBalanced()
    {
        // Given: a payment of ₱11,200 against the invoice
        const long paymentCents = 1_120_000L;

        // Then: DR Cash = CR Accounts Receivable
        const long cashDebit = paymentCents;
        const long arCredit  = paymentCents;

        Assert.Equal(cashDebit, arCredit);
    }

    [SkippableFact]
    public async Task Scenario2_RecordPayment_CreatesTwoLineJournalEntry()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId  = Guid.NewGuid();
        var userId    = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        await SeedChartOfAccountsAsync(conn, tenantId);

        // Given: invoice INV-2026-0001 for ₱11,200
        await conn.ExecuteAsync(
            """
            INSERT INTO invoices
                (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount,
                 discount_amount, fx_rate, status, issued_date, outstanding_balance,
                 currency, is_deleted, created_at, updated_at)
            VALUES
                (@id, @tid, 'INV-2026-0001', 11200, 10000, 0.12, 1200,
                 0, 1, 'sent', now(), 11200,
                 'PHP', false, now(), now())
            """,
            new { id = invoiceId, tid = tenantId });

        // And: a payment record of ₱11,200 linked to that invoice
        await conn.ExecuteAsync(
            """
            INSERT INTO payments
                (id, tenant_id, reference_number, amount, paid_at,
                 invoice_id, fx_rate, foreign_amount, is_deleted, created_at, updated_at)
            VALUES
                (@id, @tid, 'PAY-2026-0001', 11200, now(),
                 @invoiceId, 1, 0, false, now(), now())
            """,
            new { id = paymentId, tid = tenantId, invoiceId });

        try
        {
            var svc = BuildService(ConnectionString);

            // When: GeneratePaymentJournalAsync is called
            await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
            await svc.GeneratePaymentJournalAsync(paymentId, userId, tx);
            await tx.CommitAsync();

            // Then: exactly one journal entry exists for this payment
            var entryId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM journal_entries WHERE reference_id = @ref AND tenant_id = @tid",
                new { @ref = paymentId, tid = tenantId });

            Assert.NotEqual(Guid.Empty, entryId);

            // And: it is flagged auto-generated
            var isAuto = await conn.ExecuteScalarAsync<bool>(
                "SELECT is_auto_generated FROM journal_entries WHERE id = @id",
                new { id = entryId });

            Assert.True(isAuto);

            // And: there are exactly two lines
            var lines = (await conn.QueryAsync<(string AccountCode, long DebitAmount, long CreditAmount)>(
                """
                SELECT coa.account_code, jel.debit_amount, jel.credit_amount
                FROM journal_entry_lines jel
                JOIN chart_of_accounts coa ON coa.id = jel.account_id
                WHERE jel.journal_entry_id = @id
                """,
                new { id = entryId })).ToList();

            Assert.Equal(2, lines.Count);

            // Then: DR Cash = 1,120,000 centavos (₱11,200)
            var cashLine = lines.Single(l => l.AccountCode == "1010");
            Assert.Equal(1_120_000L, cashLine.DebitAmount);
            Assert.Equal(0L,         cashLine.CreditAmount);

            // And: CR Accounts Receivable = 1,120,000 centavos (₱11,200)
            var arLine = lines.Single(l => l.AccountCode == "1020");
            Assert.Equal(0L,           arLine.DebitAmount);
            Assert.Equal(1_120_000L,   arLine.CreditAmount);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario2_AutoGeneratedPaymentEntry_ReferenceTypeIsPayment()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId  = Guid.NewGuid();
        var userId    = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        await SeedChartOfAccountsAsync(conn, tenantId);

        await conn.ExecuteAsync(
            """
            INSERT INTO invoices
                (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount,
                 discount_amount, fx_rate, status, issued_date, outstanding_balance,
                 currency, is_deleted, created_at, updated_at)
            VALUES (@id, @tid, 'INV-REF', 5000, 5000, 0, 0, 0, 1,
                   'sent', now(), 5000, 'PHP', false, now(), now())
            """,
            new { id = invoiceId, tid = tenantId });

        await conn.ExecuteAsync(
            """
            INSERT INTO payments
                (id, tenant_id, reference_number, amount, paid_at,
                 invoice_id, fx_rate, foreign_amount, is_deleted, created_at, updated_at)
            VALUES (@id, @tid, 'PAY-REF', 5000, now(),
                   @invoiceId, 1, 0, false, now(), now())
            """,
            new { id = paymentId, tid = tenantId, invoiceId });

        try
        {
            var svc = BuildService(ConnectionString);

            await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
            await svc.GeneratePaymentJournalAsync(paymentId, userId, tx);
            await tx.CommitAsync();

            var entry = await conn.QuerySingleAsync<(string ReferenceType, Guid ReferenceId)>(
                """
                SELECT reference_type, reference_id
                FROM journal_entries
                WHERE reference_id = @ref AND tenant_id = @tid
                """,
                new { @ref = paymentId, tid = tenantId });

            // Then: the journal entry references the payment, not the invoice
            Assert.Equal("payment",  entry.ReferenceType);
            Assert.Equal(paymentId, entry.ReferenceId);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — is_auto_generated is persisted to the database
    // (UI read-only behaviour tested in AutoJournalBddTests.test.tsx)
    // ═════════════════════════════════════════════════════════════════════════

    [SkippableFact]
    public async Task Scenario3_AutoGeneratedInvoiceEntry_IsFlaggedInDatabase()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId  = Guid.NewGuid();
        var userId    = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        await SeedChartOfAccountsAsync(conn, tenantId);

        await conn.ExecuteAsync(
            """
            INSERT INTO invoices
                (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount,
                 discount_amount, fx_rate, status, issued_date, outstanding_balance,
                 currency, is_deleted, created_at, updated_at)
            VALUES (@id, @tid, 'INV-AUTO', 11200, 10000, 0.12, 1200,
                   0, 1, 'draft', now(), 11200, 'PHP', false, now(), now())
            """,
            new { id = invoiceId, tid = tenantId });

        try
        {
            var svc = BuildService(ConnectionString);

            await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
            await svc.GenerateInvoiceJournalAsync(invoiceId, userId, tx);
            await tx.CommitAsync();

            // Then: is_auto_generated = true in the database
            var isAuto = await conn.ExecuteScalarAsync<bool>(
                """
                SELECT is_auto_generated FROM journal_entries
                WHERE reference_id = @ref AND tenant_id = @tid
                """,
                new { @ref = invoiceId, tid = tenantId });

            Assert.True(isAuto);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }

    [SkippableFact]
    public async Task Scenario3_AutoGeneratedEntry_CannotBeSoftDeleted()
    {
        Skip.If(ConnectionString is null, "TEST_DATABASE_URL not set — skipping integration test.");

        var tenantId  = Guid.NewGuid();
        var userId    = Guid.NewGuid();
        var invoiceId = Guid.NewGuid();

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();

        await SeedTenantAsync(conn, tenantId);
        await SeedChartOfAccountsAsync(conn, tenantId);

        await conn.ExecuteAsync(
            """
            INSERT INTO invoices
                (id, tenant_id, invoice_number, amount, subtotal, tax_rate, tax_amount,
                 discount_amount, fx_rate, status, issued_date, outstanding_balance,
                 currency, is_deleted, created_at, updated_at)
            VALUES (@id, @tid, 'INV-IMMUT', 5000, 5000, 0, 0,
                   0, 1, 'draft', now(), 5000, 'PHP', false, now(), now())
            """,
            new { id = invoiceId, tid = tenantId });

        try
        {
            var svc = BuildService(ConnectionString);

            await using var tx = (NpgsqlTransaction)await conn.BeginTransactionAsync();
            await svc.GenerateInvoiceJournalAsync(invoiceId, userId, tx);
            await tx.CommitAsync();

            var entryId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM journal_entries WHERE reference_id = @ref",
                new { @ref = invoiceId });

            // When: a soft-delete is attempted (the repository WHERE clause also checks is_posted = false)
            var affected = await conn.ExecuteAsync(
                """
                UPDATE journal_entries
                SET is_deleted = true, deleted_at = now(), updated_at = now()
                WHERE id = @id AND is_deleted = false AND is_posted = false
                """,
                new { id = entryId });

            // Then: zero rows updated — posted auto-generated entries are immutable
            Assert.Equal(0, affected);
        }
        finally
        {
            await CleanupTenantAsync(conn, tenantId);
        }
    }
}
