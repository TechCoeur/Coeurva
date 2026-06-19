-- Reset database for fresh testing
-- Truncates all application data in FK-safe order.
-- Preserves schema, migrations history, and reference data (currencies).
-- Run against: Supabase (Staging-Coeurva)

-- Leaf tables first (no children)
TRUNCATE TABLE
    journal_entry_lines,
    bank_transactions,
    exchange_rates,
    audit_logs,
    tenant_billing_transactions,
    tenant_plan_history,
    tenant_invites,
    user_roles
CASCADE;

-- Mid-tier tables
TRUNCATE TABLE
    invoice_line_items,
    contacts,
    sub_accounts
CASCADE;

-- Tables with raw SQL schema (not in EF migrations)
TRUNCATE TABLE
    chart_of_accounts,
    invoices
CASCADE;

-- Core tenant/user tables
TRUNCATE TABLE
    branches,
    tenant_subscriptions,
    tenant_users
CASCADE;

TRUNCATE TABLE
    tenants,
    users
CASCADE;

-- Currencies are reference data — uncomment only if you want to wipe them too.
-- TRUNCATE TABLE currencies CASCADE;

-- Reset Supabase auth users (service role required; run in Supabase SQL editor)
-- DELETE FROM auth.users;
