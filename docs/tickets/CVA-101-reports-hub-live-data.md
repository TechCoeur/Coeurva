# CVA-101 — Reports hub: replace hardcoded figures with live data

| Field | Value |
|---|---|
| Type | Bug (misleading UI) + Feature |
| Proposed priority | **P1** — users currently see fabricated numbers |
| Size | M |
| Epic | Financial Reporting |
| Journey stage | 6 · Insight & Reports (amber box: "Reports hub") |
| Roles | Owner, Accountant (full); Viewer (read-only) — see OQ-R1 in README |
| Depends on | — · Blocks: CVA-102, 103, 104, 105 |

**Summary:** `/reports` shows a fixed "June 2026 · TechCoeur HQ" Profit & Loss, revenue chart, and ratios that are typed into the source file. Make it a real, period-driven report hub built from the tenant's ledger.

---

## 1. Business context (→ BRD)

**Problem.** Every tenant sees the same invented figures (₱298,750 revenue, 62.4% gross margin, "TechCoeur HQ") regardless of their own data. This erodes trust, can lead to wrong business decisions, and makes the product look unfinished in demos and audits.

**Business objective.** Give owners and accountants an accurate, self-service view of profit and loss for any period, so they stop exporting to spreadsheets to answer "how is the business doing?".

**Stakeholders.** Business owner (decision-maker), accountant/bookkeeper (preparer), TechCoeur support (answers "why don't my numbers match?" tickets), TechCoeur product owner.

**Business value / success measures (proposed — confirm targets).**
- 0 hardcoded financial values on any tenant-facing page.
- ≥ 60% of active tenants open Reports at least once a month within 90 days of release.
- P&L total revenue equals the sum of posted revenue journal lines for the period (reconciliation delta = 0.00).

**Assumptions.** The general ledger (journal entries + chart of accounts) is the single source of truth; invoices and payments already post journal entries automatically (`AutoJournalService`).

**Constraints.** Must respect tenant isolation, sub-account scoping, and multi-currency (reports are in the tenant default currency, PHP by default, with FX details already modelled in `/api/reports/consolidated/pl`).

**Out of scope.** Balance Sheet (CVA-102), Cash Flow (CVA-103), BIR (CVA-104), AI (CVA-105), custom report builder, scheduled report emails.

**Risks.** Tenants with sparse or un-posted data will see zeros; mitigated by clear empty states. Existing real report (`/reports/consolidated/pl`) may overlap — avoid duplicating logic.

---

## 2. Product requirements (→ PRD)

**Personas & user stories**
- *As an owner,* I want to pick a period and see my income, expenses and net income, so I know whether I'm profitable.
- *As an accountant,* I want to compare against the previous period and export the result, so I can review and share it.
- *As a viewer,* I want read-only access to the same figures without edit controls.

**Functional requirements**
| ID | Requirement |
|---|---|
| FR-101-1 | Page title/subtitle show the **selected period** and the **tenant's business name** (from tenant profile), not static text. |
| FR-101-2 | "Change period" opens a picker with presets (This month, Last month, This quarter, YTD, Last 12 months) and custom from/to; default = current month in the tenant's timezone. |
| FR-101-3 | P&L table lists revenue and expense accounts grouped by chart-of-accounts type, with totals and **Net income**, plus "vs previous period" delta (amount and %). |
| FR-101-4 | Revenue trend chart shows the last 6–12 months from real data (reuse `GET /api/dashboard/revenue-trend`). |
| FR-101-5 | Key ratios (gross margin, net margin, expense ratio) computed from the same period figures; show "—" when revenue is 0 (no divide-by-zero). |
| FR-101-6 | Respect sub-account selection (single branch vs consolidated). |
| FR-101-7 | "Export PDF" and "Export →" produce a file of the on-screen figures (PDF at minimum; Excel reuses existing export pattern). |
| FR-101-8 | Report cards for Balance Sheet / Cash Flow / BIR / AI link to their pages when those exist, otherwise show a "Coming soon" badge and are not clickable (no dead UI). |
| FR-101-9 | Loading skeleton, empty state ("No transactions in this period"), and error state with retry. |
| FR-101-10 | Remove the hardcoded strings: "June 2026", "TechCoeur HQ", and all peso literals from `ReportsPage.tsx`. |

