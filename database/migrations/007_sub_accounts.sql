-- Sub-account (branch/department) system
-- EF Core migration 20260610140000_AddSubAccounts handles table creation.
-- This file adds Supabase RLS policies for sub_accounts and the financial tables.

-- RLS for sub_accounts: tenant isolation + sub_account scoping
ALTER TABLE public.sub_accounts ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS sub_accounts_tenant_isolation ON public.sub_accounts;
CREATE POLICY sub_accounts_tenant_isolation ON public.sub_accounts
    USING (
        tenant_id = current_setting('app.current_tenant_id', true)::uuid
        AND is_deleted = false
    );

-- Helper: sub_account scoping predicate for financial tables.
-- When app.active_sub_account_id is set, restrict to that sub_account or records
-- with no sub_account (shared/legacy records). When not set, allow all tenant records.
CREATE OR REPLACE FUNCTION public.sub_account_visible(record_sub_account_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE PARALLEL SAFE
AS $$
    SELECT
        current_setting('app.active_sub_account_id', true) IS NULL
        OR current_setting('app.active_sub_account_id', true) = ''
        OR record_sub_account_id IS NULL
        OR record_sub_account_id = current_setting('app.active_sub_account_id', true)::uuid
$$;

-- Apply sub_account scoping to invoices
DROP POLICY IF EXISTS invoices_sub_account_scope ON public.invoices;
CREATE POLICY invoices_sub_account_scope ON public.invoices
    USING (
        tenant_id = current_setting('app.current_tenant_id', true)::uuid
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

-- Apply sub_account scoping to journal_entries
DROP POLICY IF EXISTS journal_entries_sub_account_scope ON public.journal_entries;
CREATE POLICY journal_entries_sub_account_scope ON public.journal_entries
    USING (
        tenant_id = current_setting('app.current_tenant_id', true)::uuid
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

-- Apply sub_account scoping to payments
DROP POLICY IF EXISTS payments_sub_account_scope ON public.payments;
CREATE POLICY payments_sub_account_scope ON public.payments
    USING (
        tenant_id = current_setting('app.current_tenant_id', true)::uuid
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

-- Apply sub_account scoping to chart_of_accounts
DROP POLICY IF EXISTS chart_of_accounts_sub_account_scope ON public.chart_of_accounts;
CREATE POLICY chart_of_accounts_sub_account_scope ON public.chart_of_accounts
    USING (
        tenant_id = current_setting('app.current_tenant_id', true)::uuid
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

-- Apply sub_account scoping to expense_records
DROP POLICY IF EXISTS expense_records_sub_account_scope ON public.expense_records;
CREATE POLICY expense_records_sub_account_scope ON public.expense_records
    USING (
        tenant_id = current_setting('app.current_tenant_id', true)::uuid
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

-- Apply sub_account scoping to contacts
DROP POLICY IF EXISTS contacts_sub_account_scope ON public.contacts;
CREATE POLICY contacts_sub_account_scope ON public.contacts
    USING (
        tenant_id = current_setting('app.current_tenant_id', true)::uuid
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );
