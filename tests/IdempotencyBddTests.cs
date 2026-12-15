using System.Collections.Concurrent;
using System.Reflection;
using Coeurva.Api.Controllers;
using Coeurva.Api.Entities;
using Coeurva.Api.Infrastructure;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Idempotency-Key support for money-creating POST endpoints (CRVA-87).
///   Scenario: The same key + same payload twice creates one record and replays the same response
///   Scenario: Concurrent duplicates create one record
///   Scenario: Reusing a key with a different payload is rejected (422)
///   Scenario: An in-flight duplicate gets 409
///   Scenario: A failed request releases the key so it can be retried
///   Scenario: Requests without the header behave as before
///   Scenario: The money-creating endpoints opt in
/// </summary>
public class IdempotencyBddTests
{
    private static readonly Guid TenantA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid TenantB = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    // ── Fakes ─────────────────────────────────────────────────────────────────

    private sealed class InMemoryStore : IIdempotencyStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<(Guid, string, string), (string Hash, int? Status, string? Body)> _rows = [];
        public int Count { get { lock (_gate) return _rows.Count; } }

        public Task<IdempotencyClaim> TryClaimAsync(Guid tenantId, string key, string endpoint, string requestHash, CancellationToken ct)
        {
            lock (_gate)
            {
                var id = (tenantId, key, endpoint);
                if (!_rows.TryGetValue(id, out var row))
                {
                    _rows[id] = (requestHash, null, null);
                    return Task.FromResult(new IdempotencyClaim(IdempotencyClaimOutcome.Claimed));
                }
                if (row.Hash != requestHash) return Task.FromResult(new IdempotencyClaim(IdempotencyClaimOutcome.Mismatch));
                return Task.FromResult(row.Status is { } s
                    ? new IdempotencyClaim(IdempotencyClaimOutcome.Replay, s, row.Body)
                    : new IdempotencyClaim(IdempotencyClaimOutcome.InFlight));
            }
        }

        public Task CompleteAsync(Guid tenantId, string key, string endpoint, int responseStatus, string? responseBody, CancellationToken ct)
        {
            lock (_gate) _rows[(tenantId, key, endpoint)] = (_rows[(tenantId, key, endpoint)].Hash, responseStatus, responseBody);
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(Guid tenantId, string key, string endpoint, CancellationToken ct)
        {
            lock (_gate)
            {
                if (_rows.TryGetValue((tenantId, key, endpoint), out var row) && row.Status is null)
                    _rows.Remove((tenantId, key, endpoint));
            }
            return Task.CompletedTask;
        }
    }

    private sealed class StubTenantContext(Guid? tenantId) : ITenantContext
    {
        public Tenant? Tenant => tenantId.HasValue ? new Tenant { Id = tenantId.Value, Name = "T", Slug = "t" } : null;
        public Guid? TenantId => tenantId;
        public bool HasTenant => tenantId.HasValue;
        public Guid? ActiveSubAccountId => null;
        public void SetTenant(Tenant t) { }
        public void SetSubAccountId(Guid? id) { }
    }

    private sealed record CreateRequest(string Name, decimal Amount);

    private static IdempotencyFilter BuildFilter(IIdempotencyStore store, Guid? tenant = null) =>
        new(store, new StubTenantContext(tenant ?? TenantA), Options.Create(new Microsoft.AspNetCore.Mvc.JsonOptions()));

