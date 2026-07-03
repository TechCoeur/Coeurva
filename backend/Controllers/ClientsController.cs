using Coeurva.Api.Authorization;
using Coeurva.Api.DTOs.Clients;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("clients")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class ClientsController(
    IClientRepository clientRepository,
    IAuditService auditService,
    ITenantContext tenantContext,
    Infrastructure.DapperContext dapperContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        page = Math.Max(page, 1);
        limit = Math.Clamp(limit, 1, 100);

        var (contacts, total) = await clientRepository.SearchAsync(tenantId, search, page, limit, cancellationToken);
        var outstandingByClient = await GetOutstandingByClientAsync(tenantId, contacts.Select(c => c.Id), cancellationToken);

        var items = contacts.Select(c => new ClientListItemResponse(
            c.Id,
            FormatName(c),
            c.Email,
            c.Phone,
            c.Tin,
            outstandingByClient.GetValueOrDefault(c.Id))).ToList();

        return Ok(new ClientListResponse(items, total, page, limit));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var contact = await clientRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (contact is null) return NotFound();

        using var connection = dapperContext.CreateConnection();
        var invoices = (await connection.QueryAsync(
            new CommandDefinition(
                """
                SELECT id, invoice_number, status, currency, amount, outstanding_balance, issued_date, due_date
                FROM invoices
                WHERE client_id = @ClientId AND tenant_id = @TenantId AND is_deleted = false
                ORDER BY issued_date DESC
                """,
                new { ClientId = id, TenantId = tenantId },
                cancellationToken: cancellationToken))).ToList();

        var invoiceHistory = invoices.Select(i => new ClientInvoiceHistoryItem(
            (Guid)i.id,
            (string)i.invoice_number,
            (string)i.status,
            (string)i.currency,
            (decimal)i.amount,
            (DateTimeOffset)i.issued_date,
            (DateTimeOffset?)i.due_date)).ToList();

        var summary = new ClientInvoiceSummary(
            invoiceHistory.Count,
            invoices.Sum(i => (decimal)i.amount),
            invoices.Where(i => (string)i.status == "paid").Sum(i => (decimal)i.amount),
            invoices.Sum(i => (decimal)i.outstanding_balance));

        return Ok(new ClientDetailResponse(
            contact.Id, FormatName(contact), contact.Email, contact.Phone, contact.Address, contact.Tin, contact.Notes,
            contact.CreatedAt, summary, invoiceHistory));
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Create([FromBody] CreateClientRequest request, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var (firstName, lastName) = SplitName(request.Name);

        var contact = new Contact
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            FirstName = firstName,
            LastName = lastName,
            Email = request.Email,
            Phone = request.Phone,
            Address = request.Address,
            Tin = request.Tin,
            Notes = request.Notes
        };

        var created = await clientRepository.InsertAsync(contact, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "client.created",
            EntityType:    "Contact",
            EntityId:      created.Id,
            AfterSnapshot: new { Name = request.Name, request.Email }
        ), cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = created.Id },
            new ClientResponse(created.Id, FormatName(created), created.Email, created.Phone, created.Address, created.Tin, created.Notes, created.CreatedAt));
    }

    [HttpPatch("{id:guid}")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateClientRequest request, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var existing = await clientRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (existing is null) return NotFound();

        if (request.Archive == true)
        {
            var archived = await clientRepository.SoftDeleteAsync(id, tenantId, cancellationToken);
            if (!archived) return NotFound();

            await auditService.LogAsync(new AuditEntry(
                Action:     "client.archived",
                EntityType: "Contact",
                EntityId:   id
            ), cancellationToken);

            return NoContent();
        }

        var (firstName, lastName) = SplitName(request.Name!);

        existing.FirstName = firstName;
        existing.LastName = lastName;
        existing.Email = request.Email;
        existing.Phone = request.Phone;
        existing.Address = request.Address;
        existing.Tin = request.Tin;
        existing.Notes = request.Notes;

        var updated = await clientRepository.UpdateAsync(existing, cancellationToken);
        if (!updated) return NotFound();

        await auditService.LogAsync(new AuditEntry(
            Action:     "client.updated",
            EntityType: "Contact",
            EntityId:   id
        ), cancellationToken);

        return NoContent();
    }

    private async Task<Dictionary<Guid, decimal>> GetOutstandingByClientAsync(Guid tenantId, IEnumerable<Guid> clientIds, CancellationToken cancellationToken)
    {
        var ids = clientIds.ToList();
        if (ids.Count == 0) return [];

        using var connection = dapperContext.CreateConnection();
        var rows = await connection.QueryAsync(
            new CommandDefinition(
                """
                SELECT client_id, SUM(outstanding_balance) AS outstanding
                FROM invoices
                WHERE tenant_id = @TenantId AND is_deleted = false AND client_id = ANY(@ClientIds)
                GROUP BY client_id
                """,
                new { TenantId = tenantId, ClientIds = ids },
                cancellationToken: cancellationToken));

        return rows.ToDictionary(r => (Guid)r.client_id, r => (decimal)r.outstanding);
    }

    private static string FormatName(Contact contact) => $"{contact.FirstName} {contact.LastName}".Trim();

    private static (string FirstName, string LastName) SplitName(string name)
    {
        var trimmed = name.Trim();
        var spaceIndex = trimmed.IndexOf(' ');
        return spaceIndex < 0
            ? (trimmed, string.Empty)
            : (trimmed[..spaceIndex], trimmed[(spaceIndex + 1)..]);
    }
}
