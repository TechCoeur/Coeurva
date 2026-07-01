using Coeurva.Api.Authorization;
using Coeurva.Api.Services;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Coeurva.Api.Controllers;

[ApiController]
[Route("clients")]
[Authorize(Policy = Policies.ViewerOrAbove)]
public class ClientsController(Infrastructure.DapperContext dapperContext, ITenantContext tenantContext) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Search([FromQuery] string? search, CancellationToken cancellationToken = default)
    {
        if (tenantContext.TenantId is not { } tenantId) return Unauthorized();
        using var connection = dapperContext.CreateConnection();
        var subAccountFilter = tenantContext.ActiveSubAccountId.HasValue
            ? "AND (sub_account_id = @SubAccountId OR sub_account_id IS NULL)" : string.Empty;
        var searchFilter = string.IsNullOrWhiteSpace(search)
            ? string.Empty
            : "AND (first_name ILIKE @Search OR last_name ILIKE @Search OR email ILIKE @Search)";
        var sql = $"""
            SELECT id, first_name, last_name, email
            FROM contacts
            WHERE tenant_id = @TenantId AND is_deleted = false {subAccountFilter} {searchFilter}
            ORDER BY first_name, last_name
            LIMIT 20
            """;
        var results = await connection.QueryAsync(new CommandDefinition(
            sql,
            new
            {
                TenantId = tenantId,
                SubAccountId = tenantContext.ActiveSubAccountId,
                Search = string.IsNullOrWhiteSpace(search) ? null : $"%{search}%"
            },
            cancellationToken: cancellationToken));

        return Ok(results.Select(r => new { id = (Guid)r.id, name = $"{r.first_name} {r.last_name}".Trim(), email = r.email }));
    }
}
