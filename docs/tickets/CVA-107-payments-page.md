# CVA-107 — Payments page: wire to real payments

| Field | Value |
|---|---|
| Type | Bug (misleading UI) + Feature |
| Proposed priority | **P1** — fabricated payment figures and client names are shown to every tenant |
| Size | M |
| Epic | Payments & Collections |
| Journey stage | 4 · Getting Paid (amber box: "/payments page — static mock numbers") |
| Roles | Owner, Accountant (view + record); Staff (record — existing `record:payment`); Viewer (view) |
| Depends on | — |

**Summary:** `/payments` shows invented totals (₱298,750 received, GCash 42%…) and a fake transaction list (Lim Enterprises, Reyes Corp…). Real payment data and endpoints already exist. Make the page show the tenant's actual payments, summaries and an actual "Record payment" action.

---

## 1. Business context (→ BRD)

**Problem.** The page every tenant uses to check "did my client pay?" displays someone else's fictional data. Real payments (offline and via PayMongo/Xendit/HitPay) are only visible per-invoice. Owners can't see collections at a glance or reconcile gateway payouts.

**Business objective.** One trustworthy place to monitor collections, payment-method mix and FX receipts; reduces time chasing "did X pay?" and supports reconciliation.

**Stakeholders.** Owner, accountant, staff recording cash/bank payments, TechCoeur support (payment disputes).

**Value / success (proposed).** Zero hardcoded payment data; "Received this month" equals Σ payments in period (delta 0.00); support tickets "payment not showing" reduced; ≥ 70% of tenants with ≥ 1 payment open the page monthly.

**Assumptions.** `payments` rows are written by `PaymentRecorder` for both gateway webhooks and manual entries (`PaymentType`, `Provider`, `Method` fields).

**Constraints.** Tenant isolation; multi-currency (`Currency`, `ForeignAmount`, `FxRate`); idempotent recording (existing `[Idempotent]`); audit logging; sub-account scoping.

**Out of scope.** Refunds/chargebacks, payouts reconciliation to bank statements (exists separately in Reconciliation), gateway fee accounting.

**Risks.** No explicit "pending/cleared" status exists on `Payment` — the mock's "Pending clearance" metric may not be derivable (OQ-107-1). Large payment volumes need pagination.

---

## 2. Product requirements (→ PRD)

**User stories**
- *As an owner,* I see this month's collections and which methods clients use.
- *As an accountant,* I filter transactions by date, method, client and invoice, and export them.
- *As staff,* I record an offline payment (cash, bank transfer, cheque) against an invoice.

**Functional requirements**
| ID | Requirement |
|---|---|
| FR-107-1 | Page subtitle and period come from a period selector (default current month, tenant timezone); no hardcoded month. |
| FR-107-2 | Metric cards from real data: **Received this period**, **vs previous period %**, **FX received (PHP equivalent)**, and **Pending** only if a status exists (OQ-107-1; otherwise replace the card with "Awaiting payment" = open invoice balance, linking to AR aging). |
| FR-107-3 | "Payment methods" breakdown by `Method` / `Provider` (e.g. GCash, Maya, Card, Bank transfer, Cash) with amount and share; unknown methods grouped as "Other". |
| FR-107-4 | "FX payments summary" lists foreign currencies with foreign amount, PHP equivalent, and the rate date used. |
| FR-107-5 | Transaction history table: date, invoice (link to `/invoices/:id`), client (from invoice), method/provider, amount (+ foreign amount/currency tag), reference number, recorded by, type (online/offline). Server-side pagination, sorting, and filters (date, method, client, invoice no., type). |
| FR-107-6 | "Record payment" opens a modal: invoice (searchable, only payable statuses), amount (≤ outstanding unless OQ-107-2), date, method, reference, notes, FX fields when invoice currency differs; uses `POST /invoices/{id}/payments` or `POST /payments`; sends an idempotency key; role-gated by `record:payment`. |
| FR-107-7 | Row action: delete/void payment for Accountant+ (existing `DELETE /payments/{id}`) with confirmation and audit entry. |
| FR-107-8 | Export transactions (CSV/Excel) for the selected filters. |
| FR-107-9 | Loading skeleton, empty state ("No payments in this period" with Record payment CTA), error + retry. |
| FR-107-10 | Remove all hardcoded names, invoice numbers, peso literals and "June 2026" text. |

**Non-functional.** NFR-107-1 list p95 < 1.5 s at 50k payments (paginated); NFR-107-2 isolation; NFR-107-3 amounts match invoice detail and ledger; NFR-107-4 accessible tables/modals.

**Permissions.** View: Viewer+. Record: Staff+ (existing `record:payment`; backend `AccountantOrAbove` today — **mismatch to resolve, OQ-107-3**). Delete: Accountant+.

**Data/API.** Existing: `GET /payments`, `POST /payments`, `POST /invoices/{id}/payments`, `GET /invoices/{id}/payments`, `DELETE /payments/{id}`. Likely new: `GET /payments/summary?from&to` (totals, by-method, by-currency, previous period) and server-side paging/filters on `GET /payments` including client name via invoice join.

**Open questions**
- OQ-107-1: Is a pending/cleared status needed (e.g. bank transfers awaiting confirmation)? If yes, add `Status` to `Payment`.
- OQ-107-2: Allow overpayment/credit balance?
- OQ-107-3: Frontend allows Staff to record payments; backend requires Accountant. Which is intended?

---

## 3. Current state

