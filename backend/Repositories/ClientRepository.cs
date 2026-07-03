using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Dapper;

namespace Coeurva.Api.Repositories;

public interface IClientRepository
{
    Task<(IReadOnlyList<Contact> Items, int Total)> SearchAsync(Guid tenantId, string? search, int page, int limit, CancellationToken cancellationToken = default);
    Task<Contact?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
    Task<Contact> InsertAsync(Contact contact, CancellationToken cancellationToken = default);
    Task<bool> UpdateAsync(Contact contact, CancellationToken cancellationToken = default);
    Task<bool> SoftDeleteAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default);
}

public class ClientRepository(DapperContext dapperContext, ITenantContext tenantContext, IEncryptionService encryptionService) : IClientRepository
{
    private readonly PiiMapper<Contact> _piiMapper = new(encryptionService);

    public async Task<(IReadOnlyList<Contact> Items, int Total)> SearchAsync(Guid tenantId, string? search, int page, int limit, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();

        var subAccountFilter = tenantContext.ActiveSubAccountId.HasValue
            ? "AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)"
            : string.Empty;

        var searchFilter = string.IsNullOrWhiteSpace(search)
            ? string.Empty
            : "AND (first_name ILIKE @Search OR last_name ILIKE @Search OR email ILIKE @Search)";

        var parameters = new
        {
            TenantId = tenantId,
            SubAccountId = tenantContext.ActiveSubAccountId,
            Search = string.IsNullOrWhiteSpace(search) ? null : $"%{search}%",
            Offset = (page - 1) * limit,
            Limit = limit
        };

        var total = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"""
            SELECT COUNT(*) FROM contacts
            WHERE tenant_id = @TenantId AND is_deleted = false {subAccountFilter} {searchFilter}
            """,
            parameters,
            cancellationToken: cancellationToken));

        var items = await connection.QueryAsync<Contact>(new CommandDefinition(
            $"""
            SELECT * FROM contacts
            WHERE tenant_id = @TenantId AND is_deleted = false {subAccountFilter} {searchFilter}
            ORDER BY first_name, last_name
            OFFSET @Offset LIMIT @Limit
            """,
            parameters,
            cancellationToken: cancellationToken));

        var list = items.ToList();
        foreach (var item in list)
            _piiMapper.DecryptInPlace(item);

        return (list, total);
    }

    public async Task<Contact?> GetByIdAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var contact = await connection.QuerySingleOrDefaultAsync<Contact>(
            new CommandDefinition(
                "SELECT * FROM contacts WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false",
                new { Id = id, TenantId = tenantId },
                cancellationToken: cancellationToken));

        if (contact is not null)
            _piiMapper.DecryptInPlace(contact);

        return contact;
    }

    public async Task<Contact> InsertAsync(Contact contact, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        contact.CreatedAt = now;
        contact.UpdatedAt = now;
        contact.SubAccountId = tenantContext.ActiveSubAccountId;

        var toStore = new Contact
        {
            Id = contact.Id,
            TenantId = contact.TenantId,
            SubAccountId = contact.SubAccountId,
            FirstName = contact.FirstName,
            LastName = contact.LastName,
            Email = contact.Email,
            Phone = contact.Phone,
            GovernmentId = contact.GovernmentId,
            BankAccountNumber = contact.BankAccountNumber,
            Address = contact.Address,
            Tin = contact.Tin,
            Notes = contact.Notes,
            CreatedAt = contact.CreatedAt,
            UpdatedAt = contact.UpdatedAt
        };
        _piiMapper.EncryptInPlace(toStore);

        using var connection = dapperContext.CreateConnection();
        await connection.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO contacts (
                    id, tenant_id, sub_account_id, first_name, last_name, email, phone,
                    address, tin, notes, is_deleted, created_at, updated_at)
                VALUES (
                    @Id, @TenantId, @SubAccountId, @FirstName, @LastName, @Email, @Phone,
                    @Address, @Tin, @Notes, false, @CreatedAt, @UpdatedAt)
                """,
                toStore,
                cancellationToken: cancellationToken));

        return contact;
    }

    public async Task<bool> UpdateAsync(Contact contact, CancellationToken cancellationToken = default)
    {
        var toStore = new Contact
        {
            Id = contact.Id,
            TenantId = contact.TenantId,
            FirstName = contact.FirstName,
            LastName = contact.LastName,
            Email = contact.Email,
            Phone = contact.Phone,
            Address = contact.Address,
            Tin = contact.Tin,
            Notes = contact.Notes,
            UpdatedAt = DateTime.UtcNow
        };
        _piiMapper.EncryptInPlace(toStore);

        using var connection = dapperContext.CreateConnection();
        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE contacts
                SET first_name = @FirstName, last_name = @LastName, email = @Email, phone = @Phone,
                    address = @Address, tin = @Tin, notes = @Notes, updated_at = @UpdatedAt
                WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
                """,
                toStore,
                cancellationToken: cancellationToken));

        return affected > 0;
    }

    public async Task<bool> SoftDeleteAsync(Guid id, Guid tenantId, CancellationToken cancellationToken = default)
    {
        using var connection = dapperContext.CreateConnection();
        var now = DateTimeOffset.UtcNow;
        var affected = await connection.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE contacts
                SET is_deleted = true, deleted_at = @DeletedAt, updated_at = @UpdatedAt
                WHERE id = @Id AND tenant_id = @TenantId AND is_deleted = false
                """,
                new { Id = id, TenantId = tenantId, DeletedAt = now, UpdatedAt = now },
                cancellationToken: cancellationToken));

        return affected > 0;
    }
}
