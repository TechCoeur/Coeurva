# CVA-104 — BIR Tax Report (VAT / income-tax summaries)

| Field | Value |
|---|---|
| Type | Feature |
| Proposed priority | P3 (high value for PH market, but needs tax-advisor input first) |
| Size | L |
| Epic | Financial Reporting / Compliance |
| Journey stage | 6 · Insight & Reports (amber box: "BIR Tax Report — card only") |
| Roles | Owner, Accountant (view/export) |
| Depends on | CVA-101; sign-off from a Philippine tax professional |

**Summary:** Provide tax *summaries* (VAT output/input, percentage tax, withholding, income-tax base) per period, drawn from invoices and journal lines tagged with tax treatment, to help tenants prepare BIR returns.

> **Scope guardrail:** this ticket produces **decision-support summaries and exports**. It does **not** e-file with BIR and must not claim to produce official forms until validated (OQ-104-1). Tax rules below are **(proposed)** and must be confirmed by a qualified tax advisor.

---

## 1. Business context (→ BRD)

**Problem.** Tenants are Philippine MSMEs. Preparing quarterly VAT / percentage-tax and annual income-tax figures from raw ledgers is slow and error-prone; the product already stores BIR-standard account codes and a `TaxTreatment` field but exposes no tax view.

**Business objective.** Make Coeurva the place where an MSME (or its bookkeeper) gets period tax figures in minutes, strengthening the "BIR-ready accounting" positioning.

**Stakeholders.** Owner, accountant/bookkeeper, external tax practitioner, TechCoeur compliance/legal reviewer, product owner.

**Value / success (proposed).** Time to prepare a quarterly VAT summary reduced from hours to < 10 min; summary totals match accountant's manual computation on a validation set of ≥ 10 real tenants (tolerance ±₱1).

**Assumptions.** `ChartOfAccount.TaxTreatment` and invoice line tax data can express VAT-able / zero-rated / exempt / non-VAT; tenant's VAT status is known or configurable.

**Constraints.** Regulatory accuracy; auditability (every figure drills to source documents); tenant isolation; TIN is PII (encrypted) — handle per `docs/PII_FIELDS.md`.

**Out of scope.** E-filing/eFPS/EIS integration, official form PDFs, withholding certificates (2307) generation (candidate follow-up), payroll taxes.

**Risks.** **Legal/compliance exposure** if figures are wrong or presented as official; rule changes by BIR; incomplete tax data on historical invoices.

---

## 2. Product requirements (→ PRD)

**User stories**
- *As an owner,* I want the VAT I collected and paid this quarter, so I know what I owe.
- *As an accountant,* I want each figure to drill down to invoices/entries and export to Excel, so I can verify and file.

**Functional requirements**
| ID | Requirement |
|---|---|
| FR-104-1 | Route `/reports/bir`; quarter/month period selector aligned to BIR filing periods. |
| FR-104-2 | Tenant tax profile: VAT-registered vs non-VAT (percentage tax), TIN, registered address (extends Settings → Profile; TIN stays encrypted). |
| FR-104-3 | **VAT summary** (if VAT-registered): taxable sales, zero-rated, exempt, output VAT; purchases/expenses with input VAT; VAT payable/(creditable). |
| FR-104-4 | **Percentage tax summary** (if non-VAT): gross receipts and tax at the configured rate (default **3%** — proposed; confirm current rate). |
| FR-104-5 | **Income-tax base summary:** gross income, allowable expenses, taxable income estimate (method = itemised; optional 8% option is OQ-104-3). |
| FR-104-6 | Every figure is clickable → list of contributing invoices/journal lines. |
| FR-104-7 | Excel export with sheet per section and a "Prepared by Coeurva — for review, not an official BIR form" footer. |
| FR-104-8 | Warning panel for data-quality gaps (invoices with no tax treatment, missing client TIN where needed). |
| FR-104-9 | Disclaimer text visible on screen and in exports (wording approved by legal). |

**Non-functional.** NFR-104-1 deterministic/reproducible results for a given as-of date (snapshot timestamp displayed); NFR-104-2 p95 < 3 s for a quarter; NFR-104-3 role-restricted, access logged to audit log; NFR-104-4 no TIN in logs.

**Data/API.** `GET /api/reports/bir/vat-summary|percentage-tax|income-tax?from&to`; tenant tax profile fields on `tenants` (migration). Use `ChartOfAccount.TaxTreatment` and invoice line tax rate; add missing tax columns only if the current model can't express VAT status.

**Open questions**
- OQ-104-1: Do we ever generate official-form layouts (2550Q, 2551Q, 1701Q…) or only summaries?
- OQ-104-2: Who validates rules (tax advisor name/date) and how often are rates reviewed?
- OQ-104-3: Support the optional 8% income-tax regime for qualified self-employed?
- OQ-104-4: Treatment of withholding taxes (creditable withholding) — tracked? (needs account structure)

---

## 3. Current state

