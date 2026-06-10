-- Migration: 003_soft_delete_base
-- Description: Add is_deleted soft-delete column to all financial tables.
-- updated_at is already present on all tables created in migration 001.
-- This migration establishes the pattern: financial records are never hard-deleted.

-- branches (already created; add soft-delete column)
alter table branches
    add column if not exists is_deleted boolean not null default false;

create index if not exists ix_branches_tenant_id_is_deleted
    on branches (tenant_id, is_deleted)
    where is_deleted = false;

-- Template comment for future financial tables:
-- When creating new financial tables (accounts, invoices, transactions, etc.),
-- always include:
--
--   is_deleted  boolean not null default false,
--   updated_at  timestamptz not null default now(),
--
-- and a partial index:
--
--   create index ix_<table>_tenant_id_active on <table> (tenant_id, is_deleted) where is_deleted = false;
