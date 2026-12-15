# CVA-103 — Cash Flow statement

| Field | Value |
|---|---|
| Type | Feature |
| Proposed priority | P2 |
| Size | L |
| Epic | Financial Reporting |
| Journey stage | 6 · Insight & Reports (amber box: "Cash Flow — card only") |
| Roles | Owner, Accountant (view/export); Viewer (view) — OQ-R1 |
| Depends on | CVA-101, CVA-102 (shared account classification) |

**Summary:** Build the statement showing where cash came from and went (operating, investing, financing) for a period, reconciling opening to closing cash.

---

## 1. Business context (→ BRD)

**Problem.** Profitable MSMEs still run out of cash. The product shows invoices and P&L but no view of actual cash movement, so owners cannot see runway or why cash dropped.

**Business objective.** Let owners answer "where did my cash go?" and "how much cash will I have?" and complete the core statement set with CVA-101/102.

**Stakeholders.** Owner, accountant, lenders/investors (export consumers).

**Value / success (proposed).** Closing cash on the statement equals the sum of cash/bank account balances on the Balance Sheet (delta 0.00) for 100% of tenants; report used by ≥ 25% of owners monthly.

**Assumptions.** Cash and bank accounts are identifiable in the chart of accounts; payments post to a cash/bank account (verify in `PaymentRecorder` / `AutoJournalService`).

**Constraints.** Tenant isolation; multi-currency; must tie to the Balance Sheet.

**Out of scope.** Cash-flow forecasting/projection (could be a later AI feature), direct-method statement, budgeting.

**Risks.** Wrong classification of accounts into operating/investing/financing produces misleading statements; tenants with manual journal entries to cash that bypass invoices; non-cash items (depreciation) need correct add-back.

---

## 2. Product requirements (→ PRD)

**User stories**
- *As an owner,* I want a cash-flow statement for a period, so I know whether operations generate or burn cash.
- *As an accountant,* I want opening cash + net change = closing cash to tie to the Balance Sheet, so I can trust it.

**Functional requirements**
| ID | Requirement |
|---|---|
| FR-103-1 | Route `/reports/cash-flow`, linked from hub; period picker (same presets as CVA-101). |
| FR-103-2 | **Indirect method:** start from net income, add back non-cash items, adjust for working-capital changes (AR, AP, inventory, prepaid, accruals) = Net cash from operating activities. |
| FR-103-3 | Investing section (purchase/sale of fixed assets) and Financing section (loans, owner contributions/drawings) from account classification. |
| FR-103-4 | Opening cash, net change, closing cash; closing must equal cash+bank balances at period end (CVA-102). Show a warning if not. |
| FR-103-5 | A **cash accounts** definition: accounts flagged as cash/bank (chart-of-accounts flag or type) — configurable in Chart of Accounts UI if not derivable. |
| FR-103-6 | Account → cash-flow-category mapping stored with the chart (new column or mapping table) with sensible defaults seeded for BIR-standard accounts; editable by Owner/Accountant. |
| FR-103-7 | Sub-account filter; export Excel/PDF; drill-down to ledger. |
| FR-103-8 | Loading/empty/error states. |

**Non-functional.** NFR-103-1 p95 < 3 s for 12 months; NFR-103-2 isolation; NFR-103-3 reconciles to the cent with CVA-102.

**Data/API.** `GET /api/reports/cash-flow?from&to&subAccountId` → `{ operating:{netIncome, adjustments[], workingCapital[], total}, investing:{items[], total}, financing:{items[], total}, openingCash, netChange, closingCash, reconciliationDifference }`. May require a migration for the category mapping.

**Open questions**
- OQ-103-1: Indirect only, or also direct method?
- OQ-103-2: Where are cash accounts identified today? (Possibly by account code range — confirm.)
- OQ-103-3: Treatment of FX gains/losses and unrealised FX (`FxGainLossService`).
- OQ-103-4: Do tenants need a cash-flow *forecast* (vs historical statement)? Not in this ticket.

---

## 3. Current state

