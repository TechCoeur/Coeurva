using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Coeurva.Api.Authorization;
using Coeurva.Api.Controllers;
using Coeurva.Api.Data;
using Coeurva.Api.DTOs.Team;
using Coeurva.Api.Entities;
using Coeurva.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Coeurva.Api.Tests;

/// <summary>
/// Feature: Team Member Invitation
///
///   Scenario 1 — Owner sends an invitation
///     Given I am logged in as a tenant Owner
///     When I enter a valid email, select the role "Accountant", and click "Send Invite"
///     Then an invitation email is sent within 2 minutes
///     And the invite appears in Pending Invites with status "Pending"
///     And it expires after 7 days
///
///   Scenario 2 — Invited user accepts the invitation
///     Given I received an invitation email
///     When I click the link and complete account setup
///     Then I am added to the tenant with the assigned role
///     And invitation status updates to "Accepted"
///
///   Scenario 3 — Owner cancels a pending invitation
///     Given there is a pending invitation for "boon.quitoriano@gmail.com"
///     When I click "Cancel"
///     Then the invitation is revoked
///     And clicking the invite link shows "This invitation is no longer valid"
/// </summary>
public class TeamInvitationBddTests
{
    // ── Fixed identifiers ─────────────────────────────────────────────────────

    private static readonly Guid FixedTenantId = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid OwnerId       = Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002");

    // Created fresh per-test to avoid EF tracking conflicts when tests run in parallel
    private static Tenant NewTenant() => new() { Id = FixedTenantId, Name = "Acme Corp", Slug = "acme" };

    // ── Infrastructure stubs ──────────────────────────────────────────────────

    private sealed class StubTenantContext : ITenantContext
    {
        private static readonly Tenant Fixed = new() { Id = FixedTenantId, Name = "Acme Corp", Slug = "acme" };
        public Tenant? Tenant    => Fixed;
        public Guid?   TenantId  => FixedTenantId;
        public bool    HasTenant => true;
        public void    SetTenant(Tenant tenant) { }
        public Guid?   ActiveSubAccountId => null;
        public void    SetSubAccountId(Guid? subAccountId) { }
    }

    private sealed class CapturingEmailService : IEmailService
    {
        public List<EmailMessage> Sent { get; } = [];
        public Task SendAsync(EmailMessage message, CancellationToken ct = default)
        {
            Sent.Add(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Simulates the Supabase admin user-create endpoint returning a new user,
    /// followed by the GoTrue sign-in endpoint returning a session.
    /// </summary>
    private sealed class FakeSupabaseHandler(Guid newUserId) : HttpMessageHandler
    {
        private static readonly JsonSerializerOptions Opts = new()
            { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Admin create-user
            if (request.RequestUri!.AbsolutePath.Contains("admin/users"))
            {
                var body = JsonSerializer.Serialize(new { id = newUserId }, Opts);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                });
            }

            // GoTrue sign-in
            if (request.RequestUri.Query.Contains("grant_type=password"))
            {
                var body = JsonSerializer.Serialize(new
                {
                    access_token  = "fake-access-token",
                    refresh_token = "fake-refresh-token",
                    expires_in    = 3600
                }, Opts);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json")
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    // ── Factory helpers ───────────────────────────────────────────────────────

    private static AppDbContext BuildDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options, new StubTenantContext());
        db.Tenants.Add(NewTenant()); // fresh instance each time to avoid parallel-test tracking conflicts
        db.SaveChanges();
        return db;
    }

    private static TeamController BuildTeamController(
        AppDbContext db,
        IEmailService? email = null,
        IConfiguration? config = null,
        IEmailSendGuard? sendGuard = null)
    {
        config ??= new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["APP_URL"]           = "https://app.techcoeur.com",
                ["RESEND_API_KEY"]    = "test-key",
            })
            .Build();