**Non-functional**
| ID | Requirement |
|---|---|
| NFR-101-1 | P&L for 12 months / 10k journal lines returns in < 2 s (p95). |
| NFR-101-2 | No cross-tenant data under any parameter combination (tested). |
| NFR-101-3 | Accessible: table semantics, chart has text alternative, keyboard-operable period picker. |
| NFR-101-4 | Money formatting via `utils/currency.ts`; negative values clearly marked. |

**Permissions.** Owner/Accountant: view + export. Viewer: view. Staff: no access (existing `view:reports`). Align API policy (currently `OwnerOnly`) — OQ-R1.

**Data/API.** Reuse `GET /api/reports/consolidated/pl?from&to` (returns per-sub-account pivot + FX details) and `GET /api/dashboard/revenue-trend`. Add `GET /api/reports/profit-and-loss?from&to&compareTo=previous` **only if** the consolidated endpoint cannot express a single-scope P&L with comparison (**decision for developer, document it**).

**Analytics (proposed).** Events: `report_viewed {type, period}`, `report_exported {type, format}`, `report_period_changed`.

**Open questions**
- OQ-101-1: Cash vs accrual basis for P&L? (Assume accrual — invoices post on issue.)
- OQ-101-2: Should Viewers be allowed to export?
- OQ-R1: Which roles may call report endpoints? (see README)

---

## 3. Current state (verified from code)

- `frontend/src/pages/ReportsPage.tsx` is fully static: hardcoded "June 2026", "TechCoeur HQ", P&L table, bar heights (`'42%'…'92%'`), ratios, report-type cards with no handlers, "Export PDF"/"Change period" buttons with no `onClick`. It imports no API client.
- Routed at both `/reports` and `/reports/ai` (`frontend/src/App.tsx`), so AI Analysis shows the same page.
- Real data already exists: `frontend/src/pages/reports/ConsolidatedPL.tsx` ↔ `ReportsController.GetConsolidatedPL`, and `DashboardController.GetRevenueTrend`.
- `ReportsController` is `OwnerOnly`; frontend allows `view:reports` (owner, accountant, viewer).

## 4. Acceptance criteria (→ UAT)

- **AC-101-1** Given tenant A has revenue ₱100,000 and expenses ₱40,000 in March, When Owner selects March, Then the page shows Revenue ₱100,000, Expenses ₱40,000, Net income ₱60,000 and no value from the source file.
- **AC-101-2** Given tenant B has no transactions, When it opens Reports, Then it sees the empty state and zeros, not tenant A's numbers.
- **AC-101-3** Given the period is changed to Q1, Then every figure, the chart and the subtitle update together.
- **AC-101-4** Given revenue = 0, Then ratios display "—".
- **AC-101-5** Given an Accountant and a Viewer, When they open Reports, Then both can view (no 403), and the Staff role is blocked with the permission message.
- **AC-101-6** Given Export PDF is clicked, Then the downloaded file contains the selected period and tenant name.
- **AC-101-7** `grep -n "June 2026\|TechCoeur HQ\|₱[0-9]" frontend/src/pages/ReportsPage.tsx` returns nothing.

---

## 5. Development prompt