- `frontend/src/pages/PaymentsPage.tsx` (141 lines): no API calls; hardcoded metric cards, method tiles (GCash 42%, Maya 30%, Card 18%, Bank 10%), FX table (USD/SGD), and transactions (INV-043 Lim Enterprises, INV-041 Reyes Corp, INV-039 Morales & Co.). "Record payment" button has no handler. Rate note "as of Jun 9, 2026".
- Backend `PaymentsController`: policy `ViewerOrAbove` on the controller; `POST` and `DELETE` are `AccountantOrAbove`; `GET /payments` returns all rows with no paging/filtering. `Payment` has `Method`, `Provider`, `PaymentType`, `Currency`, `ForeignAmount`, `FxRate`, `InvoiceId`, `RecordedBy` but **no client name or status**.
- Invoice detail already shows real payments per invoice and a record-payment flow (reuse its form/logic).

## 4. Acceptance criteria

- **AC-107-1** Given tenant A recorded ₱5,000 GCash and ₱10,000 bank payments this month, Then metrics show ₱15,000 and the method split 33%/67%.
- **AC-107-2** Given tenant B has none, Then the empty state shows (no tenant A data).
- **AC-107-3** Given a USD payment, Then the FX summary shows USD amount and PHP equivalent using the stored rate.
- **AC-107-4** Given a method filter = Bank transfer, Then only those rows and totals update.
- **AC-107-5** Given Record payment with a valid invoice and amount, Then the payment appears, the invoice status updates, and a replayed request creates no duplicate.
- **AC-107-6** Given an amount above the outstanding balance, Then validation blocks it (or follows OQ-107-2).
- **AC-107-7** Given a Viewer, Then no record/delete controls are shown and the API refuses mutations.
- **AC-107-8** `grep -n "Lim Enterprises\|Reyes Corp\|Morales\|June 2026\|₱[0-9]" frontend/src/pages/PaymentsPage.tsx` returns nothing.

---

## 5. Development prompt

```text
Repo: Coeurva monorepo (docs/tickets/README.md shared context).
TASK: CVA-107 — replace the static /payments page with live data.

1. Read frontend/src/pages/PaymentsPage.tsx, backend/Controllers/PaymentsController.cs, Services/PaymentRecorder.cs, Repositories payment repo, Entities/Payment.cs, the invoice detail payment flow (pages/invoices/InvoiceDetail.tsx), utils/currency.ts, hooks/useIdempotencyKey.ts and usePermissions.ts.
2. Backend: extend GET /payments with paging (page,pageSize), sorting, filters (from,to,method,provider,type,invoiceId,clientId) and include invoice number + client name via join; add GET /payments/summary?from&to (total, previousTotal, byMethod, byCurrency with PHP equivalents). Keep tenant filter from ITenantContext; add indexes if queries need them (migration). Resolve OQ-107-3 by aligning policy and frontend permission (default: keep AccountantOrAbove and update the frontend `record:payment` for staff — or the reverse; state your choice).
3. Frontend: rebuild PaymentsPage with period selector, metric cards, method tiles, FX table, paginated/filterable table, Record payment modal (extract the form from InvoiceDetail into a shared component), delete action, export, loading/empty/error states. Use useIdempotencyKey for POST. No hardcoded demo values.
4. If OQ-107-1 requires a payment status, add Payment.Status (default 'cleared' for existing rows) with a migration; otherwise replace the "Pending clearance" card per FR-107-2.
5. Tests per ticket section 6; run lint/unit/build/e2e.
```

## 6. Testing prompt and test matrix

```text
Test CVA-107.
Backend (xUnit BDD; extend PaymentsBddTests): summary math (totals, previous period, method grouping incl. null/unknown → Other, FX PHP equivalents), filters + paging + sorting, period boundaries (Asia/Manila), tenant isolation (two tenants), role matrix (viewer/staff/accountant/owner for GET/POST/DELETE), idempotent POST replay, overpayment rejection, invoice status transition on full/partial payment, delete reverses invoice amounts and posts audit entry.
Frontend (Vitest): loading/empty/error, metric rendering from mocked API, filter changes call API with correct params, Record payment validation and success refresh, permission-gated controls, regression test: no demo strings ("Lim Enterprises", "June 2026") rendered.
E2E (Playwright, mocked API): open /payments → filter → record payment → row appears → export.
```

| TC | Scenario | Expected | AC |
|---|---|---|---|
| TC-107-1 | Mixed methods | Totals and % correct | AC-107-1 |
| TC-107-2 | Other tenant empty | Empty state | AC-107-2 |
| TC-107-3 | FX payment | Foreign + PHP shown | AC-107-3 |
| TC-107-4 | Filter by method | Table + totals filtered | AC-107-4 |
| TC-107-5 | Record + replay | One payment; invoice updated | AC-107-5 |
| TC-107-6 | Overpay | Blocked | AC-107-6 |
| TC-107-7 | Viewer | Read-only | AC-107-7 |
| TC-107-8 | Demo-string scan | None | AC-107-8 |
| TC-107-9 | 50k rows paging | p95 < 1.5 s | NFR-107-1 |

## 7. Definition of done and traceability

Shared DoD + OQ-107-1…3 decided and logged.
**Traceability:** Objective "trustworthy collections view" → FR-107-1…10 → AC-107-1…8 → TC-107-1…9.
**Files likely touched:** `frontend/src/pages/PaymentsPage.tsx`, shared `RecordPaymentModal` (new), `pages/invoices/InvoiceDetail.tsx`, `hooks/usePermissions.ts`, `backend/Controllers/PaymentsController.cs`, payment repository, optional migration, `tests/PaymentsBddTests.cs`.