        var controller = new TeamController(
            db,
            new StubTenantContext(),
            new NoopAuditService(),
            email ?? new CapturingEmailService(),
            config,
            new HttpClient(),
            NullLogger<TeamController>.Instance,
            sendGuard);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim("sub", OwnerId.ToString())], "Test"))
            }
        };
        return controller;
    }

    private static JoinController BuildJoinController(
        AppDbContext db,
        HttpMessageHandler? handler = null,
        IConfiguration? config = null)
    {
        config ??= new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SUPABASE_URL"]              = "https://supabase.example",
                ["SUPABASE_ANON_KEY"]         = "anon-key",
                ["SUPABASE_SERVICE_ROLE_KEY"] = "service-role-key",
            })
            .Build();

        var httpClient = new HttpClient(handler ?? new FakeSupabaseHandler(Guid.NewGuid()));

        return new JoinController(
            db,
            config,
            httpClient,
            NullLogger<JoinController>.Instance);
    }

    private static TenantInvite SeedPendingInvite(
        AppDbContext db,
        string email = "boon.quitoriano@gmail.com",
        Role role    = Role.Staff,
        DateTime? expiresAt = null)
    {
        var invite = new TenantInvite
        {
            TenantId  = FixedTenantId,
            Email     = email,
            Role      = role,
            Token     = Guid.NewGuid(),
            Status    = "pending",
            InvitedBy = OwnerId,
            ExpiresAt = expiresAt ?? DateTime.UtcNow.AddDays(7),
        };
        db.TenantInvites.Add(invite);
        db.SaveChanges();
        return invite;
    }

    // ─────────────────────────────────────────────────────────────────────────
    // CRVA-91 — Rapid duplicate invitation requests send one email
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>Same semantics as EmailSendGuard (one send per key per window) without a database.</summary>
    private sealed class InMemoryEmailGuard : IEmailSendGuard
    {
        private readonly Dictionary<(Guid, string, string, string), DateTime> _sent = [];
        public DateTime Now { get; set; } = DateTime.UtcNow;

        public Task<bool> TryClaimAsync(Guid tenantId, string type, string entityId, string recipient, TimeSpan window, bool force = false, CancellationToken ct = default)
        {
            var key = (tenantId, type, entityId, recipient.ToLowerInvariant());
            if (!force && _sent.TryGetValue(key, out var at) && Now - at < window)
                return Task.FromResult(false);
            _sent[key] = Now;
            return Task.FromResult(true);
        }

        public Task ReleaseAsync(Guid tenantId, string type, string entityId, string recipient, CancellationToken ct = default)
        {
            _sent.Remove((tenantId, type, entityId, recipient.ToLowerInvariant()));
            return Task.CompletedTask;
        }
    }

    private sealed class FailingEmailService : IEmailService
    {
        public Task SendAsync(EmailMessage message, CancellationToken ct = default) => throw new InvalidOperationException("smtp down");
    }

    [Fact]
    public async Task Crva91_DoubleClickInvite_SendsOneEmail_AndKeepsFirstInviteValid()
    {
        using var db = BuildDb();
        var emailSvc = new CapturingEmailService();
        var controller = BuildTeamController(db, email: emailSvc, sendGuard: new InMemoryEmailGuard());

        var first  = await controller.CreateInvitation(new CreateInvitationRequest("new.hire@example.com", "accountant"), CancellationToken.None);
        var second = await controller.CreateInvitation(new CreateInvitationRequest("New.Hire@example.com", "accountant"), CancellationToken.None);

        Assert.IsType<CreatedAtActionResult>(first);
        Assert.IsType<OkObjectResult>(second);          // duplicate: no new invite, no new email
        Assert.Single(emailSvc.Sent);
        var invites = db.TenantInvites.Where(i => i.Email == "new.hire@example.com").ToList();
        Assert.Single(invites);                         // the emailed link was not cancelled by the duplicate
        Assert.Equal("pending", invites[0].Status);
    }

    [Fact]
    public async Task Crva91_InviteAgainAfterWindow_IsAnExplicitResend_AndStillWorks()
    {
        using var db = BuildDb();
        var emailSvc = new CapturingEmailService();
        var guard = new InMemoryEmailGuard();
        var controller = BuildTeamController(db, email: emailSvc, sendGuard: guard);

        await controller.CreateInvitation(new CreateInvitationRequest("new.hire@example.com", "accountant"), CancellationToken.None);
        guard.Now = guard.Now.AddMinutes(5); // user deliberately invites again later
        var again = await controller.CreateInvitation(new CreateInvitationRequest("new.hire@example.com", "accountant"), CancellationToken.None);

        Assert.IsType<CreatedAtActionResult>(again);
        Assert.Equal(2, emailSvc.Sent.Count);
    }

    [Fact]
    public async Task Crva91_FailedInviteEmail_ReleasesGuard_SoRetrySends()
    {
        using var db = BuildDb();
        var guard = new InMemoryEmailGuard();
        var failing = BuildTeamController(db, email: new FailingEmailService(), sendGuard: guard);
        await failing.CreateInvitation(new CreateInvitationRequest("new.hire@example.com", "accountant"), CancellationToken.None);

        var emailSvc = new CapturingEmailService();
        var retry = BuildTeamController(db, email: emailSvc, sendGuard: guard);
        var result = await retry.CreateInvitation(new CreateInvitationRequest("new.hire@example.com", "accountant"), CancellationToken.None);

        Assert.IsType<CreatedAtActionResult>(result);
        Assert.Single(emailSvc.Sent);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Scenario 1 — Owner sends an invitation
    // ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Scenario1_CreateInvitation_Returns201()
    {
        // Given: a tenant Owner on the Team settings page
        using var db   = BuildDb();
        var emailSvc   = new CapturingEmailService();
        var controller = BuildTeamController(db, email: emailSvc);

        // When: they submit a valid email and select "Accountant"
        var result = await controller.CreateInvitation(
            new CreateInvitationRequest("boon.quitoriano@gmail.com", "accountant"),
            CancellationToken.None);

        // Then: HTTP 201 Created is returned
        Assert.IsType<CreatedAtActionResult>(result);
    }

    [Fact]
    public async Task Scenario1_CreateInvitation_InvitePersistedAsPending()
    {
        // Given: an Owner who submits a valid invitation
        using var db   = BuildDb();
        var controller = BuildTeamController(db);

        // When: the invitation is created
        await controller.CreateInvitation(
            new CreateInvitationRequest("boon.quitoriano@gmail.com", "accountant"),
            CancellationToken.None);

        // Then: the record is stored with status "pending" in the current tenant
        var invite = db.TenantInvites.Single(i => i.Email == "boon.quitoriano@gmail.com");
        Assert.Equal("pending",   invite.Status);
        Assert.Equal(FixedTenantId, invite.TenantId);
        Assert.Equal(Role.Accountant, invite.Role);
    }

    [Fact]
    public async Task Scenario1_CreateInvitation_ExpiresAfter7Days()
    {
        // Given: an invitation created right now
        using var db   = BuildDb();
        var before     = DateTime.UtcNow;
        var controller = BuildTeamController(db);

        // When: the invitation is submitted
        await controller.CreateInvitation(
            new CreateInvitationRequest("boon.quitoriano@gmail.com", "accountant"),
            CancellationToken.None);

        // Then: ExpiresAt is approximately 7 days from now (±5 seconds tolerance)
        var invite  = db.TenantInvites.Single(i => i.Email == "boon.quitoriano@gmail.com");
        var minExp  = before.AddDays(7).AddSeconds(-5);
        var maxExp  = DateTime.UtcNow.AddDays(7).AddSeconds(5);
        Assert.InRange(invite.ExpiresAt, minExp, maxExp);
    }

    [Fact]
    public async Task Scenario1_CreateInvitation_EmailIsSentToInvitee()
    {
        // Given: an Owner inviting a new member
        using var db   = BuildDb();
        var emailSvc   = new CapturingEmailService();
        var controller = BuildTeamController(db, email: emailSvc);

        // When: the invitation is submitted
        await controller.CreateInvitation(
            new CreateInvitationRequest("boon.quitoriano@gmail.com", "accountant"),
            CancellationToken.None);

        // Then: exactly one email is sent to the invited address
        Assert.Single(emailSvc.Sent);
        Assert.Equal("boon.quitoriano@gmail.com", emailSvc.Sent[0].To);
    }

    [Fact]
    public async Task Scenario1_EmailBody_ContainsAcceptLink()
    {
        // Given: an invitation is created
        using var db   = BuildDb();
        var emailSvc   = new CapturingEmailService();
        var controller = BuildTeamController(db, email: emailSvc);

        await controller.CreateInvitation(
            new CreateInvitationRequest("boon.quitoriano@gmail.com", "accountant"),
            CancellationToken.None);

        // Then: the email body contains a /join?token= link
        var htmlBody = emailSvc.Sent[0].HtmlBody;
        Assert.Contains("/join?token=", htmlBody);
    }

    [Fact]
    public async Task Scenario1_CreateInvitation_RecordedBy_OwnerUserId()
    {
        // Given: an invitation submitted by a specific Owner
        using var db   = BuildDb();
        var controller = BuildTeamController(db);

        // When: the invitation is created
        await controller.CreateInvitation(
            new CreateInvitationRequest("boon.quitoriano@gmail.com", "staff"),
            CancellationToken.None);

        // Then: InvitedBy is set to the caller's user ID
        var invite = db.TenantInvites.Single(i => i.Email == "boon.quitoriano@gmail.com");
        Assert.Equal(OwnerId, invite.InvitedBy);
    }

    [Fact]
    public async Task Scenario1_CreateInvitation_InvalidRole_Returns400()
    {
        // Given: a request with a role name that doesn't exist
        using var db   = BuildDb();
        var controller = BuildTeamController(db);

        // When: the invitation is submitted with an invalid role
        var result = await controller.CreateInvitation(
            new CreateInvitationRequest("boon.quitoriano@gmail.com", "superadmin"),
            CancellationToken.None);

        // Then: HTTP 400 Bad Request is returned
        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Scenario1_DuplicateInvite_CancelsExistingPendingFirst()
    {
        // Given: a pending invite already exists for this email
        using var db     = BuildDb();
        var existing     = SeedPendingInvite(db, "boon.quitoriano@gmail.com");
        var controller   = BuildTeamController(db);

        // When: a second invitation is sent for the same email
        await controller.CreateInvitation(
            new CreateInvitationRequest("boon.quitoriano@gmail.com", "staff"),
            CancellationToken.None);

        // Then: the old invite is cancelled and only one pending invite remains
        var allInvites = db.TenantInvites.Where(i => i.Email == "boon.quitoriano@gmail.com").ToList();
        Assert.Equal("cancelled", allInvites.Single(i => i.Id == existing.Id).Status);
        Assert.Single(allInvites, i => i.Status == "pending");
    }

    [Fact]
    public void Scenario1_CreateInvitation_HasOwnerOnlyPolicy()
    {
        // Verify the endpoint carries the correct [Authorize] attribute
        var attr = typeof(TeamController)
            .GetMethod(nameof(TeamController.CreateInvitation))
            ?.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal(Policies.OwnerOnly, attr.Policy);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Scenario 2 — Invited user accepts the invitation
    // ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Scenario2_GetInvitationDetails_ValidToken_ReturnsDetails()
    {
        // Given: a valid pending invitation exists
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db, "boon.quitoriano@gmail.com", Role.Staff);
        var controller = BuildJoinController(db);

        // When: the invitee opens the link (GET /api/join?token=...)
        var result = await controller.GetInvitationDetails(invite.Token, CancellationToken.None);

        // Then: the invitation details are returned (email, role, tenant name)
        var ok = Assert.IsType<OkObjectResult>(result);
        var dto = Assert.IsType<JoinDetailsResponse>(ok.Value);
        Assert.Equal("boon.quitoriano@gmail.com", dto.Email);
        Assert.Equal("staff",         dto.Role);
        Assert.Equal("Acme Corp",     dto.TenantName);
    }

    [Fact]
    public async Task Scenario2_AcceptInvitation_CreatesUserRole()
    {
        // Given: a valid pending invitation
        using var db     = BuildDb();
        var newUserId    = Guid.Parse("cccccccc-0000-0000-0000-000000000003");
        var invite       = SeedPendingInvite(db, "boon.quitoriano@gmail.com", Role.Accountant);
        var controller   = BuildJoinController(db, new FakeSupabaseHandler(newUserId));

        // When: the invitee submits the accept form
        var result = await controller.AcceptInvitation(
            new AcceptInvitationRequest(invite.Token, "Password123!", "Jane Smith"),
            CancellationToken.None);

        // Then: the new user is added to the tenant with the correct role
        var userRole = db.UserRoles.SingleOrDefault(r => r.UserId == newUserId);
        Assert.NotNull(userRole);
        Assert.Equal(FixedTenantId, userRole.TenantId);
        Assert.Equal(Role.Accountant, userRole.Role);
    }

    [Fact]
    public async Task Scenario2_AcceptInvitation_MarksInviteAsAccepted()
    {
        // Given: a valid pending invitation
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db, "boon.quitoriano@gmail.com", Role.Staff);
        var controller = BuildJoinController(db);

        // When: the invitation is accepted
        await controller.AcceptInvitation(
            new AcceptInvitationRequest(invite.Token, "Password123!", "Test User"),
            CancellationToken.None);

        // Then: the invitation status is updated to "accepted"
        var updated = db.TenantInvites.Single(i => i.Id == invite.Id);
        Assert.Equal("accepted", updated.Status);
    }

    [Fact]
    public async Task Scenario2_AcceptInvitation_Returns200WithSession()
    {
        // Given: a valid pending invitation and Supabase returns a session
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db, "boon.quitoriano@gmail.com");
        var controller = BuildJoinController(db);

        // When: the invitation is accepted
        var result = await controller.AcceptInvitation(
            new AcceptInvitationRequest(invite.Token, "Password123!", "Test User"),
            CancellationToken.None);

        // Then: HTTP 200 is returned (with session tokens or login redirect)
        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task Scenario2_AcceptInvitation_UnknownToken_Returns404()
    {
        // Given: a token that doesn't match any invitation
        using var db   = BuildDb();
        var controller = BuildJoinController(db);

        // When: the accept endpoint is called with a bogus token
        var result = await controller.AcceptInvitation(
            new AcceptInvitationRequest(Guid.NewGuid(), "Password123!", "Ghost"),
            CancellationToken.None);

        // Then: HTTP 404 Not Found is returned
        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task Scenario2_AcceptInvitation_ExpiredToken_Returns410()
    {
        // Given: an invitation that expired yesterday
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db, expiresAt: DateTime.UtcNow.AddDays(-1));
        var controller = BuildJoinController(db);

        // When: the invitee tries to accept the expired link
        var result = await controller.AcceptInvitation(
            new AcceptInvitationRequest(invite.Token, "Password123!", "Late User"),
            CancellationToken.None);

        // Then: HTTP 410 Gone is returned
        Assert.Equal(410, ((ObjectResult)result).StatusCode);
    }

    [Fact]
    public async Task Scenario2_AcceptInvitation_ShortPassword_Returns400()
    {
        // Given: a valid pending invite but the user provides a too-short password
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db);
        var controller = BuildJoinController(db);

        // When: the accept is submitted with a 5-character password
        var result = await controller.AcceptInvitation(
            new AcceptInvitationRequest(invite.Token, "short", "Test User"),
            CancellationToken.None);

        // Then: HTTP 400 Bad Request is returned
        Assert.IsType<BadRequestObjectResult>(result);
    }

    // ─────────────────────────────────────────────────────────────────────────
    // Scenario 3 — Owner cancels a pending invitation
    // ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Scenario3_CancelInvitation_Returns204()
    {
        // Given: a pending invitation for "boon.quitoriano@gmail.com"
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db, "boon.quitoriano@gmail.com");
        var controller = BuildTeamController(db);

        // When: the Owner clicks "Cancel"
        var result = await controller.CancelInvitation(invite.Id, CancellationToken.None);

        // Then: HTTP 204 No Content is returned
        Assert.IsType<NoContentResult>(result);
    }

    [Fact]
    public async Task Scenario3_CancelInvitation_StatusBecomeCancelled()
    {
        // Given: a pending invitation
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db, "boon.quitoriano@gmail.com");
        var controller = BuildTeamController(db);

        // When: the Owner cancels it
        await controller.CancelInvitation(invite.Id, CancellationToken.None);

        // Then: the invitation status is "cancelled" in the database
        var updated = db.TenantInvites.Single(i => i.Id == invite.Id);
        Assert.Equal("cancelled", updated.Status);
    }

    [Fact]
    public async Task Scenario3_InviteLink_AfterCancellation_Returns410()
    {
        // Given: an invitation that has been cancelled
        using var db     = BuildDb();
        var invite       = SeedPendingInvite(db, "boon.quitoriano@gmail.com");
        var teamCtrl     = BuildTeamController(db);
        var joinCtrl     = BuildJoinController(db);

        // When: the Owner cancels the invite
        await teamCtrl.CancelInvitation(invite.Id, CancellationToken.None);

        // And: the invitee tries to open the link anyway
        var result = await joinCtrl.GetInvitationDetails(invite.Token, CancellationToken.None);

        // Then: HTTP 410 Gone is returned — "This invitation is no longer valid"
        Assert.Equal(410, ((ObjectResult)result).StatusCode);
    }

    [Fact]
    public async Task Scenario3_CancelInvitation_NotFound_Returns404()
    {
        // Given: an ID that doesn't exist in the current tenant
        using var db   = BuildDb();
        var controller = BuildTeamController(db);

        // When: a cancel is requested for a non-existent invitation
        var result = await controller.CancelInvitation(Guid.NewGuid(), CancellationToken.None);

        // Then: HTTP 404 Not Found is returned
        Assert.IsType<NotFoundResult>(result);
    }

    [Fact]
    public async Task Scenario3_CancelInvitation_AlreadyAccepted_Returns409()
    {
        // Given: an invitation that was already accepted
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db, "boon.quitoriano@gmail.com");
        invite.Status  = "accepted";
        db.SaveChanges();

        var controller = BuildTeamController(db);

        // When: the Owner tries to cancel an already-accepted invitation
        var result = await controller.CancelInvitation(invite.Id, CancellationToken.None);

        // Then: HTTP 409 Conflict is returned — cannot cancel a non-pending invite
        Assert.IsType<ConflictObjectResult>(result);
    }

    [Fact]
    public async Task Scenario3_CanceledInvitation_CannotBeAccepted()
    {
        // Given: an invitation that was cancelled
        using var db   = BuildDb();
        var invite     = SeedPendingInvite(db, "boon.quitoriano@gmail.com");
        var teamCtrl   = BuildTeamController(db);
        var joinCtrl   = BuildJoinController(db);

        await teamCtrl.CancelInvitation(invite.Id, CancellationToken.None);

        // When: the invitee tries to complete account setup
        var result = await joinCtrl.AcceptInvitation(
            new AcceptInvitationRequest(invite.Token, "Password123!", "Test User"),
            CancellationToken.None);

        // Then: the accept is rejected with 410 Gone
        Assert.Equal(410, ((ObjectResult)result).StatusCode);

        // And: no UserRole was inserted (the cancelled invite is irreversible)
        Assert.Empty(db.UserRoles);
    }

    [Fact]
    public void Scenario3_CancelInvitation_HasOwnerOnlyPolicy()
    {
        // Verify the cancel endpoint is owner-protected
        var attr = typeof(TeamController)
            .GetMethod(nameof(TeamController.CancelInvitation))
            ?.GetCustomAttribute<AuthorizeAttribute>();

        Assert.NotNull(attr);
        Assert.Equal(Policies.OwnerOnly, attr.Policy);
    }

    private sealed class NoopAuditService : IAuditService
    {
        public Task LogAsync(AuditEntry entry, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<(IReadOnlyList<AuditLog> Items, int TotalCount)> GetAsync(
            int page, int pageSize,
            Guid? userId = null, string? entityType = null,
            DateTime? from = null, DateTime? to = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<(IReadOnlyList<AuditLog>, int)>(([], 0));
    }
}
