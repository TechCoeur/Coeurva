# Vendor Bills & AP Aging (CRVA-99)

## Decisions (defaults for the ticket's open questions — need sign-off)
| OQ | Default implemented |
|---|---|
| OQ-106-1 | Separate `vendors` table (not `Contact`). |
| OQ-106-2 | Staff create/edit **draft** bills and vendors; Accountant/Owner approve, void and pay; Viewer read-only. No approval threshold. |
| OQ-106-3 | `ExpenseRecord` left untouched (no bridge). |
| OQ-106-4 | Withholding tax on vendor payments is **not** modelled. Input VAT is derived by the BIR report (CRVA-97) from `vat_input` expense accounts the bill lines post to. |

## Behaviour
- Approve posts Dr expense/asset lines (grouped by account), Cr 2010 Accounts Payable, in one transaction with the status change.
- Payments post Dr 2010, Cr the chosen cash/bank asset account (default 1010). `[Idempotent]` (Idempotency-Key header) protects replays. Overpayment is rejected.
- Void bill: reverses the posting; blocked while active payments exist (void the payment first). Void payment reverses its entry and restores the balance/status.
- Foreign-currency bills are booked in PHP at the rate stamped on the bill; payments settle at the same rate, so no FX gain/loss is posted (the final settlement clears rounding residue exactly).
- AP Aging uses the AR bucket classifier; the response includes the 2010 ledger balance and the difference for reconciliation.

## Not built (follow-ups)
Attachments on bills (StorageService), dashboard "bills due" card, FX gain/loss on bill settlement, recurring bills, approval thresholds, per-vendor drill-through page, Playwright e2e.
All SQL is untested against a real database in this environment (DB tests skip without `TEST_DATABASE_URL`).
