using Coeurva.Api.Infrastructure;
using System.Security.Claims;
using Coeurva.Api.Authorization;
using Coeurva.Api.DTOs.Recurring;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("api/recurring")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class RecurringController(
    IRecurringScheduleRepository recurringScheduleRepository,
    IInvoiceRepository invoiceRepository,
    IAuditService auditService,
    ITenantContext tenantContext,
    Infrastructure.DapperContext dapperContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var schedules = await recurringScheduleRepository.GetAllAsync(tenantId, cancellationToken);

        var responses = new List<RecurringScheduleResponse>();
        foreach (var schedule in schedules)
        {
            var clientName = await GetInvoiceClientNameAsync(schedule.TemplateInvoiceId, tenantId, cancellationToken);
            responses.Add(MapToResponse(schedule, clientName));
        }

        return Ok(responses);
    }

    [HttpPost]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    [Idempotent]
    public async Task<IActionResult> Create(
        [FromBody] CreateRecurringScheduleRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var invoice = await invoiceRepository.GetByIdAsync(request.TemplateInvoiceId, tenantId, cancellationToken);
        if (invoice is null) return NotFound(new { error = "Template invoice not found." });

        var schedule = new RecurringSchedule
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            TemplateInvoiceId = request.TemplateInvoiceId,
            Frequency = request.Frequency,
            NextRunDate = request.NextRunDate,
            Status = "active"
        };

        var created = await recurringScheduleRepository.InsertAsync(schedule, cancellationToken);

        await auditService.LogAsync(new AuditEntry(
            Action:        "recurring_schedule.created",
            EntityType:    "RecurringSchedule",
            EntityId:      created.Id,
            AfterSnapshot: new { created.TemplateInvoiceId, created.Frequency, created.NextRunDate }
        ), cancellationToken);

        var clientName = await GetInvoiceClientNameAsync(created.TemplateInvoiceId, tenantId, cancellationToken);
        return CreatedAtAction(nameof(GetAll), MapToResponse(created, clientName));
    }

    [HttpPatch("{id:guid}")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Update(
        Guid id,
        [FromBody] UpdateRecurringScheduleRequest request,
        CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var existing = await recurringScheduleRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (existing is null) return NotFound();

        var before = new { existing.Status, existing.Frequency };

        var success = await recurringScheduleRepository.UpdateAsync(id, tenantId, request.Status, request.Frequency, cancellationToken);
        if (!success) return NotFound();

        await auditService.LogAsync(new AuditEntry(
            Action:         "recurring_schedule.updated",
            EntityType:     "RecurringSchedule",
            EntityId:       id,
            BeforeSnapshot: before,
            AfterSnapshot:  new { request.Status, request.Frequency }
        ), cancellationToken);

        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.AccountantOrAbove)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId)
            return Unauthorized();

        var sub = User.FindFirstValue(ClaimTypes.NameIdentifier)
               ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(sub, out var userId))
            return Unauthorized();

        var existing = await recurringScheduleRepository.GetByIdAsync(id, tenantId, cancellationToken);
        if (existing is null) return NotFound();

        var success = await recurringScheduleRepository.SoftDeleteAsync(id, tenantId, userId, cancellationToken);
        if (!success) return NotFound();

        await auditService.LogAsync(new AuditEntry(
            Action:     "recurring_schedule.deleted",
            EntityType: "RecurringSchedule",
            EntityId:   id
        ), cancellationToken);

        return NoContent();
    }

    private async Task<string?> GetInvoiceClientNameAsync(Guid templateInvoiceId, Guid tenantId, CancellationToken cancellationToken)
    {
        var invoice = await invoiceRepository.GetByIdAsync(templateInvoiceId, tenantId, cancellationToken);
        if (invoice?.ClientId is not { } clientId) return null;

        using var connection = dapperContext.CreateConnection();
        var contact = await connection.QuerySingleOrDefaultAsync(
            new CommandDefinition(
                "SELECT first_name, last_name FROM contacts WHERE id = @Id AND tenant_id = @TenantId",
                new { Id = clientId, TenantId = tenantId },
                cancellationToken: cancellationToken));

        if (contact is null) return null;
        return $"{contact.first_name} {contact.last_name}".Trim();
    }

    private static RecurringScheduleResponse MapToResponse(RecurringSchedule schedule, string? clientName) => new(
        schedule.Id,
        schedule.TemplateInvoiceId,
        clientName,
        schedule.Frequency,
        schedule.NextRunDate,
        schedule.Status,
        schedule.CreatedAt);
}
