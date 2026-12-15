# CVA-102 — Balance Sheet report

| Field | Value |
|---|---|
| Type | Feature |
| Proposed priority | P2 |
| Size | M |
| Epic | Financial Reporting |
| Journey stage | 6 · Insight & Reports (amber box: "Balance Sheet — card only") |
| Roles | Owner, Accountant (view/export); Viewer (view) — see OQ-R1 |
| Depends on | CVA-101 (hub, period/as-of conventions) · Blocks: CVA-103 |

**Summary:** The Reports hub shows a "Balance Sheet" card that does nothing. Build the statement of financial position (assets, liabilities, equity) as of a chosen date from the general ledger.

---

## 1. Business context (→ BRD)

**Problem.** Owners and accountants can see profit but not what the business owns and owes. They cannot answer lender, investor, or BIR-adjacent questions without exporting the ledger.

**Business objective.** Complete the core financial statement set (P&L + Balance Sheet + Cash Flow) so Coeurva can replace spreadsheet bookkeeping for MSMEs.

**Stakeholders.** Owner, accountant/bookkeeper, external auditor or lender (consumer of the export), TechCoeur support.

**Value / success measures (proposed).** Balance sheet balances (Assets = Liabilities + Equity) for 100% of tenants with posted entries; export used by ≥ 30% of accountants who open the report; support tickets about "where is my balance sheet" → 0.

**Assumptions.** Double-entry ledger is complete and balanced (journal entries enforce debit = credit); `ChartOfAccount.AccountType` distinguishes asset/liability/equity/revenue/expense (verify exact values in `ChartOfAccountsSeeder.cs`).

**Constraints.** Tenant isolation; sub-account scoping/consolidation; multi-currency balances reported in tenant default currency (FX revaluation handling is OQ-102-2).

**Out of scope.** Comparative multi-period sheets beyond one prior period, notes to financial statements, audit sign-off workflow, FX revaluation postings.

