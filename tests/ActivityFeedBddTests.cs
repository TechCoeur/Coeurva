using System.Reflection;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.DTOs.Dashboard;
using Coeurva.Api.Entities;
using Coeurva.Api.Repositories;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Recent Activity Feed
///
///   Scenario 1 — Feed shows 5 most recent activities
///     Given recent invoices and payments exist
///     When I view the Dashboard
///     Then 5 events show in reverse chronological order with icon, description, amount, and relative time
///
///   Scenario 2 — Clicking an activity navigates to the record
///     Given "Invoice INV-2026-0015 sent to Acme Corp" is shown
///     When I click it
///     Then I navigate to that invoice's detail page
///
///   Scenario 3 — Feed updates in real-time
///     Given I am on the Dashboard
///     When a new invoice is sent
///     Then it appears at the top of the feed within 5 seconds
/// </summary>
public class ActivityFeedBddTests
{
    // ── Fixtures ──────────────────────────────────────────────────────────────

    private static readonly Guid TenantId = Guid.Parse("aaaa0000-0000-0000-0000-000000000001");

    private static readonly DateTimeOffset T0 = new(2026, 6, 12, 10, 0, 0, TimeSpan.Zero);

    private static ActivityItemDto InvoiceItem(int minutesAgo, string invoiceNumber, string status, decimal amount = 10_000m) =>
        new(
            EventType:   $"invoice_{status}",
            Description: $"Invoice {invoiceNumber} marked {status}",
            Amount:      amount,
            Currency:    "PHP",
            EntityId:    Guid.NewGuid(),
            EntityType:  "invoice",
            CreatedAt:   T0.AddMinutes(-minutesAgo));

    private static ActivityItemDto PaymentItem(int minutesAgo, string referenceNumber, decimal amount = 5_000m) =>
        new(
            EventType:   "payment_received",
            Description: $"Payment {referenceNumber} received",
            Amount:      amount,
            Currency:    null,
            EntityId:    Guid.NewGuid(),
            EntityType:  "payment",
            CreatedAt:   T0.AddMinutes(-minutesAgo));

    // ── Stubs ─────────────────────────────────────────────────────────────────