    private static ActionExecutingContext Executing(string? key, CreateRequest body)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = "POST";
        if (key is not null) http.Request.Headers[IdempotencyFilter.HeaderName] = key;
        var action = new ActionContext(http, new RouteData(), new ActionDescriptor
        {
            AttributeRouteInfo = new Microsoft.AspNetCore.Mvc.Routing.AttributeRouteInfo { Template = "invoices" }
        });
        return new ActionExecutingContext(action, [], new Dictionary<string, object?> { ["request"] = body, ["cancellationToken"] = CancellationToken.None }, new object());
    }

    /// <summary>Runs the filter around a fake action that "creates a record" and returns 201 with its id.</summary>
    private static async Task<IActionResult?> Run(IdempotencyFilter filter, ActionExecutingContext ctx, Action onCreate, Func<IActionResult>? result = null)
    {
        await filter.OnActionExecutionAsync(ctx, () =>
        {
            onCreate();
            var executed = new ActionExecutedContext(ctx, [], new object())
            {
                Result = result?.Invoke() ?? new ObjectResult(new { id = "inv-1", number = "INV-0001" }) { StatusCode = 201 }
            };
            return Task.FromResult(executed);
        });
        return ctx.Result; // set only when the filter short-circuited
    }

    private static string? BodyOf(IActionResult r) => r switch
    {
        ContentResult c => c.Content,
        ObjectResult o => System.Text.Json.JsonSerializer.Serialize(o.Value),
        _ => null,
    };

    // ── Scenarios ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task SameKey_SamePayload_Twice_CreatesOneRecord_AndReplaysSameResponse()
    {
        var store = new InMemoryStore();
        var filter = BuildFilter(store);
        var created = 0;

        var first = await Run(filter, Executing("key-1", new("Acme", 100m)), () => created++);
        var second = await Run(filter, Executing("key-1", new("Acme", 100m)), () => created++);

        Assert.Null(first);                       // first request executed normally
        Assert.Equal(1, created);                 // the action ran exactly once
        var replay = Assert.IsType<ContentResult>(second);
        Assert.Equal(201, replay.StatusCode);     // same status as the original
        Assert.Contains("INV-0001", replay.Content); // same body as the original
    }

    [Fact]
    public async Task ConcurrentDuplicates_CreateOneRecord()
    {
        var store = new InMemoryStore();
        var filter = BuildFilter(store);
        var created = 0;
        var gate = new TaskCompletionSource();

        async Task<IActionResult?> Attempt()
        {
            var ctx = Executing("key-race", new("Acme", 100m));
            await filter.OnActionExecutionAsync(ctx, async () =>
            {
                Interlocked.Increment(ref created);
                await gate.Task; // hold the first request in flight while the others arrive
                return new ActionExecutedContext(ctx, [], new object()) { Result = new ObjectResult(new { id = "x" }) { StatusCode = 201 } };
            });
            return ctx.Result;
        }

        var tasks = Enumerable.Range(0, 5).Select(_ => Task.Run(Attempt)).ToList();
        await Task.Delay(100);
        gate.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, created);
        Assert.Equal(4, results.Count(r => r is ObjectResult { StatusCode: 409 }));
    }

    [Fact]
    public async Task SameKey_DifferentPayload_IsRejectedWith422()
    {
        var store = new InMemoryStore();
        var filter = BuildFilter(store);
        var created = 0;

        await Run(filter, Executing("key-2", new("Acme", 100m)), () => created++);
        var second = await Run(filter, Executing("key-2", new("Acme", 999m)), () => created++);

        Assert.Equal(1, created);
        Assert.Equal(422, Assert.IsType<ObjectResult>(second).StatusCode);
    }

    [Fact]
    public async Task InFlightDuplicate_Gets409()
    {
        var store = new InMemoryStore();
        var filter = BuildFilter(store);
        var hold = new TaskCompletionSource();
        var firstCtx = Executing("key-3", new("Acme", 100m));
        var first = filter.OnActionExecutionAsync(firstCtx, async () =>
        {
            await hold.Task;
            return new ActionExecutedContext(firstCtx, [], new object()) { Result = new ObjectResult(new { }) { StatusCode = 201 } };
        });
        await Task.Delay(50);
        var dup = Executing("key-3", new("Acme", 100m));
        await filter.OnActionExecutionAsync(dup, () => throw new InvalidOperationException("must not run"));
        hold.SetResult();
        await first;

        Assert.Equal(409, Assert.IsType<ObjectResult>(dup.Result).StatusCode);
    }

    [Fact]
    public async Task FailedRequest_ReleasesKey_SoRetryWithSameKeyRuns()
    {
        var store = new InMemoryStore();
        var filter = BuildFilter(store);
        var created = 0;

        await Run(filter, Executing("key-4", new("Acme", 100m)), () => { }, () => new BadRequestObjectResult(new { error = "nope" }));
        Assert.Equal(0, store.Count); // claim released

        var retry = await Run(filter, Executing("key-4", new("Acme", 100m)), () => created++);
        Assert.Null(retry);
        Assert.Equal(1, created);
    }

    [Fact]
    public async Task ThrowingAction_ReleasesKey()
    {
        var store = new InMemoryStore();
        var filter = BuildFilter(store);
        var ctx = Executing("key-5", new("Acme", 100m));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            filter.OnActionExecutionAsync(ctx, () => throw new InvalidOperationException("boom")));

        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task NoHeader_ActionRunsEveryTime_AndNothingIsStored()
    {
        var store = new InMemoryStore();
        var filter = BuildFilter(store);
        var created = 0;

        await Run(filter, Executing(null, new("Acme", 100m)), () => created++);
        await Run(filter, Executing(null, new("Acme", 100m)), () => created++);

        Assert.Equal(2, created);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task SameKey_IsScopedPerTenant()
    {
        var store = new InMemoryStore();
        var created = 0;

        await Run(BuildFilter(store, TenantA), Executing("shared-key", new("Acme", 100m)), () => created++);
        var other = await Run(BuildFilter(store, TenantB), Executing("shared-key", new("Acme", 100m)), () => created++);

        Assert.Null(other);
        Assert.Equal(2, created);
    }

    [Fact]
    public async Task OverlongKey_IsRejectedWith400()
    {
        var filter = BuildFilter(new InMemoryStore());
        var result = await Run(filter, Executing(new string('k', 300), new("Acme", 1m)), () => throw new InvalidOperationException("must not run"));
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Theory]
    [InlineData(typeof(InvoicesController), "Create")]
    [InlineData(typeof(PaymentsController), "Record")]
    [InlineData(typeof(PaymentsController), "RecordOffline")]
    [InlineData(typeof(JournalEntriesController), "Create")]
    [InlineData(typeof(RecurringController), "Create")]
    public void MoneyCreatingEndpoints_OptInToIdempotency(Type controller, string action)
    {
        var method = controller.GetMethod(action, BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(method);
        Assert.NotNull(method!.GetCustomAttribute<IdempotentAttribute>());
    }
}
