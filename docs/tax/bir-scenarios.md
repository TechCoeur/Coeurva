# BIR tax summary — scenario table for tax-advisor sign-off (CRVA-97)

> **Status: PROPOSED rules — not yet validated.** Rates are tenant configuration (default VAT 12%, percentage tax 3%),
> never constants. Output is a decision-support summary, not an official BIR form. Rounding: half-up to the centavo per document.
> Executable form: `tests/BirTaxBddTests.cs`. Advisor name / sign-off date: ______________________ (attach to PR)

| # | Scenario | Inputs | Expected |
|---|---|---|---|
| 1 | VAT-inclusive sale | Net ₱100,000 + VAT ₱12,000 (invoice total ₱112,000), VATable | VATable sales ₱100,000; output VAT ₱12,000 |
| 2 | Input exceeds output | Output ₱12,000; VAT-inclusive purchases ₱224,000 @12% → input ₱24,000 | VAT creditable ₱12,000 |
| 3 | Output exceeds input | Output ₱12,000; purchases ₱11,200 gross → input ₱1,200 | VAT payable ₱10,800 |
| 4 | Non-VAT tenant | Receipts ₱100,000, rate 3% | Percentage tax ₱3,000; no VAT section |
| 5 | Zero-rated / exempt | ₱50,000 zero-rated, ₱30,000 exempt | Own lines; output VAT 0 |
| 6 | Unclassified invoice | 0% tax, no classification | Counted as "unclassified", listed in data-quality panel |
| 7 | Foreign currency | USD 100 + USD 12 tax @ ₱56.785 | Sales ₱5,678.50; output VAT ₱681.42 |
| 8 | Rounding | VAT-inclusive gross ₱1.05 @12% | Net ₱0.94, VAT ₱0.11 (half-up; net + VAT = gross) |
| 9 | Income-tax base (itemised) | Income ₱10,000; expenses ₱4,000 | Taxable income estimate ₱6,000 |

## Assumptions to confirm
1. **Output VAT** = the tax recorded on each non-draft, non-void invoice issued in the period (Asia/Manila date), converted at the invoice's stored FX rate.
2. **Input VAT** = expense-account debit lines on accounts flagged `vat_input`, treated as VAT-inclusive and split at the configured rate (no per-purchase input-VAT field exists yet).
3. **Percentage-tax base** = gross receipts of the period (invoice net + tax) — confirm vs. cash basis.
4. **Income-tax base** = posted revenue minus expense/COGS ledger movements; the optional 8% regime is not supported (OQ-104-3). Withholding taxes are not tracked (OQ-104-4).
5. Credit notes are not modelled; voided invoices are excluded.
