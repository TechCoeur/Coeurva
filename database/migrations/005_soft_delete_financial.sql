-- Migration: 005_soft_delete_financial
-- Description: Enforce soft-delete on all financial tables.
--   - Add is_deleted + deleted_at to invoices, journal_entries
--   - Add deleted_at to contacts and branches (is_deleted already present)
--   - Create payments, chart_of_accounts, expense_records with soft-delete from birth

-- invoices
alter table invoices
    add column if not exists is_deleted boolean not null default false,
    add column if not exists deleted_at timestamptz;

create index if not exists ix_invoices_tenant_id_is_deleted
    on invoices (tenant_id, is_deleted)
    where is_deleted = false;

-- journal_entries
alter table journal_entries
    add column if not exists is_deleted boolean not null default false,
    add column if not exists deleted_at timestamptz;

create index if not exists ix_journal_entries_tenant_id_is_deleted
    on journal_entries (tenant_id, is_deleted)
    where is_deleted = false;

-- contacts: is_deleted exists, add deleted_at
alter table contacts
    add column if not exists deleted_at timestamptz;

-- branches: is_deleted exists, add deleted_at
alter table branches
    add column if not exists deleted_at timestamptz;

-- payments (stub)
create table if not exists payments (
    id              uuid primary key default uuid_generate_v4(),
    tenant_id       uuid not null references tenants(id) on delete cascade,
    reference_number text not null,
    amount          numeric(18,4) not null,
    paid_at         timestamptz not null,
    is_deleted      boolean not null default false,
    deleted_at      timestamptz,
    created_at      timestamptz not null default now(),
    updated_at      timestamptz not null default now()
);

create index if not exists ix_payments_tenant_id_is_deleted
    on payments (tenant_id, is_deleted)
    where is_deleted = false;

-- chart_of_accounts (stub)
create table if not exists chart_of_accounts (
    id              uuid primary key default uuid_generate_v4(),
    tenant_id       uuid not null references tenants(id) on delete cascade,
    account_code    text not null,
    account_name    text not null,
    account_type    text not null,
    is_deleted      boolean not null default false,
    deleted_at      timestamptz,
    created_at      timestamptz not null default now(),
    updated_at      timestamptz not null default now()
);

create unique index if not exists ix_chart_of_accounts_tenant_code
    on chart_of_accounts (tenant_id, account_code)
    where is_deleted = false;

create index if not exists ix_chart_of_accounts_tenant_id_is_deleted
    on chart_of_accounts (tenant_id, is_deleted)
    where is_deleted = false;

-- expense_records (stub)
create table if not exists expense_records (
    id              uuid primary key default uuid_generate_v4(),
    tenant_id       uuid not null references tenants(id) on delete cascade,
    description     text not null,
    amount          numeric(18,4) not null,
    expense_date    timestamptz not null,
    is_deleted      boolean not null default false,
    deleted_at      timestamptz,
    created_at      timestamptz not null default now(),
    updated_at      timestamptz not null default now()
);

create index if not exists ix_expense_records_tenant_id_is_deleted
    on expense_records (tenant_id, is_deleted)
    where is_deleted = false;
