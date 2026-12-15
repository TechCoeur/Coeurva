using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;
using Npgsql;

namespace Coeurva.Api.Repositories;

public interface IInvoiceRepository
{
    Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken cancellationToken = default);

    /// <summary>Inserts inside the caller's transaction (the caller commits). Used where the insert must be atomic with other writes, e.g. recurring generation (CRVA-89).</summary>
    Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
    Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Guid id, Guid tenantId, Guid clientId, string currency, decimal taxRate, decimal discountAmount, DateTimeOffset? dueDate, string? notes, IReadOnlyList<InvoiceLineItem> lines, decimal? fxRateOverride = null, CancellationToken cancellationToken = default);
    Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default);
    Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken cancellationToken = default);
    Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken cancellationToken = default);
}

public class InvoiceRepository(
    DapperContext dapperContext,
    IChainHashService chainHashService,
    ITenantContext tenantContext,
    IInvoiceNumberService invoiceNumberService) : IInvoiceRepository
{
    public async Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, CancellationToken cancellationToken = default)
    {
        using var connection = (NpgsqlConnection)dapperContext.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var inserted = await InsertAsync(invoice, lines, connection, transaction, cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return inserted;
    }

    public async Task<Invoice> InsertAsync(Invoice invoice, IReadOnlyList<InvoiceLineItem> lines, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        var subtotal = lines.Sum(l => l.Quantity * l.UnitPrice);
        var taxAmount = Math.Round((subtotal - invoice.DiscountAmount) * invoice.TaxRate, 2);

        invoice.Subtotal = subtotal;
        invoice.TaxAmount = taxAmount;
        invoice.Amount = subtotal - invoice.DiscountAmount + taxAmount;
        invoice.OutstandingBalance = invoice.Amount;
        invoice.Status = "draft";
        invoice.SubAccountId = tenantContext.ActiveSubAccountId;

        if (invoice.FxRateUsed is { } fxRate)
            invoice.PhpEquivalentTotal = (long)Math.Round(invoice.Amount * fxRate * 100, MidpointRounding.AwayFromZero);

        invoice.InvoiceNumber = await invoiceNumberService.GenerateAsync(invoice.TenantId, connection, transaction, cancellationToken);

        var previousHash = await connection.ExecuteScalarAsync<string?>(
            new CommandDefinition(
                """
                SELECT chain_hash
                FROM invoices
                WHERE tenant_id = @TenantId AND is_deleted = false
                ORDER BY created_at DESC, id DESC
                LIMIT 1
                """,
                new { invoice.TenantId },
                transaction,
                cancellationToken: cancellationToken));

        var chainHash = chainHashService.ComputeHash(
            invoice.Id.ToString(),
            invoice.InvoiceNumber,
            invoice.Amount,
            invoice.IssuedDate,
            previousHash ?? ChainHashService.Genesis);

        invoice.ChainHash = chainHash;

        var now = DateTimeOffset.UtcNow;

        await connection.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO invoices (
                    id, tenant_id, sub_account_id, invoice_number, amount, outstanding_balance, status, currency,
                    issued_date, due_date, chain_hash, client_id, subtotal, discount_amount, tax_rate, tax_amount,
                    notes, created_by, fx_rate_used, fx_rate_source, fx_rate_live, php_equivalent_total, is_deleted, created_at, updated_at)
                VALUES (
                    @Id, @TenantId, @SubAccountId, @InvoiceNumber, @Amount, @OutstandingBalance, @Status, @Currency,
                    @IssuedDate, @DueDate, @ChainHash, @ClientId, @Subtotal, @DiscountAmount, @TaxRate, @TaxAmount,
                    @Notes, @CreatedBy, @FxRateUsed, @FxRateSource, @FxRateLive, @PhpEquivalentTotal, false, @CreatedAt, @UpdatedAt)
                """,
                new
                {
                    invoice.Id,
                    invoice.TenantId,
                    invoice.SubAccountId,
                    invoice.InvoiceNumber,
                    invoice.Amount,
                    invoice.OutstandingBalance,
                    invoice.Status,
                    invoice.Currency,
                    invoice.IssuedDate,
                    invoice.DueDate,
                    invoice.ChainHash,
                    invoice.ClientId,
                    invoice.Subtotal,
                    invoice.DiscountAmount,
                    invoice.TaxRate,
                    invoice.TaxAmount,
                    invoice.Notes,
                    invoice.CreatedBy,
                    invoice.FxRateUsed,
                    invoice.FxRateSource,
                    invoice.FxRateLive,
                    invoice.PhpEquivalentTotal,
                    CreatedAt = invoice.CreatedAt == default ? now : invoice.CreatedAt,
                    UpdatedAt = now
                },
                transaction,
                cancellationToken: cancellationToken));

        var lineEntities = new List<InvoiceLineItem>();
        foreach (var line in lines)
        {
            var amount = line.Quantity * line.UnitPrice;
            var entity = new InvoiceLineItem
            {
                Id = line.Id == default ? Guid.NewGuid() : line.Id,
                InvoiceId = invoice.Id,
                TenantId = invoice.TenantId,
                Description = line.Description,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                Amount = amount,
                AccountCode = line.AccountCode
            };
            lineEntities.Add(entity);

            await connection.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO invoice_line_items (id, invoice_id, tenant_id, description, quantity, unit_price, amount, created_at, updated_at)
                    VALUES (@Id, @InvoiceId, @TenantId, @Description, @Quantity, @UnitPrice, @Amount, @CreatedAt, @UpdatedAt)
                    """,
                    new
                    {
                        entity.Id,
                        entity.InvoiceId,
                        entity.TenantId,
                        entity.Description,
                        entity.Quantity,
                        entity.UnitPrice,
                        entity.Amount,
                        CreatedAt = now,
                        UpdatedAt = now
                    },
                    transaction,
                    cancellationToken: cancellationToken));
        }

        invoice.LineItems = lineEntities;
        return invoice;
    }

    public async Task<Invoice?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QuerySingleOrDefaultAsync<Invoice>(
            "SELECT * FROM invoices WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false",
            new { Id = id, TenantId = tenantId });
    }

    public async Task<Invoice?> GetByIdWithLinesAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var invoice = await connection.QuerySingleOrDefaultAsync<Invoice>(
            new CommandDefinition(
                "SELECT * FROM invoices WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false",
                new { Id = id, TenantId = tenantId },
                cancellationToken: cancellationToken));

        if (invoice is null)
            return null;

        var lines = await connection.QueryAsync<InvoiceLineItem>(
            new CommandDefinition(
                "SELECT * FROM invoice_line_items WHERE invoice_id = @Id AND tenant_id = @TenantId ORDER BY created_at",
                new { Id = id, TenantId = tenantId },
                cancellationToken: cancellationToken));

        invoice.LineItems = lines.ToList();
        return invoice;
    }

    public async Task<IEnumerable<Invoice>> GetAllAsync(Guid tenantId, bool includeDeleted = false, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var subAccountFilter = tenantContext.ActiveSubAccountId.HasValue
            ? "AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)"
            : string.Empty;

        var deletedFilter = includeDeleted ? string.Empty : "AND is_deleted = false";

        var sql = $"""
            SELECT * FROM invoices
            WHERE tenant_id = @TenantId {deletedFilter} {subAccountFilter}
            ORDER BY created_at DESC
            """;

        return await connection.QueryAsync<Invoice>(sql,
            new { TenantId = tenantId, SubAccountId = tenantContext.ActiveSubAccountId });
    }

    public async Task<bool> UpdateAsync(
        Guid id,
        Guid tenantId,
        Guid clientId,
        string currency,
        decimal taxRate,
        decimal discountAmount,
        DateTimeOffset? dueDate,
        string? notes,
        IReadOnlyList<InvoiceLineItem> lines,
        decimal? fxRateOverride = null,
        CancellationToken cancellationToken = default)
    {
        using var connection = (NpgsqlConnection)dapperContext.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        var subtotal = lines.Sum(l => l.Quantity * l.UnitPrice);
        var taxAmount = Math.Round((subtotal - discountAmount) * taxRate, 2);
        var amount = subtotal - discountAmount + taxAmount;
        var now = DateTimeOffset.UtcNow;

        // Re-stamp FX data so a draft edit (new lines, new currency) never leaves a stale rate / PHP total behind.
        decimal? fxRateLive = null;
        if (!string.Equals(currency, "PHP", StringComparison.OrdinalIgnoreCase))
        {
            fxRateLive = await connection.ExecuteScalarAsync<decimal?>(
                new CommandDefinition(
                    """
                    SELECT er.rate
                    FROM exchange_rates er
                    JOIN currencies c ON c.id = er.from_currency_id AND upper(c.code) = upper(@Currency)
                    JOIN currencies php ON php.id = er.to_currency_id AND php.code = 'PHP'
                    ORDER BY er.effective_date DESC
                    LIMIT 1
                    """,
                    new { Currency = currency },
                    transaction,
                    cancellationToken: cancellationToken));
        }
        // A manual override only applies to foreign-currency invoices; the live rate is always kept alongside it.
        var isManual = fxRateOverride is > 0 && !string.Equals(currency, "PHP", StringComparison.OrdinalIgnoreCase);
        decimal? fxRateUsed = isManual ? fxRateOverride : fxRateLive;
        long? phpEquivalentTotal = fxRateUsed is { } rate
            ? (long)Math.Round(amount * rate * 100, MidpointRounding.AwayFromZero)
            : null;

        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE invoices
                SET client_id = @ClientId, currency = @Currency, tax_rate = @TaxRate, discount_amount = @DiscountAmount,
                    due_date = @DueDate, notes = @Notes, subtotal = @Subtotal, tax_amount = @TaxAmount,
                    amount = @Amount, outstanding_balance = @Amount,
                    fx_rate_used = @FxRateUsed, fx_rate_source = @FxRateSource, fx_rate_live = @FxRateLive, php_equivalent_total = @PhpEquivalentTotal,
                    updated_at = @UpdatedAt
                WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false AND status = 'draft'
                """,
                new
                {
                    ClientId = clientId,
                    Currency = currency,
                    TaxRate = taxRate,
                    DiscountAmount = discountAmount,
                    DueDate = dueDate,
                    Notes = notes,
                    Subtotal = subtotal,
                    TaxAmount = taxAmount,
                    Amount = amount,
                    FxRateUsed = fxRateUsed,
                    FxRateSource = fxRateUsed is null ? null : isManual ? "manual" : "live",
                    FxRateLive = fxRateLive,
                    PhpEquivalentTotal = phpEquivalentTotal,
                    UpdatedAt = now,
                    Id = id,
                    TenantId = tenantId
                },
                transaction,
                cancellationToken: cancellationToken));

        if (affected == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await connection.ExecuteAsync(
            new CommandDefinition(
                "DELETE FROM invoice_line_items WHERE invoice_id = @Id",
                new { Id = id },
                transaction,
                cancellationToken: cancellationToken));

        foreach (var line in lines)
        {
            var lineAmount = line.Quantity * line.UnitPrice;
            await connection.ExecuteAsync(
                new CommandDefinition(
                    """
                    INSERT INTO invoice_line_items (id, invoice_id, tenant_id, description, quantity, unit_price, amount, created_at, updated_at)
                    VALUES (@Id, @InvoiceId, @TenantId, @Description, @Quantity, @UnitPrice, @Amount, @CreatedAt, @UpdatedAt)
                    """,
                    new
                    {
                        Id = line.Id == default ? Guid.NewGuid() : line.Id,
                        InvoiceId = id,
                        TenantId = tenantId,
                        line.Description,
                        line.Quantity,
                        line.UnitPrice,
                        Amount = lineAmount,
                        CreatedAt = now,
                        UpdatedAt = now
                    },
                    transaction,
                    cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task SoftDeleteAsync(Guid id, Guid tenantId, Guid deletedBy, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        var now = DateTimeOffset.UtcNow;

        var affected = await connection.ExecuteAsync(
            """
            UPDATE invoices
            SET is_deleted = true, deleted_at = @DeletedAt, updated_at = @UpdatedAt
            WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
            """,
            new { Id = id, TenantId = tenantId, DeletedAt = now, UpdatedAt = now },
            transaction);

        if (affected == 0)
        {
            transaction.Rollback();
            return;
        }

        transaction.Commit();
    }

    public async Task<IEnumerable<Invoice>> GetDueForReminderAsync(Guid tenantId, int daysOffset, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        return await connection.QueryAsync<Invoice>(
            new CommandDefinition(
                """
                SELECT * FROM invoices
                WHERE tenant_id = @TenantId
                  AND is_deleted = false
                  AND reminders_disabled = false
                  AND status IN ('sent', 'viewed', 'overdue')
                  AND due_date::date = (CURRENT_DATE - @DaysOffset)
                """,
                new { TenantId = tenantId, DaysOffset = daysOffset },
                cancellationToken: cancellationToken));
    }

    public async Task<bool> SetRemindersDisabledAsync(Guid id, Guid tenantId, bool remindersDisabled, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE invoices
                SET reminders_disabled = @RemindersDisabled, updated_at = NOW()
                WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
                """,
                new { Id = id, TenantId = tenantId, RemindersDisabled = remindersDisabled },
                cancellationToken: cancellationToken));

        return affected > 0;
    }
}
