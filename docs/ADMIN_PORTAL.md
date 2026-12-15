# Support Portal (admin) — maintainer guide

The Support Portal lives under `/admin/*` in the same React app as the tenant product and talks to
`/api/admin/*` on the .NET API. It is for TechCoeur staff only. Diagram: [admin-portal-flow.svg](admin-portal-flow.svg).

## How access works (read this first)

| Layer | Rule | Where |
|---|---|---|
| Identity | Supabase email + password | `frontend/src/pages/admin/AdminLoginPage.tsx` |
| Admin flag | JWT `app_metadata.techcoeur_admin = true` (set when a portal user is invited) | `backend/Authorization/AdminRequirement.cs` |
| **MFA** | JWT `aal = "aal2"` — password **and** authenticator-app code | `AdminRequirement.cs`, `AdminMfaPage.tsx` |
| Suspension | `admin_users.is_active` checked on every request | `backend/Middleware/AdminActiveGuardMiddleware.cs` |
| Role | `admin_users.portal_role` (`admin` / `support_agent`) re-checked inside mutating endpoints | `AdminPortalUsersController.cs` |
| Idle timeout | 15 minutes without input signs the agent out | `AdminAuthContext.tsx`, `lib/adminSession.ts` |

**The frontend only decides which screen to show. Security is enforced by the API.** Even if someone
edits the browser code, an `aal1` token gets `403 mfa_required` from every `/api/admin` endpoint.

### MFA flow
1. Password accepted → session is `aal1` → redirect to `/admin/mfa`.
2. No verified TOTP factor yet → **enroll** (QR code + manual key), confirm with a 6-digit code.
   Factor already exists → **verify** with a 6-digit code.
3. Supabase upgrades the session to `aal2`; the guard lets the agent into the portal.

### One-time setup / config
- Supabase dashboard → **Authentication → Multi-Factor → enable TOTP** (enrol + verify). Without this the MFA page shows an error and nobody can sign in.
- `ADMIN_REQUIRE_MFA` (API env var): leave **unset** in every deployed environment (defaults to `true`).
  Set `false` only on a developer machine without an authenticator.
- Lost phone? A Supabase project owner removes the agent's factor in **Authentication → Users → (user) → Factors**; they re-enrol at next login.

## Map of the code

```
backend/
  Authorization/AdminRequirement.cs      admin flag + MFA policy (AdminOnly)
  Authorization/AdminApiKeyFilter.cs     legacy /admin/* key-protected endpoints (constant-time compare)
  Middleware/AdminActiveGuardMiddleware  blocks suspended agents mid-session
  Controllers/Admin/
    AdminController.cs                   /ping
    AdminMeController.cs                 /me (portal role for the UI)
    AdminDashboardController.cs          dashboard KPIs, nav badges, onboarding lists
    AdminTenantsController.cs            tenant search / profile / plan / suspend / activity
    AdminPortalUsersController.cs        invite, resend, suspend, reinstate agents
    AdminHealthController.cs             infrastructure & job health
frontend/src/
  lib/adminSession.ts                    read aal / admin claim from the token (UI routing only)
  contexts/AdminAuthContext.tsx          session state, idle timeout, refresh()
  components/auth/AdminAuthGuard.tsx     login → MFA → portal gating
  layouts/AdminLayout.tsx                sidebar, topbar, role-aware nav, mobile drawer
  pages/admin/                           one file per screen (AdminMfaPage, TenantProfilePage, …)
  components/admin/                      modals and the tenant search box
  App.tsx                                all /admin routes
```

## Common tasks

**Add a portal page** — create `pages/admin/FooPage.tsx`, add a `<Route>` inside the `/admin` route in
`App.tsx`, add an entry to `navItems` (and a title to `PAGE_TITLES`) in `AdminLayout.tsx`.

**Add an API endpoint** — put it in a controller under `Controllers/Admin/` with
`[Authorize(Policy = Policies.AdminOnly)]` (this is what enforces MFA — never skip it). For
mutations that only `admin` may do, copy the `actingRole != "admin"` check from `AdminPortalUsersController`
and write an `auditService.LogAsync(...)` entry.

**Run the checks**
```bash
cd frontend && npm run lint && npm test && npm run build && npm run test:e2e -- e2e/admin.spec.ts
DOTNET_ROLL_FORWARD=LatestMajor dotnet test tests --filter "FullyQualifiedName~Admin"   # needs only .NET 10 installed locally
```
Database-backed backend tests are skipped automatically when the database is unreachable.

## Known follow-ups
- `TenantProfilePage.tsx` is ~1,400 lines; split it into tab components (Overview, Plan, Billing, Activity) when next touched.
- Admin pages each call `fetch` directly with the bearer token; consolidate into one `adminFetch` helper.
- Error Log and Activity Log sidebar entries have no page yet (they show a "not available" screen).
- Portal-user *list/detail* endpoints are readable by every agent; restrict to `admin` if that is not intended.

## Error Log and Activity Log (CRVA-101)

- **Error Log** (`/admin/errors`) reads `app_errors`. Every unhandled API exception is written by `ExceptionHandlingMiddleware` through `ErrorLoggingService`, which **redacts on write** (`LogRedactor`: JWTs, bearer tokens, `password=`/`token=` pairs, emails, PH mobiles, TINs, 12–19-digit numbers) and stores a `fingerprint` (type + normalised route + normalised message), the request correlation id and a severity. The page groups by fingerprint (count, first/last seen); detail drawer shows the correlation id; Acknowledge/Resolve applies to every occurrence of that fingerprint.
- **Activity Log** (`/admin/activity`) reads `admin_activity_logs`. `[AdminActivity]` on `AdminTenantsController`, `AdminPortalUsersController`, `AdminAiController` and the triage endpoint records every non-GET admin action (actor, role, target, tenant, IP, result status). Logging never fails the request. **Not yet captured:** portal login/MFA events (they happen in Supabase, not the API) and impersonation (no such feature).
- **Roles:** `admin` sees stack traces and can export CSV; `support_agent` sees redacted messages only (no stack, `403` on export). All `/api/admin/logs/*` endpoints sit behind `AdminOnly` (MFA `aal2`).
- **Append-only:** no PUT/PATCH/DELETE endpoints; a DB trigger rejects UPDATE on `admin_activity_logs` and DELETE except inside the retention job's transaction (`coeurva.retention=on`).
- **Retention (defaults, OQ-L-1):** errors 90 days, activity 365 days — in `DatabaseCleanupJob` (daily 02:00 UTC).
- **Untested here:** all SQL (filters, grouping, trigger) has not run against a real database, and the 1M-row p95 target is unmeasured.
