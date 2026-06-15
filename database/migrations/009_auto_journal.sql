-- Migration: 009_auto_journal
-- Description: Adds financial detail columns for auto journal entry generation

-- Invoice detail columns needed for double-entry breakdown
ALTER TABLE invoices
  ADD COLUMN IF NOT EXISTS subtotal        NUMERIC(19,4) NOT NULL DEFAULT 0,
  ADD COLUMN IF NOT EXISTS discount_amount NUMERIC(19,4) NOT NULL DEFAULT 0,
  ADD COLUMN IF NOT EXISTS tax_rate        NUMERIC(5,4)  NOT NULL DEFAULT 0,
  ADD COLUMN IF NOT EXISTS tax_amount      NUMERIC(19,4) NOT NULL DEFAULT 0,
  ADD COLUMN IF NOT EXISTS fx_rate         NUMERIC(19,8) NOT NULL DEFAULT 1;

-- Payment linkage and FX columns
ALTER TABLE payments
  ADD COLUMN IF NOT EXISTS invoice_id     UUID REFERENCES invoices(id),
  ADD COLUMN IF NOT EXISTS fx_rate        NUMERIC(19,8) NOT NULL DEFAULT 1,
  ADD COLUMN IF NOT EXISTS foreign_amount NUMERIC(19,4) NOT NULL DEFAULT 0;

-- Line items for per-line revenue account mapping
CREATE TABLE IF NOT EXISTS invoice_line_items (
  id           UUID          PRIMARY KEY DEFAULT uuid_generate_v4(),
  invoice_id   UUID          NOT NULL REFERENCES invoices(id) ON DELETE CASCADE,
  tenant_id    UUID          NOT NULL,
  description  TEXT          NOT NULL DEFAULT '',
  quantity     NUMERIC(10,4) NOT NULL DEFAULT 1,
  unit_price   NUMERIC(19,4) NOT NULL DEFAULT 0,
  amount       NUMERIC(19,4) NOT NULL DEFAULT 0,
  account_code TEXT,
  created_at   TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
  updated_at   TIMESTAMPTZ   NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_invoice_line_items_invoice_id ON invoice_line_items(invoice_id);

-- Flag auto-generated entries so the UI can lock them
ALTER TABLE journal_entries
  ADD COLUMN IF NOT EXISTS is_auto_generated BOOLEAN NOT NULL DEFAULT false;