**Risks.** Opening balances missing for tenants that started mid-year (sheet won't balance); retained-earnings calculation errors; tenants with custom account types.

---

## 2. Product requirements (→ PRD)

**User stories**
- *As an owner,* I want to see my assets, liabilities and equity as of any date, so I can judge financial health.
- *As an accountant,* I want to export it and see an obvious "out of balance" warning, so I can fix postings.

**Functional requirements**
| ID | Requirement |
|---|---|
| FR-102-1 | New route `/reports/balance-sheet`, linked from the hub card; guarded by report permission. |
| FR-102-2 | "As of" date picker (default today in tenant timezone). |
| FR-102-3 | Sections: Assets (current / non-current), Liabilities (current / non-current), Equity; each account row shows code, name, balance; subtotals and totals. |
| FR-102-4 | Equity includes **current-period net income** (revenue − expenses to date, or since fiscal-year start per OQ-102-1) as a computed "Retained earnings / current year" line. |
| FR-102-5 | Display check line "Assets = Liabilities + Equity"; if difference ≠ 0 show a prominent warning with the amount and a link to the General Ledger. |
| FR-102-6 | Optional comparison column (previous month-end or previous year-end). |
| FR-102-7 | Sub-account filter: single branch or consolidated. |
| FR-102-8 | Export to Excel (reuse AR-aging export pattern) and PDF. |
| FR-102-9 | Drill-down: clicking an account opens the General Ledger filtered to that account and date range. |
| FR-102-10 | Loading, empty ("No postings yet"), and error states. |

**Non-functional.** NFR-102-1 p95 < 2 s for 50k journal lines; NFR-102-2 no cross-tenant leakage; NFR-102-3 amounts reconcile to the cent with the General Ledger; NFR-102-4 accessible table.

**Permissions.** As CVA-101.

**Data/API.** New `GET /api/reports/balance-sheet?asOf=YYYY-MM-DD&compareTo=&subAccountId=`. Response: sections → accounts → balance, plus `totals {assets, liabilities, equity, difference}` and `generatedAt`. Balance = Σ(debit − credit) for normal-debit accounts, inverted for credit-normal; use posted, non-deleted lines up to end of `asOf`.

**Open questions**
- OQ-102-1: Fiscal year start (calendar year vs custom)? Where is it configured?
- OQ-102-2: How are foreign-currency balances revalued (historic rate vs period-end)?
- OQ-102-3: Account-type → section mapping for current vs non-current (by account code range or a new flag?).

---

## 3. Current state

- `ReportsPage.tsx` renders a "Balance Sheet" card (`reportTypes[1]`) with no handler; no route, page or endpoint exists.
- Data is available: `journal_entries`, `journal_entry_lines`, `chart_of_accounts` (`AccountType`, `AccountCode`, hierarchy via `ParentId`); `GeneralLedgerController` already aggregates by account.

## 4. Acceptance criteria

- **AC-102-1** Given postings that balance, When as-of = today, Then Assets = Liabilities + Equity and difference shows 0.00.
- **AC-102-2** Given an as-of date before an entry's date, Then that entry is excluded.
- **AC-102-3** Given revenue and expense postings exist, Then equity includes current-period net income.
- **AC-102-4** Given data is deliberately unbalanced in a test fixture, Then the warning banner appears with the difference.
- **AC-102-5** Given tenant A and B, Then each sees only own balances.
- **AC-102-6** Given a sub-account is selected, Then only its lines are included; "consolidated" sums all.
- **AC-102-7** Export file totals equal on-screen totals.

---

## 5. Development prompt

```text
Repo: Coeurva monorepo (see docs/tickets/README.md "Shared technical context").
TASK: CVA-102 — implement the Balance Sheet report.

1. Study backend/Services/ChartOfAccountsSeeder.cs (account types/codes), Entities/ChartOfAccount.cs, JournalEntry(+Line), Controllers/GeneralLedgerController.cs and Controllers/ReportsController.cs (QueryPLLinesAsync, ConsolidatedReportPivot) to match conventions (Dapper SQL via DapperContext, tenant from ITenantContext).
2. Backend: add GET /api/reports/balance-sheet (asOf, optional compareTo, optional subAccountId). Put calculation in a pure, unit-testable static/service class (like ArAgingBuckets) — signs per normal balance, section mapping, retained earnings/current-year income, difference check. Return DTOs in DTOs/Reports. Policy: same as other report endpoints per README OQ-R1.
3. Frontend: add pages/reports/BalanceSheet.tsx and route /reports/balance-sheet (wrap in RequireRole 'view:reports'); as-of picker; sections; out-of-balance banner; drill-down links to /accounting/ledger with filters; Excel export (follow ArAging export) and PDF.
4. Link the Reports hub card to the route (coordinate with CVA-101).
5. Document account-type → section mapping decisions in code comments and in the PR; resolve OQ-102-1..3 or implement the stated default (calendar fiscal year, historic-rate balances in default currency, section mapping by AccountType + code range) and flag them.
6. Add tests (ticket section 6). Run lint, unit tests, build, e2e.
```

## 6. Testing prompt and test matrix

```text
Test CVA-102 (Balance Sheet).
Backend (xUnit BDD): unit-test the pure calculator with fixtures — simple balanced books, contra accounts (accumulated depreciation), negative balances, entries after as-of excluded, soft-deleted lines excluded, retained earnings math, difference ≠ 0 detection, sub-account filter, multi-tenant isolation (seed two tenants). Integration-test the endpoint auth for all four roles.
Frontend (Vitest): render with mocked response — sections, totals, warning banner, comparison column, drill-down href, export click; empty and error states.
E2E (Playwright, mocked API): navigate hub → Balance Sheet, change as-of date, export.
Property check: for random balanced journals, assets − (liabilities + equity) == 0.
```

| TC | Scenario | Expected | AC |
|---|---|---|---|
| TC-102-1 | Balanced books | difference 0.00 | AC-102-1 |
| TC-102-2 | Entry dated after as-of | excluded | AC-102-2 |
| TC-102-3 | Revenue/expense present | equity includes net income | AC-102-3 |
| TC-102-4 | Unbalanced fixture | warning shown | AC-102-4 |
| TC-102-5 | Two tenants | isolated | AC-102-5 |
| TC-102-6 | Sub-account vs consolidated | correct subsets | AC-102-6 |
| TC-102-7 | Contra account | reduces asset total | FR-102-3 |
| TC-102-8 | Export vs screen | identical totals | AC-102-7 |
| TC-102-9 | Role matrix | per OQ-R1 | README |

## 7. Definition of done and traceability

Shared DoD + all AC pass + OQ-102-1..3 answered or defaults documented.
**Traceability:** Objective "complete statement set" → FR-102-1…10 → AC-102-1…7 → TC-102-1…9.
**Files likely touched:** `backend/Controllers/ReportsController.cs` (or new `BalanceSheetController`), `backend/Services/BalanceSheetCalculator.cs` (new), `backend/DTOs/Reports/`, `frontend/src/pages/reports/BalanceSheet.tsx` (new), `frontend/src/App.tsx`, `tests/BalanceSheetBddTests.cs` (new).