    private sealed class StubActivityRepository(IEnumerable<ActivityItemDto> items) : IDashboardRepository
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(0, 0, 0, 0, 0, 0, 0m));

        public Task<IEnumerable<RevenueTrendPointDto>> GetRevenueTrendAsync(Guid tenantId, int months, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<RevenueTrendPointDto>());

        public Task<IEnumerable<ActivityItemDto>> GetActivityAsync(Guid tenantId, int limit, CancellationToken ct = default)
            => Task.FromResult(items.Take(limit));

        public Task<IEnumerable<OverdueAlertDto>> GetOverdueAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<OverdueAlertDto>());
    }

    private sealed class LiveActivityRepository(Func<IEnumerable<ActivityItemDto>> factory) : IDashboardRepository
    {
        public Task<DashboardSummaryDto> GetSummaryAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(new DashboardSummaryDto(0, 0, 0, 0, 0, 0, 0m));

        public Task<IEnumerable<RevenueTrendPointDto>> GetRevenueTrendAsync(Guid tenantId, int months, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<RevenueTrendPointDto>());

        public Task<IEnumerable<ActivityItemDto>> GetActivityAsync(Guid tenantId, int limit, CancellationToken ct = default)
            => Task.FromResult(factory().Take(limit));

        public Task<IEnumerable<OverdueAlertDto>> GetOverdueAsync(Guid tenantId, CancellationToken ct = default)
            => Task.FromResult(Enumerable.Empty<OverdueAlertDto>());
    }

    private sealed class StubTenantContext(Guid? tenantId = null) : ITenantContext
    {
        public Tenant? Tenant             => tenantId.HasValue ? new Tenant { Id = tenantId.Value, Name = "Test", Slug = "test" } : null;
        public Guid?   TenantId           => tenantId;
        public bool    HasTenant          => tenantId.HasValue;
        public Guid?   ActiveSubAccountId => null;
        public void    SetTenant(Tenant t) { }
        public void    SetSubAccountId(Guid? id) { }
    }

    private static DashboardController BuildController(IDashboardRepository repo, Guid? tenantId = null)
    {
        var controller = new DashboardController(repo, new StubTenantContext(tenantId ?? TenantId));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };
        return controller;
    }

    private static string RepoSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "backend", "Repositories", "DashboardRepository.cs"));
        return File.ReadAllText(path);
    }

    private static string ControllerSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "backend", "Controllers", "DashboardController.cs"));
        return File.ReadAllText(path);
    }

    private static string FeedSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "frontend", "src", "components", "dashboard", "ActivityFeed.tsx"));
        return File.ReadAllText(path);
    }

    private static string ItemSource()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..",
            "frontend", "src", "components", "dashboard", "ActivityItem.tsx"));
        return File.ReadAllText(path);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 1 — Feed shows 5 most recent activities
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given 7 mixed invoice/payment events,
    /// When GET /api/dashboard/activity?limit=5 is called,
    /// Then exactly 5 items are returned.
    /// </summary>
    [Fact]
    public async Task Scenario1_GetActivity_ReturnsAtMostLimitItems()
    {
        var sevenItems = new[]
        {
            InvoiceItem(1,  "INV-001", "paid"),
            PaymentItem(2,  "PAY-001"),
            InvoiceItem(3,  "INV-002", "sent"),
            PaymentItem(4,  "PAY-002"),
            InvoiceItem(5,  "INV-003", "overdue"),
            PaymentItem(6,  "PAY-003"),
            InvoiceItem(7,  "INV-004", "paid"),
        };

        var repo = new StubActivityRepository(sevenItems);
        var result = (OkObjectResult)await BuildController(repo).GetActivity(5, CancellationToken.None);
        var items = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(result.Value).ToList();

        Assert.Equal(5, items.Count);
    }

    /// <summary>
    /// Given items seeded with distinct CreatedAt timestamps,
    /// When GetActivity is called,
    /// Then items arrive newest-first (DESC order).
    /// </summary>
    [Fact]
    public async Task Scenario1_GetActivity_ItemsAreInReverseChronologicalOrder()
    {
        // Seed in newest-first order, matching what the SQL ORDER BY created_at DESC returns.
        var items = new[]
        {
            PaymentItem(1,  "PAY-001"),   // newest
            InvoiceItem(5,  "INV-002", "paid"),
            InvoiceItem(10, "INV-001", "sent"),  // oldest
        };

        var repo = new StubActivityRepository(items);
        var result = (OkObjectResult)await BuildController(repo).GetActivity(5, CancellationToken.None);
        var returned = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(result.Value).ToList();

        Assert.True(returned[0].CreatedAt >= returned[1].CreatedAt, "First item must be newer than second");
        Assert.True(returned[1].CreatedAt >= returned[2].CreatedAt, "Second item must be newer than third");
    }

    /// <summary>Each ActivityItemDto carries all fields the frontend needs to render a row.</summary>
    [Fact]
    public async Task Scenario1_GetActivity_EachItemHasAllRequiredFields()
    {
        var invoiceId = Guid.NewGuid();
        var item = new ActivityItemDto(
            EventType:   "invoice_sent",
            Description: "Invoice INV-2026-0015 marked sent",
            Amount:      15_000m,
            Currency:    "PHP",
            EntityId:    invoiceId,
            EntityType:  "invoice",
            CreatedAt:   T0);

        var repo = new StubActivityRepository([item]);
        var result = (OkObjectResult)await BuildController(repo).GetActivity(5, CancellationToken.None);
        var returned = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(result.Value).Single();

        Assert.Equal("invoice_sent",                          returned.EventType);
        Assert.Equal("Invoice INV-2026-0015 marked sent",     returned.Description);
        Assert.Equal(15_000m,                                 returned.Amount);
        Assert.Equal("PHP",                                   returned.Currency);
        Assert.Equal(invoiceId,                               returned.EntityId);
        Assert.Equal("invoice",                               returned.EntityType);
        Assert.Equal(T0,                                      returned.CreatedAt);
    }

    /// <summary>Payment items carry entity_type "payment" so the frontend routes to /payments/{id}.</summary>
    [Fact]
    public async Task Scenario1_GetActivity_PaymentItemsHavePaymentEntityType()
    {
        var paymentId = Guid.NewGuid();
        var item = new ActivityItemDto(
            EventType:   "payment_received",
            Description: "Payment PAY-001 received",
            Amount:      5_000m,
            Currency:    null,
            EntityId:    paymentId,
            EntityType:  "payment",
            CreatedAt:   T0);

        var repo = new StubActivityRepository([item]);
        var result = (OkObjectResult)await BuildController(repo).GetActivity(5, CancellationToken.None);
        var returned = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(result.Value).Single();

        Assert.Equal("payment", returned.EntityType);
        Assert.Equal(paymentId, returned.EntityId);
    }

    /// <summary>The SQL uses UNION ALL so both invoice events and payment events appear.</summary>
    [Fact]
    public void Scenario1_RepositoryQuery_UsesUnionAll()
    {
        Assert.Contains("UNION ALL", RepoSource());
    }

    /// <summary>Results are ordered by created_at DESC so the newest event is first.</summary>
    [Fact]
    public void Scenario1_RepositoryQuery_OrdersByCreatedAtDesc()
    {
        Assert.Contains("ORDER BY created_at DESC", RepoSource());
    }

    /// <summary>The query is paginated with LIMIT @Limit to avoid unbounded result sets.</summary>
    [Fact]
    public void Scenario1_RepositoryQuery_AppliesLimitParam()
    {
        Assert.Contains("LIMIT @Limit", RepoSource());
    }

    /// <summary>Invoice leg of the UNION queries the invoices table with tenant scoping.</summary>
    [Fact]
    public void Scenario1_RepositoryQuery_IncludesInvoiceLeg()
    {
        var src = RepoSource();
        Assert.Contains("FROM invoices", src);
        Assert.Contains("invoice_number", src);
    }

    /// <summary>Payment leg of the UNION queries the payments table with tenant scoping.</summary>
    [Fact]
    public void Scenario1_RepositoryQuery_IncludesPaymentLeg()
    {
        var src = RepoSource();
        Assert.Contains("FROM payments", src);
        Assert.Contains("reference_number", src);
        Assert.Contains("paid_at", src);
    }

    /// <summary>Soft-deleted records are excluded from both legs of the UNION.</summary>
    [Fact]
    public void Scenario1_RepositoryQuery_ExcludesSoftDeletedRows()
    {
        var src = RepoSource();
        // GetActivityAsync has two legs, each with is_deleted = false
        var occurrences = src.Split("GetActivityAsync")[1].Split("is_deleted = false").Length - 1;
        Assert.True(occurrences >= 2, $"Expected >= 2 is_deleted guards in GetActivityAsync; found {occurrences}");
    }

    /// <summary>Both legs must be scoped to @TenantId — no cross-tenant leakage.</summary>
    [Fact]
    public void Scenario1_RepositoryQuery_ScopedToTenantId()
    {
        var src = RepoSource();
        // Count @TenantId after the GetActivityAsync method signature
        var afterMethod = src.Split("GetActivityAsync")[1];
        var count = afterMethod.Split("@TenantId").Length - 1;
        Assert.True(count >= 2, $"Expected at least 2 @TenantId params in GetActivityAsync; found {count}");
    }

    /// <summary>Frontend: the feed renders 5 skeleton rows while loading.</summary>
    [Fact]
    public void Scenario1_FrontendFeed_HasSkeletonLoadingState()
    {
        var src = FeedSource();
        Assert.Contains("length: 5", src);
        Assert.Contains("SkeletonRow", src);
    }

    /// <summary>Frontend: the feed fetches /api/dashboard/activity?limit=5.</summary>
    [Fact]
    public void Scenario1_FrontendFeed_FetchesActivityEndpointWithLimit5()
    {
        Assert.Contains("/api/dashboard/activity?limit=5", FeedSource());
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 2 — Clicking an activity navigates to the record
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given an invoice activity item with a known entityId,
    /// When the backend returns it,
    /// Then entityType is "invoice" so the frontend can build /invoices/{entityId}.
    /// </summary>
    [Fact]
    public async Task Scenario2_InvoiceActivityItem_HasInvoiceEntityType()
    {
        var invoiceId = Guid.Parse("11110000-0000-0000-0000-000000000015");
        var item = InvoiceItem(2, "INV-2026-0015", "sent") with { EntityId = invoiceId };

        var repo = new StubActivityRepository([item]);
        var result = (OkObjectResult)await BuildController(repo).GetActivity(5, CancellationToken.None);
        var returned = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(result.Value).Single();

        Assert.Equal("invoice",  returned.EntityType);
        Assert.Equal(invoiceId,  returned.EntityId);
    }

    /// <summary>
    /// Given a payment activity item,
    /// When the backend returns it,
    /// Then entityType is "payment" so the frontend can build /payments/{entityId}.
    /// </summary>
    [Fact]
    public async Task Scenario2_PaymentActivityItem_HasPaymentEntityType()
    {
        var paymentId = Guid.Parse("22220000-0000-0000-0000-000000000042");
        var item = PaymentItem(3, "PAY-2026-0042") with { EntityId = paymentId };

        var repo = new StubActivityRepository([item]);
        var result = (OkObjectResult)await BuildController(repo).GetActivity(5, CancellationToken.None);
        var returned = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(result.Value).Single();

        Assert.Equal("payment", returned.EntityType);
        Assert.Equal(paymentId, returned.EntityId);
    }

    /// <summary>
    /// Given no tenant on the context,
    /// When GET /api/dashboard/activity is called,
    /// Then 401 Unauthorized is returned — not a 500 or cross-tenant data leak.
    /// </summary>
    [Fact]
    public async Task Scenario2_NullTenantId_Returns401()
    {
        var repo = new StubActivityRepository([]);
        var controller = new DashboardController(repo, new StubTenantContext(tenantId: null));
        controller.ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() };

        var result = await controller.GetActivity(5, CancellationToken.None);

        Assert.IsType<UnauthorizedResult>(result);
    }

    /// <summary>
    /// Limit values outside 1–50 are clamped to 5 rather than forwarded to the DB.
    /// A malicious caller sending limit=10000 must not receive 10000 rows.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(51)]
    [InlineData(-1)]
    [InlineData(999)]
    public async Task Scenario2_OutOfRangeLimit_IsClampedTo5(int badLimit)
    {
        var items = Enumerable.Range(0, 10).Select(i => InvoiceItem(i, $"INV-{i:D3}", "sent")).ToArray();
        var repo = new StubActivityRepository(items);
        var result = (OkObjectResult)await BuildController(repo).GetActivity(badLimit, CancellationToken.None);

        // The clamped limit (5) is passed to the repository, which in the stub means Take(5).
        var returned = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(result.Value).ToList();
        Assert.True(returned.Count <= 5, $"Expected <= 5 items after clamping bad limit={badLimit}; got {returned.Count}");
    }

    /// <summary>Frontend ActivityItem routes invoices to /invoices/{id}.</summary>
    [Fact]
    public void Scenario2_FrontendItem_RoutesInvoicesToInvoicesPath()
    {
        var src = ItemSource();
        Assert.Contains("/invoices/${item.entityId}", src);
    }

    /// <summary>Frontend ActivityItem routes payments to /payments/{id}.</summary>
    [Fact]
    public void Scenario2_FrontendItem_RoutesPaymentsToPaymentsPath()
    {
        Assert.Contains("/payments/${item.entityId}", ItemSource());
    }

    /// <summary>Frontend ActivityItem wraps the full row in a React Router Link.</summary>
    [Fact]
    public void Scenario2_FrontendItem_UsesReactRouterLink()
    {
        var src = ItemSource();
        Assert.Contains("from 'react-router-dom'", src);
        Assert.Contains("<Link", src);
    }

    /// <summary>Frontend ActivityItem applies a hover highlight style.</summary>
    [Fact]
    public void Scenario2_FrontendItem_HasHoverHighlight()
    {
        var src = ItemSource();
        // onMouseEnter sets a background — the exact colour doesn't matter but the pattern must exist
        Assert.Contains("onMouseEnter", src);
        Assert.Contains("onMouseLeave", src);
    }

    // ═════════════════════════════════════════════════════════════════════════
    // Scenario 3 — Feed updates in real-time
    // ═════════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Given a repository that returns a fresh list each call,
    /// When GetActivity is called twice (simulating a Realtime-triggered re-fetch),
    /// Then the second response includes the newly added invoice at the top.
    /// </summary>
    [Fact]
    public async Task Scenario3_SecondRequest_ReflectsNewInvoiceAtTop()
    {
        var original = new[] { InvoiceItem(10, "INV-001", "sent") };
        var newItem  = InvoiceItem(0, "INV-002", "sent");
        var updated  = new[] { newItem, original[0] };

        int call = 0;
        var repo = new LiveActivityRepository(() => call++ == 0 ? original : updated);
        var controller = BuildController(repo);

        // First call — original list
        var r1 = (OkObjectResult)await controller.GetActivity(5, CancellationToken.None);
        var list1 = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(r1.Value).ToList();
        Assert.Single(list1);

        // Second call — Realtime triggered re-fetch
        var r2 = (OkObjectResult)await controller.GetActivity(5, CancellationToken.None);
        var list2 = Assert.IsAssignableFrom<IEnumerable<ActivityItemDto>>(r2.Value).ToList();
        Assert.Equal(2, list2.Count);
        Assert.Equal(newItem.Description, list2[0].Description);
    }

    /// <summary>The controller must not carry [ResponseCache] — caching breaks real-time updates.</summary>
    [Fact]
    public void Scenario3_GetActivity_HasNoResponseCacheAttribute()
    {
        var method = typeof(DashboardController)
            .GetMethod("GetActivity", BindingFlags.Public | BindingFlags.Instance);

        Assert.NotNull(method);
        Assert.Empty(method!.GetCustomAttributes<ResponseCacheAttribute>(inherit: false));
    }

    /// <summary>Frontend subscribes to postgres_changes on invoices for the activity feed.</summary>
    [Fact]
    public void Scenario3_FrontendFeed_SubscribesToInvoicesTable()
    {
        var src = FeedSource();
        Assert.Contains("table: 'invoices'",  src);
        Assert.Contains("postgres_changes",   src);
    }

    /// <summary>Frontend subscribes to postgres_changes on payments for the activity feed.</summary>
    [Fact]
    public void Scenario3_FrontendFeed_SubscribesToPaymentsTable()
    {
        Assert.Contains("table: 'payments'", FeedSource());
    }

    /// <summary>
    /// Frontend subscription callback calls fetchActivity — the function name must appear
    /// in the Realtime handler body, proving a re-fetch is wired up on each event.
    /// </summary>
    [Fact]
    public void Scenario3_FrontendFeed_RealtimeHandlerCallsFetchActivity()
    {
        var src = FeedSource();
        // The handler block: () => fetchActivity()
        Assert.Contains("fetchActivity", src);
        // Both tables share the same re-fetch function (appears in two .on() handlers)
        var count = src.Split("fetchActivity").Length - 1;
        Assert.True(count >= 3, $"Expected fetchActivity referenced at least 3 times (definition + 2 handlers); found {count}");
    }

    /// <summary>Frontend cleans up the Realtime channel on unmount to avoid duplicate subscriptions.</summary>
    [Fact]
    public void Scenario3_FrontendFeed_RemovesChannelOnUnmount()
    {
        var src = FeedSource();
        Assert.Contains("removeChannel", src);
        Assert.Contains("return () =>", src);
    }
}
