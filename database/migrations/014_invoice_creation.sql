-- Migration: 014_invoice_creation
-- Description: Adds notes/created_by to invoices and a per-tenant invoice numbering sequence

ALTER TABLE invoices
  ADD COLUMN IF NOT EXISTS notes TEXT,
  ADD COLUMN IF NOT EXISTS created_by UUID;

CREATE TABLE IF NOT EXISTS invoice_sequences (
  tenant_id   UUID NOT NULL,
  year        INT  NOT NULL,
  last_number INT  NOT NULL DEFAULT 0,
  PRIMARY KEY (tenant_id, year)
);