- `ReportsPage.tsx` "Cash Flow" card (`reportTypes[2]`) has no handler; no route/page/endpoint.
- Ledger data available; `ChartOfAccount` has `AccountType` and `TaxTreatment` but **no cash-flow category** field. Bank reconciliation (`Reconciliation.tsx`) imports bank transactions but they are not a source for this statement.

## 4. Acceptance criteria

- **AC-103-1** Given an invoice issued and paid in the period, Then net income increases, AR change adjusts it, and net operating cash equals the cash received.
- **AC-103-2** Given a fixed-asset purchase paid in cash, Then it appears under Investing as an outflow.
- **AC-103-3** Given owner capital injection, Then it appears under Financing as an inflow.
- **AC-103-4** Opening + net change = closing, and closing equals Balance Sheet cash at period end.
- **AC-103-5** Given depreciation expense, Then it is added back in Operating.
- **AC-103-6** Two tenants are isolated.
- **AC-103-7** Unmapped accounts are surfaced ("Uncategorised") rather than silently dropped.

---

## 5. Development prompt

```text
Repo: Coeurva monorepo (docs/tickets/README.md has shared context).
TASK: CVA-103 — implement the Cash Flow statement (indirect method). Prerequisite: CVA-102 classification and report conventions; read that ticket first.

1. Read ChartOfAccount entity/seeder, AutoJournalService, PaymentRecorder, FxGainLossService, ReportsController. Determine how cash/bank accounts can be identified; if impossible, design a minimal schema change (e.g. chart_of_accounts.cash_flow_category + is_cash_account) with an EF migration and seed defaults for existing system accounts.
2. Backend: pure calculator class (unit-testable) taking period ledger movements + opening balances and returning the statement; endpoint GET /api/reports/cash-flow. Ensure closing cash ties to the Balance Sheet calculator from CVA-102 (reuse it, don't duplicate).
3. Frontend: pages/reports/CashFlow.tsx + route; sections, totals, reconciliation warning, "Uncategorised" bucket with a link to Chart of Accounts to map them; Chart of Accounts UI gets the category selector (Owner/Accountant only).
4. Export Excel/PDF. Link from hub.
5. Document defaults for OQ-103-1..4 in the PR. Tests per ticket section 6. Run migrations locally only; do not apply to production.
```

## 6. Testing prompt and test matrix

```text
Test CVA-103. Backend: table-driven unit tests for the calculator (invoice+payment, prepaid, accrued expense, depreciation add-back, asset purchase, loan drawdown, owner drawings, FX gain/loss, soft-deleted lines, entries across period boundaries). Reconciliation test: calculator closing cash == CVA-102 balance-sheet cash for the same tenant/date across 50 randomly generated balanced ledgers. Auth + isolation tests (two tenants, four roles). Migration test: existing accounts get default categories; down-migration safe.
Frontend: Vitest for sections, warning banner, Uncategorised bucket; Chart of Accounts mapping control permission-gated. E2E: hub → Cash Flow → change period → export.
```

| TC | Scenario | Expected | AC |
|---|---|---|---|
| TC-103-1 | Paid invoice in period | Operating cash = cash received | AC-103-1 |
| TC-103-2 | Asset purchase | Investing outflow | AC-103-2 |
| TC-103-3 | Capital injection | Financing inflow | AC-103-3 |
| TC-103-4 | Reconciliation to balance sheet (random ledgers) | difference 0.00 | AC-103-4 |
| TC-103-5 | Depreciation | Added back | AC-103-5 |
| TC-103-6 | Two tenants | isolated | AC-103-6 |
| TC-103-7 | Unmapped account | Uncategorised shown | AC-103-7 |
| TC-103-8 | Role matrix | per OQ-R1 | README |

## 7. Definition of done and traceability

Shared DoD + migration reviewed + OQ-103-1..4 recorded.
**Traceability:** Objective "know where cash went" → FR-103-1…8 → AC-103-1…7 → TC-103-1…8.
**Files likely touched:** `backend/Entities/ChartOfAccount.cs`, new migration, `backend/Services/CashFlowCalculator.cs` (new), `ReportsController.cs`, `frontend/src/pages/reports/CashFlow.tsx` (new), `frontend/src/pages/accounting/ChartOfAccounts.tsx`, `tests/CashFlowBddTests.cs` (new).
