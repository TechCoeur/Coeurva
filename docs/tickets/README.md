# Coeurva — Gap Tickets (yellow boxes in `user-journey-flow.png`)

These 8 tickets cover every **amber** box in [`../user-journey-flow.png`](../user-journey-flow.png): screens that exist in the UI but are static mock-ups, placeholders, or duplicates. Red boxes (tenant plan billing, portal Error/Activity Log) are **not** included here.

> Source of truth: code read on 2026-12-15 (branch `develop`). Anything marked **(proposed)** or **Open question** is a product decision, not a fact from the code — confirm before it goes into a PRD/BRD.

## Index

| ID | Title | Type | Size | Proposed priority | Depends on |
|---|---|---|---|---|---|
| [CVA-101](CVA-101-reports-hub-live-data.md) | Reports hub: replace hardcoded figures with live data | Bug / Feature | M | **P1** | — |
| [CVA-102](CVA-102-balance-sheet.md) | Balance Sheet report | Feature | M | P2 | CVA-101 |
| [CVA-103](CVA-103-cash-flow.md) | Cash Flow statement | Feature | L | P2 | CVA-101, CVA-102 |
| [CVA-104](CVA-104-bir-tax-report.md) | BIR Tax Report (VAT / income-tax summaries) | Feature | L | P3 | CVA-101; tax-advisor sign-off |
| [CVA-105](CVA-105-ai-analysis.md) | AI Analysis (Ask about your finances, powered by Claude) | Feature | XL | P2 (business call) | CVA-101; data-privacy decision |
| [CVA-106](CVA-106-ap-aging-vendor-bills.md) | Vendor Bills and AP Aging | Feature / Epic | XL | P2 | — |
| [CVA-107](CVA-107-payments-page.md) | Payments page: wire to real payments | Bug / Feature | M | **P1** | — |
| [CVA-108](CVA-108-team-page-duplicate.md) | Remove duplicate static Team page (`/team`) | Bug | S | **P1** | — |

Suggested order: **108 → 107 → 101** (stop showing fake numbers, quick wins), then **102 → 103** (statements), **106** (AP), **105** and **104** (differentiators; both need product/legal decisions first).

## How to lift content into PRD / BRD / other documents

Every ticket uses the same sections so you can copy them straight across:

| Ticket section | Goes into |
|---|---|
| **1. Business context** (problem, objective, value, stakeholders, constraints, risks, assumptions) | **BRD** — business need, objectives, scope, success measures, risk register |
| **2. Product requirements** (personas, user stories, functional requirements `FR-n`, non-functional `NFR-n`, permissions, UX notes, data/API, analytics) | **PRD** — requirements, user stories, NFRs, UX spec, instrumentation |
| **3. Current state** (verified from code, with file paths) | Gap analysis / as-is documentation, tech-debt register |
| **4. Acceptance criteria** (Given/When/Then) | UAT script, QA test suite (`Coeurva_QA_Test_Suite.xlsx`), release sign-off |
| **5. Development prompt** | Engineering task brief; paste into Claude Code or hand to a developer |
| **6. Testing prompt + test matrix** | QA plan, test-case library, regression suite |
| **7. Definition of done / traceability** | Release checklist, requirements traceability matrix (RTM) |
| **Open questions** | Decision log / workshop agenda with stakeholders |

Requirement IDs (`FR-101-1`, `NFR-101-2`, `AC-101-3`, `TC-101-4`) are stable so an RTM can link **Business objective → FR → AC → TC**.

## Shared technical context (applies to every ticket)

- **Stack:** React + Vite + TypeScript frontend (`frontend/src`), .NET 9 ASP.NET Core API (`backend`), PostgreSQL on Supabase (EF Core + Dapper), Supabase Auth (JWT), Hangfire jobs, hosted on Render.
- **Multi-tenancy:** every row is tenant-scoped; resolve the tenant from `ITenantContext`, never from request input. Follow `docs/TENANT_ISOLATION_CHECKLIST.md` and `docs/RLS_TEST_QUERIES.sql`. Sub-accounts (branches) are an optional second scope (`SubAccountId`, `X-Sub-Account-ID` header).
- **Roles (tenant):** Owner > Accountant > Staff > Viewer. Backend policies in `backend/Authorization/Policies.cs`; frontend gating via `usePermissions()` and `<RequireRole>`.
- **Money:** amounts are `decimal` PHP by default with multi-currency support (`FxRate`, `ForeignAmount`); journal lines also carry integer `DebitAmount`/`CreditAmount`. Format with `frontend/src/utils/currency.ts`.
- **PII:** fields marked `[Pii]` are encrypted at rest (`docs/PII_FIELDS.md`); never log them or send them to third parties.
- **Audit:** state-changing actions write an `AuditService` entry.
- **Tests:** backend xUnit BDD-style tests in `tests/` (DB-backed tests auto-skip when the DB is unreachable); frontend Vitest + Testing Library (`frontend/src/test/`); Playwright e2e in `frontend/e2e/`.
- **Run checks:**
  ```bash
  cd frontend && npm run lint && npm test && npm run build && npm run test:e2e
  DOTNET_ROLL_FORWARD=LatestMajor dotnet test tests     # only needed if .NET 9 runtime is not installed
  ```

## Cross-cutting finding (affects CVA-101…105)

`ReportsController` is `[Authorize(Policy = Policies.OwnerOnly)]`, but the frontend allows **Owner, Accountant and Viewer** into `/reports` (`view:reports`). Accountants and Viewers will therefore get 403 errors on live report endpoints. Decide the intended policy (**Open question OQ-R1**) and align both sides; tickets assume **Owner + Accountant** can read reports and **Viewer** is read-only per the frontend, pending your answer.

## Shared Definition of Done

- [ ] Acceptance criteria demonstrated; no hardcoded demo data remains on the page.
- [ ] Backend and frontend tests added/updated and green; lint and build pass.
- [ ] Tenant isolation verified (a second tenant's data never appears) — add a test.
- [ ] Role matrix verified for all four roles.
- [ ] Empty, loading and error states implemented.
- [ ] Audit log / PII rules respected.
- [ ] Docs updated (`docs/` and `Coeurva_QA_Test_Suite.xlsx` rows added).
- [ ] Reviewed and merged to `develop`; migrations (if any) applied ("send to valhalla").
