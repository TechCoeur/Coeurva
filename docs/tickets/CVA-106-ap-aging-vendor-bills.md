# CVA-106 — Vendor Bills and AP Aging

| Field | Value |
|---|---|
| Type | Feature / Epic |
| Proposed priority | P2 |
| Size | XL (suggest 4 sub-tasks, §5) |
| Epic | Accounts Payable |
| Journey stage | 6 · Insight & Reports (amber box: "AP Aging — page is static mock") |
| Roles | Owner, Accountant (full); Staff (create bills — OQ-106-2); Viewer (read) |
| Depends on | — (reuses AR aging bucket logic) |

**Summary:** `/reports/ap-aging` currently says "Vendor Bills — Coming Soon". There is no vendor or bill concept in the data model. Build vendor bills (what the business owes), payments against them, automatic ledger postings, and the AP Aging report.

---

## 1. Business context (→ BRD)

**Problem.** The product handles money *in* (invoices, payments, AR aging) but not money *out*. Owners cannot track what they owe suppliers, plan payments, or see payables on the balance sheet; `ExpenseRecord` exists but is a bare description/amount with no vendor, due date or payment status.

**Business objective.** Complete the cash cycle (receivables **and** payables) so MSMEs can run bookkeeping fully in Coeurva; enable accurate Balance Sheet / Cash Flow (CVA-102/103) and unlock vendor-payment insights.

**Stakeholders.** Owner, accountant/bookkeeper, staff who enter bills, vendors (indirect), TechCoeur product.

**Value / success (proposed).** ≥ 50% of active tenants record ≥ 1 vendor bill within 60 days of release; AP balance on the Balance Sheet equals AP Aging total (delta 0.00); late-payment penalties reported by pilot tenants decrease.

**Assumptions.** A vendor can be modelled alongside clients (`Contact`) or as its own entity (OQ-106-1); the chart of accounts has an Accounts Payable control account (verify in seeder).

**Constraints.** Tenant isolation; multi-currency bills with FX; PII on vendors (TIN, bank account) encrypted; audit log on all state changes; soft-delete convention (`SoftDeletableEntity`).

**Out of scope (initial).** Purchase orders, 3-way matching, OCR/bill capture, automated bank payments, recurring bills, approval workflows (list as follow-ups).

**Risks.** Largest-scope ticket here; double-counting with existing `ExpenseRecord`; migration of existing expenses; accounting-posting errors.

---

## 2. Product requirements (→ PRD)

**User stories**
- *As an owner,* I record a supplier bill with due date so I never miss a payment.
- *As an accountant,* I record a payment against a bill (partial or full) and it posts to the ledger.
- *As an owner,* I open AP Aging to see what I owe by age bucket and to which vendors.

**Functional requirements**
| ID | Requirement |
|---|---|
| FR-106-1 | **Vendors:** CRUD (name, contact, TIN, bank details, terms); list/search; soft delete; PII encrypted per `docs/PII_FIELDS.md`. |
| FR-106-2 | **Bills:** create/edit/void with vendor, bill number, bill date, due date, line items (description, account, amount, tax), currency (+ FX rate), notes, attachment (storage service). Status: draft → open → partially paid → paid → void; overdue derived from due date. |
| FR-106-3 | **Posting:** approving a bill auto-creates a balanced journal entry (Dr expense/asset lines, Cr Accounts Payable); voiding reverses it. |
| FR-106-4 | **Bill payments:** record full/partial payment (date, method, reference, bank/cash account); posts Dr Accounts Payable, Cr cash/bank; idempotent (reuse `[Idempotent]` pattern). |
| FR-106-5 | **AP Aging report** `/reports/ap-aging`: as-of date; buckets Current / 31–60 / 61–90 / 90+ (reuse `ArAgingBuckets` semantics, generalise the class); by vendor with drill-down; totals; Excel export. |
| FR-106-6 | Navigation: "Bills" and "Vendors" entries (permission-gated); AP Aging linked from hub; dashboard card "Bills due this week" (optional). |
| FR-106-7 | Migration/bridge for existing `ExpenseRecord` (leave as-is, or link; decision OQ-106-3). |
| FR-106-8 | Sub-account scoping on bills, vendors (optional) and reports. |
| FR-106-9 | Audit log entries for create/approve/void/pay. |
| FR-106-10 | Empty/loading/error states; replace the current "Coming Soon" card. |

**Non-functional.** NFR-106-1 aging p95 < 2 s with 20k bills; NFR-106-2 postings atomic (transaction); NFR-106-3 isolation; NFR-106-4 chain-hash integrity unaffected (see `ChainHashService` if journal entries are hash-chained).

**Permissions (proposed).** Owner/Accountant: all; Staff: create draft bills, no approve/pay (OQ-106-2); Viewer: read.

**Data model (new).** `vendors`, `bills`, `bill_line_items`, `bill_payments` (+ migration, RLS policies per `docs/RLS_TEST_QUERIES.sql` conventions).

**Open questions**
- OQ-106-1: Separate Vendor entity vs reuse `Contact` with a type flag? (Recommend separate for clarity — decision needed.)
- OQ-106-2: Who may approve/pay bills? Approval threshold?
- OQ-106-3: What happens to existing `ExpenseRecord` rows?
- OQ-106-4: Withholding tax on vendor payments (links to CVA-104)?

---

## 3. Current state

