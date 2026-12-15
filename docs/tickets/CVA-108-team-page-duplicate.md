# CVA-108 — Remove duplicate static Team page (`/team`)

| Field | Value |
|---|---|
| Type | Bug (duplicate / misleading UI) |
| Proposed priority | **P1** — quick win |
| Size | S |
| Epic | Team & Access |
| Journey stage | 2 · Team, Roles & Workspace Structure (amber box: "Top-level Team page is a static mock") |
| Roles | Owner (manage:team) |
| Depends on | — |

**Summary:** The sidebar item **Team & Roles** opens `/team`, a hardcoded page listing fictional members (Jeanne T., Marco R., Ana L., Dev API @techcoeur.com). The working, API-backed team management lives at **Settings → Team** (`/settings/team`). Consolidate to one source of truth.

---

## 1. Business context (→ BRD)

**Problem.** Owners clicking the prominent sidebar entry see fake users and non-functional buttons (Edit, Resend, Invite), while the real invite/role features are hidden under Settings. This causes confusion, support tickets ("my teammate isn't listed"), and security anxiety (does the fake list show who has access?).

**Business objective.** Make access management trustworthy and discoverable: one Team page that reflects real members, roles and pending invitations.

**Stakeholders.** Owner (administers access), accountant/staff (affected by roles), TechCoeur support.

**Value / success (proposed).** Zero static team data; team-related support tickets ↓; time-to-invite a teammate unchanged or faster (≤ 2 clicks from the sidebar).

**Assumptions.** `pages/settings/Team.tsx` (419 lines, live) is feature-complete versus the mock (member list, role change/removal, invitations list, resend/revoke).

**Constraints.** Owner-only (`manage:team`); preserve any deep links/bookmarks to `/team`.

**Out of scope.** New role types, custom permissions, SSO/SCIM.

**Risks.** Very low. Make sure the "Role permissions" explainer the mock had is not lost if the live page lacks it (OQ-108-1).

---

## 2. Product requirements (→ PRD)

**User story.** *As an owner,* when I click "Team & Roles" I see my real team and can invite, change roles, and revoke invitations.

**Functional requirements**
| ID | Requirement |
|---|---|
| FR-108-1 | Sidebar "Team & Roles" navigates to the live team page. **Recommended:** route `/team` → `<Navigate to="/settings/team" replace />`; sidebar `to` updated to `/settings/team` so the active state highlights correctly. |
| FR-108-2 | Delete `frontend/src/pages/TeamPage.tsx` and its import; no static member data remains in the codebase. |
| FR-108-3 | The live page shows (or gains) a concise "Role permissions" reference (Owner/Accountant/Staff/Viewer) if the mock's explainer was valuable (OQ-108-1). |
| FR-108-4 | Non-owners who open the link see the existing permission message (no data leak, no blank page). |
| FR-108-5 | Bookmarks to `/team` keep working (redirect, not 404). |

**Non-functional.** NFR-108-1 no extra network calls on redirect; NFR-108-2 existing tests for settings/team remain green.

**Permissions.** Unchanged: `manage:team` (Owner only per `usePermissions`).

**Open questions.** OQ-108-1: Keep the static "Role permissions" table content on the live page? OQ-108-2: Should Accountants see a read-only member list?

---

## 3. Current state

- `frontend/src/pages/TeamPage.tsx` (87 lines): hardcoded `members` array, buttons without handlers, "4 members · TechCoeur HQ".
- Routed at `/team` inside `<RequireRole action="manage:team">` and linked from `Sidebar.tsx` (section "Settings", label "Team & Roles").
- Live equivalent: `frontend/src/pages/settings/Team.tsx` at `/settings/team`, backed by `TeamController` (`GET /api/team/members`, `DELETE /api/team/members/{userId}`, `POST/GET/DELETE /api/team/invitations`, `POST /api/join/accept`).
- Tests: `tests/TeamInvitationBddTests.cs` (backend).

## 4. Acceptance criteria

- **AC-108-1** Given an Owner, When they click "Team & Roles", Then they land on `/settings/team` showing their real members and invitations; the sidebar item is highlighted.
- **AC-108-2** Given a bookmark to `/team`, Then it redirects to `/settings/team`.
- **AC-108-3** Given a Staff/Viewer, When they open `/team` or `/settings/team`, Then they see the permission message and no member data.
- **AC-108-4** `grep -rn "jeanne@techcoeur.com\|Dev API" frontend/src` returns nothing.
- **AC-108-5** `TeamPage` is no longer imported or present; build and lint pass.

---

## 5. Development prompt

```text
Repo: Coeurva monorepo. TASK: CVA-108 — remove the duplicate static team page.

1. In frontend/src/App.tsx replace the /team route with <Route path="/team" element={<Navigate to="/settings/team" replace />} /> and remove the TeamPage import.
2. In frontend/src/components/layout/Sidebar.tsx point the "Team & Roles" item to /settings/team (verify active-state logic highlights it, and that "Settings" doesn't also highlight in a confusing way).
3. Delete frontend/src/pages/TeamPage.tsx. Search the repo for other references (tests, docs, e2e) and update them.
4. Compare TeamPage's "Role permissions" explainer with pages/settings/Team.tsx; if the live page lacks it, port the content as a small read-only card (resolve OQ-108-1 and note your choice in the PR).
5. Add/adjust tests (ticket section 6). Run lint, unit tests, build.
Keep the diff small; do not change TeamController or permissions.
```

## 6. Testing prompt and test matrix

```text
Test CVA-108. Frontend (Vitest + Testing Library): render App routes with MemoryRouter — /team redirects to /settings/team for an Owner; Staff and Viewer see the permission message on both URLs; sidebar item links to /settings/team and is active there. Static scan test or CI grep asserting the demo emails/names are absent. Playwright e2e (mocked API): login as owner → click Team & Roles → members list from mocked /api/team/members is displayed. Regression: existing settings Team tests and backend TeamInvitationBddTests still pass.
```

| TC | Scenario | Expected | AC |
|---|---|---|---|
| TC-108-1 | Owner clicks sidebar | Lands on /settings/team, real data | AC-108-1 |
| TC-108-2 | Visit /team directly | Redirect | AC-108-2 |
| TC-108-3 | Staff/Viewer on both URLs | Permission message | AC-108-3 |
| TC-108-4 | Repo scan | No demo data | AC-108-4 |
| TC-108-5 | Build/lint | Green; no dead import | AC-108-5 |

## 7. Definition of done and traceability

Shared DoD (migration items n/a) + OQ-108-1 answered.
**Traceability:** Objective "one trustworthy access page" → FR-108-1…5 → AC-108-1…5 → TC-108-1…5.
**Files likely touched:** `frontend/src/App.tsx`, `frontend/src/components/layout/Sidebar.tsx`, `frontend/src/pages/TeamPage.tsx` (delete), `frontend/src/pages/settings/Team.tsx` (optional card), tests.
