-- Migration: 004_chain_hash
-- Description: Add cryptographic chain_hash column to invoices and journal_entries
-- Run against: Supabase (Staging-Coeurva)

create table if not exists invoices (
    id              uuid primary key default uuid_generate_v4(),
    tenant_id       uuid not null references tenants(id) on delete cascade,
    invoice_number  text not null,
    amount          numeric(18,4) not null,
    issued_date     timestamptz not null,
    chain_hash      varchar(64),
    created_at      timestamptz not null default now(),
    updated_at      timestamptz not null default now()
);

create table if not exists journal_entries (
    id              uuid primary key default uuid_generate_v4(),
    tenant_id       uuid not null references tenants(id) on delete cascade,
    entry_number    text not null,
    amount          numeric(18,4) not null,
    entry_date      timestamptz not null,
    chain_hash      varchar(64),
    created_at      timestamptz not null default now(),
    updated_at      timestamptz not null default now()
);

-- If tables already exist, add chain_hash column only
alter table invoices       add column if not exists chain_hash varchar(64);
alter table journal_entries add column if not exists chain_hash varchar(64);

-- Index for fast chain tail lookup (last hash per tenant)
create index if not exists idx_invoices_tenant_created       on invoices        (tenant_id, created_at desc);
create index if not exists idx_journal_entries_tenant_created on journal_entries (tenant_id, created_at desc);