- `frontend/src/pages/reports/ApAging.tsx` (24 lines): static "Vendor Bills — Coming Soon" card.
- `Entities/ExpenseRecord.cs`: description, amount, date, sub-account only; used by `ExpenseRecordRepository` (no UI found in routes).
- No vendor/bill entities, controllers, or posting logic. Reusable: `ArAgingBuckets`, `ReportsController` AR aging + export pattern, `AutoJournalService`, `PaymentRecorder` idempotency, `StorageService`.

## 4. Acceptance criteria

- **AC-106-1** Given a bill ₱10,000 due in 45 days, When as-of = today, Then it is "Current"; at 60 days past due it is "31–60".
- **AC-106-2** Given a bill is approved, Then a balanced journal entry exists (Dr expense, Cr AP) and AP balance on the Balance Sheet rises by the amount.
- **AC-106-3** Given a partial payment ₱4,000, Then bill status = partially paid, outstanding ₱6,000, and a payment entry (Dr AP, Cr cash) exists.
- **AC-106-4** Given the payment request is replayed with the same idempotency key, Then only one payment is recorded.
- **AC-106-5** Given a voided bill, Then its postings are reversed and it is excluded from aging.
- **AC-106-6** AP Aging total equals Σ outstanding open bills equals the AP control account balance.
- **AC-106-7** Tenants are isolated; Staff cannot approve/pay (per OQ-106-2).
- **AC-106-8** Vendor TIN/bank account are encrypted at rest and absent from logs.

---

## 5. Development prompt

```text
Repo: Coeurva monorepo (docs/tickets/README.md shared context; follow docs/TENANT_ISOLATION_CHECKLIST.md and docs/PII_FIELDS.md).
TASK: CVA-106 — Vendor Bills and AP Aging. Work as four sequential PRs; do not mix.

106a Data + API for vendors: entity Vendor (SoftDeletableEntity, tenant-scoped, [Pii] on tin/bank), EF configuration + migration + RLS policy, VendorsController (CRUD, search), DTOs, tests.
106b Bills: Bill, BillLineItem, BillPayment entities + migration; BillsController (create/edit draft, approve, void, list/filter, detail); BillPostingService producing balanced journal entries via the existing journal/ledger services (see AutoJournalService, LedgerService); BillPayments endpoint reusing the [Idempotent] pattern from PaymentsController/PaymentRecorder; audit entries; attachment via StorageService.
106c AP Aging: generalise ArAgingBuckets (or add ApAgingBuckets sharing the classifier), GET /api/reports/ap-aging (+export) following ReportsController AR pattern; replace ApAging.tsx with the real report (as-of date, by-vendor rows, drill-down, export).
106d Frontend: Vendors and Bills pages (list, create/edit form with line items and FX, detail with payments and status timeline), sidebar entries gated by role, dashboard "bills due" card (optional).
Resolve OQ-106-1..4 or state the default you took (separate Vendor entity; Staff may create drafts only; leave ExpenseRecord untouched).
Rules: every query filters by TenantId from ITenantContext; money as decimal with the same rounding as invoices; posting and status change in one DB transaction; never log PII.
Finish each PR with tests (ticket section 6), lint/build/test green.
```

## 6. Testing prompt and test matrix

```text
Test CVA-106.
Backend (xUnit BDD, follow ArAgingBddTests/PaymentsBddTests): bucket classification at boundaries (30/31, 60/61, 90/91 days), partial/full payments, overpayment rejected, void reversal, FX bill with rate, idempotent replay, soft-deleted vendor with open bills (blocked), tenant isolation on every endpoint (two tenants), role matrix, atomicity (simulate failure mid-posting → nothing persisted), AP report total == AP control account balance (property test over random bill/payment sequences), PII encryption round-trip and log scan.
Frontend (Vitest): vendor/bill forms validation (required fields, line totals), status timeline, aging table + drill-down, export click, permission-gated buttons, empty/error states.
E2E (Playwright mocked API): create vendor → create bill → approve → pay partially → see it in AP Aging.
Migration test: apply/rollback on a copy of staging; existing data untouched.
```

| TC | Scenario | Expected | AC |
|---|---|---|---|
| TC-106-1 | Bucket boundaries | Correct bucket | AC-106-1 |
| TC-106-2 | Approve bill | Balanced entry, AP up | AC-106-2 |
| TC-106-3 | Partial payment | Outstanding reduced; entry posted | AC-106-3 |
| TC-106-4 | Replay payment | Single record | AC-106-4 |
| TC-106-5 | Void bill | Reversal; not in aging | AC-106-5 |
| TC-106-6 | AP report == control account | Delta 0.00 | AC-106-6 |
| TC-106-7 | Role matrix / isolation | Enforced | AC-106-7 |
| TC-106-8 | PII | Encrypted, not logged | AC-106-8 |
| TC-106-9 | Failure mid-posting | Rolled back | NFR-106-2 |

## 7. Definition of done and traceability

Shared DoD + migrations reviewed + each sub-PR merged + OQ-106-1…4 recorded.
**Traceability:** Objective "complete the cash cycle" → FR-106-1…10 → AC-106-1…8 → TC-106-1…9.
**Files likely touched:** new entities/migrations/controllers/services, `backend/Services/ArAgingBuckets.cs`, `ReportsController.cs`, `frontend/src/pages/reports/ApAging.tsx`, new `pages/vendors/*`, `pages/bills/*`, `Sidebar.tsx`, `App.tsx`, tests under `tests/`.