- `ReportsPage.tsx` "BIR Tax Report" card (`reportTypes[3]`, subtitle "VAT, income tax summaries") has no handler; no route, page, endpoint or tax-profile settings.
- Building blocks exist: BIR-standard chart seeded by `ChartOfAccountsSeeder`, `ChartOfAccount.TaxTreatment` (default `"none"`), `Tenant.Tin` (encrypted), `Contact.Tin` (encrypted). The `Tenant.BusinessType` field exists, but VAT-registration status does not.

## 4. Acceptance criteria

- **AC-104-1** Given a VAT-registered tenant with ₱112,000 VAT-inclusive sales at 12%, Then taxable sales ₱100,000 and output VAT ₱12,000 (rate configurable).
- **AC-104-2** Given input VAT on a purchase, Then VAT payable = output − input and shows creditable when negative.
- **AC-104-3** Given a non-VAT tenant, Then the VAT section is hidden and percentage tax is shown.
- **AC-104-4** Given zero-rated and exempt sales, Then they appear in their own lines and carry no output VAT.
- **AC-104-5** Every total drills down to documents whose sum equals the total.
- **AC-104-6** Invoices lacking tax treatment appear in the data-quality panel.
- **AC-104-7** Exports contain the disclaimer; on-screen disclaimer is visible.
- **AC-104-8** Report access and export are recorded in the audit log; TIN is masked on screen unless Owner.

---

## 5. Development prompt

```text
Repo: Coeurva monorepo (docs/tickets/README.md shared context; docs/PII_FIELDS.md for TIN handling).
TASK: CVA-104 — BIR tax summaries. DO NOT start coding tax logic until the rates/rules in the ticket (proposed) are confirmed by product/tax advisor; if unconfirmed, implement rates as configuration (not constants) and document them.

1. Read ChartOfAccount.TaxTreatment usage, ChartOfAccountsSeeder, Invoice/InvoiceLineItem (tax fields?), Tenant (Tin, BusinessType), SettingsController + Settings/Profile.tsx.
2. Schema: add tenant tax profile (vat_registered, tax_regime, percentage_tax_rate) via EF migration; add anything missing to capture VAT classification per invoice line / expense account. Keep TIN encrypted.
3. Backend: pure calculator classes for VAT, percentage tax and income-tax base (unit-testable, rounding rules documented, half-up to centavo); endpoints under /api/reports/bir/*; drill-down endpoint returning source documents; write an audit entry on access/export.
4. Frontend: Settings → Profile tax section; pages/reports/BirTaxReport.tsx; drill-down drawer; data-quality panel; Excel export with disclaimer.
5. Provide a fixtures file of sample scenarios (with expected figures) for the tax advisor to validate.
6. Tests per ticket section 6. Do not log TINs. Do not describe outputs as official BIR forms.
```

## 6. Testing prompt and test matrix

```text
Test CVA-104. Build a scenario-based test set (table-driven) the tax advisor can review: VAT-inclusive vs exclusive pricing, zero-rated, exempt, mixed invoices, credit/void invoices, input VAT on expenses, quarter boundaries (Asia/Manila), rounding to centavo, foreign-currency invoices converted at invoice FX rate, non-VAT percentage tax, negative VAT payable. Verify drill-down sums equal totals. Authorization: Owner/Accountant allowed, others 403; audit log entry written; TIN masked for non-owners and absent from logs. Isolation: two tenants. Frontend: conditional sections by tax profile, disclaimer present, data-quality panel. E2E: set tax profile → view → export.
Have the tax advisor sign the scenario table; attach sign-off to the PR.
```

| TC | Scenario | Expected | AC |
|---|---|---|---|
| TC-104-1 | VAT-inclusive ₱112,000 | Base 100,000; VAT 12,000 | AC-104-1 |
| TC-104-2 | Input > output | Creditable shown | AC-104-2 |
| TC-104-3 | Non-VAT tenant | Percentage tax only | AC-104-3 |
| TC-104-4 | Zero-rated/exempt | Separate lines, 0 VAT | AC-104-4 |
| TC-104-5 | Drill-down sums | Equal totals | AC-104-5 |
| TC-104-6 | Missing tax treatment | In quality panel | AC-104-6 |
| TC-104-7 | Disclaimer | On screen + export | AC-104-7 |
| TC-104-8 | Audit + PII | Logged; TIN masked | AC-104-8 |
| TC-104-9 | FX invoice | Converted at stored rate | FR-104-3 |

## 7. Definition of done and traceability

Shared DoD + advisor sign-off attached + legal-approved disclaimer + OQ-104-1..4 in decision log.
**Traceability:** Objective "BIR-ready summaries in minutes" → FR-104-1…9 → AC-104-1…8 → TC-104-1…9.
**Files likely touched:** new migration, `backend/Entities/Tenant.cs`, `backend/Services/Tax/*` (new), `ReportsController.cs`, `frontend/src/pages/settings/Profile.tsx`, `frontend/src/pages/reports/BirTaxReport.tsx` (new), `tests/BirTaxBddTests.cs` (new).