```text
You are working in the Coeurva monorepo (React+Vite+TS frontend in /frontend, .NET 9 API in /backend, tests in /tests). Read docs/tickets/README.md ("Shared technical context") first.

TASK: CVA-101 — make the /reports page (frontend/src/pages/ReportsPage.tsx) use live tenant data instead of hardcoded figures.

Do this:
1. Read ReportsPage.tsx, pages/reports/ConsolidatedPL.tsx, backend/Controllers/ReportsController.cs (GetConsolidatedPL, ConsolidatedReportPivot), DashboardController.GetRevenueTrend, and utils/currency.ts. Reuse existing endpoints; only add a backend endpoint if a single-scope P&L with previous-period comparison cannot be built from them (explain the decision in the PR).
2. Add a period picker (presets + custom range, default = current month in the tenant timezone). Keep period state in the URL query (?from=&to=) so reports are linkable.
3. Fetch P&L and revenue trend with apiClient; render table, chart, key ratios (guard divide-by-zero), loading skeleton, empty and error states.
4. Replace "June 2026" / "TechCoeur HQ" with the selected period and the tenant's business name (useTenant()).
5. Implement Export PDF for the on-screen report (follow how invoicePdf.ts / existing exports work) and keep the existing Excel export pattern.
6. Report-type cards: link to routes that exist; otherwise render a disabled "Coming soon" state. Stop routing /reports/ai to this page (CVA-105 owns it) — temporarily show a coming-soon page.
7. Align authorization: the API is OwnerOnly but the UI allows owner/accountant/viewer. Implement the policy decision in README OQ-R1 (default: Owner + Accountant + Viewer read; if unresolved, use a new policy ReportsRead = Viewer-or-above minus Staff and document it).
8. Do not log or expose other tenants' data; resolve tenant via ITenantContext only.

Constraints: no new dependencies unless unavoidable; follow existing component/CSS conventions; no hardcoded currency symbols — use formatCurrency.

Deliver: code + tests (see ticket section 6) + a short note listing files changed and any decision made. Run lint, unit tests, build and the Playwright admin/report specs before finishing.
```

## 6. Testing prompt and test matrix

```text
Write and run tests for CVA-101 (live Reports hub).
Backend (xUnit, tests/ — follow ConsolidatedReportingBddTests.cs style): seed two tenants with different journal data; assert P&L totals per tenant, period boundaries (inclusive from, exclusive to — verify and document), previous-period comparison, sub-account filtering, zero-data tenant, and that tenant A's token never returns tenant B rows. Add authorization tests for Owner, Accountant, Viewer, Staff.
Frontend (Vitest + Testing Library, frontend/src/test/): mock apiClient; verify loading, success, empty, error+retry, period change refetches, ratios show "—" at zero revenue, Staff sees permission message, and a regression test that the strings "June 2026" and "TechCoeur HQ" are not rendered.
E2E (Playwright, frontend/e2e/): mocked API; open /reports, change period, export, confirm URL query updates.
Report: list of tests, pass/fail, and any defects found.
```

| TC | Scenario | Type | Expected | Maps to |
|---|---|---|---|---|
| TC-101-1 | Two tenants, different data | API | Each sees only own totals | AC-101-1/2, NFR-101-2 |
| TC-101-2 | Period boundaries (first/last day, timezone Asia/Manila) | API | Entries on boundary counted once | FR-101-2 |
| TC-101-3 | Zero revenue | UI | Ratios "—", no NaN/Infinity | AC-101-4 |
| TC-101-4 | Role matrix owner/accountant/viewer/staff | API+UI | 200/200/200/403 (pending OQ-R1) | AC-101-5 |
| TC-101-5 | Export PDF content | UI/E2E | Contains period + tenant name | AC-101-6 |
| TC-101-6 | Large data (10k lines) | Perf | p95 < 2 s | NFR-101-1 |
| TC-101-7 | Source scan | Lint/CI | No hardcoded demo strings | AC-101-7 |
| TC-101-8 | API failure | UI | Error + retry, no stale numbers | FR-101-9 |

## 7. Definition of done and traceability

Shared DoD (README) plus: AC-101-1…7 pass; OQ-R1 recorded in decision log.

**Traceability:** Objective "accurate self-service P&L" → FR-101-1…10 → AC-101-1…7 → TC-101-1…8.
**Files likely touched:** `frontend/src/pages/ReportsPage.tsx`, `frontend/src/App.tsx`, `frontend/src/components/layout/Sidebar.tsx`, `backend/Controllers/ReportsController.cs`, `backend/Authorization/Policies.cs`, `tests/ConsolidatedReportingBddTests.cs`, `frontend/src/test/`.
**Docs to update:** `Coeurva_QA_Test_Suite.xlsx`, README roles table.
