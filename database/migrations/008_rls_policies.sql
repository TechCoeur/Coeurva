-- Migration: 008_rls_policies
-- Description: Comprehensive Row-Level Security policies for all multi-tenant tables.
--
-- Architecture note:
--   The .NET API connects via service_role (bypasses RLS by default). Tenant isolation
--   there is enforced by Dapper query filters (WHERE tenant_id = @TenantId). These RLS
--   policies are a secondary defence-in-depth layer for any direct Supabase client access.
--
--   Policy approach for authenticated role:
--     Uses auth.uid() → tenant_users membership lookup, so a user can access any tenant
--     they belong to without requiring a session variable to be set.
--
--   The service_role is NOT granted permissive policies on sensitive tables (audit_logs
--   already has force RLS from migration 002). All other tables rely on Dapper-layer
--   filtering for the service_role path.

-- ── HELPER FUNCTION ───────────────────────────────────────────────────────────
-- Returns the tenant_id for the currently authenticated user.
-- Used by RLS policies that need to scope to a single tenant context.
-- NOTE: For users belonging to multiple tenants this returns one row arbitrarily;
--       the per-table membership predicate below is preferred for security.
CREATE OR REPLACE FUNCTION public.get_current_tenant_id()
RETURNS uuid
LANGUAGE sql
STABLE PARALLEL SAFE
AS $$
    SELECT tenant_id
    FROM public.tenant_users
    WHERE user_id = auth.uid()
      AND is_active = true
    LIMIT 1
$$;

-- ── MEMBERSHIP HELPER ─────────────────────────────────────────────────────────
-- Returns true when auth.uid() is an active member of the given tenant.
-- Used inline in USING/WITH CHECK clauses to support multi-tenant users correctly.
CREATE OR REPLACE FUNCTION public.is_tenant_member(p_tenant_id uuid)
RETURNS boolean
LANGUAGE sql
STABLE PARALLEL SAFE
AS $$
    SELECT EXISTS (
        SELECT 1
        FROM public.tenant_users
        WHERE user_id  = auth.uid()
          AND tenant_id = p_tenant_id
          AND is_active  = true
    )
$$;

-- ═══════════════════════════════════════════════════════════════════════════════
-- tenants
-- Users can read their own tenant(s); only the platform (service_role) writes.
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.tenants ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS tenants_select_member ON public.tenants;
CREATE POLICY tenants_select_member ON public.tenants
    FOR SELECT
    TO authenticated
    USING (public.is_tenant_member(id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- tenant_users
-- Users can see their own membership rows and rows within tenants they belong to.
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.tenant_users ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS tenant_users_select_own_tenant ON public.tenant_users;
CREATE POLICY tenant_users_select_own_tenant ON public.tenant_users
    FOR SELECT
    TO authenticated
    USING (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- tenant_invites
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.tenant_invites ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS tenant_invites_select ON public.tenant_invites;
CREATE POLICY tenant_invites_select ON public.tenant_invites
    FOR SELECT
    TO authenticated
    USING (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS tenant_invites_insert ON public.tenant_invites;
CREATE POLICY tenant_invites_insert ON public.tenant_invites
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- user_roles
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.user_roles ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS user_roles_select ON public.user_roles;
CREATE POLICY user_roles_select ON public.user_roles
    FOR SELECT
    TO authenticated
    USING (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- sub_accounts
-- Policy from migration 007 used app.current_tenant_id (session variable).
-- Replace with JWT-based membership check for direct client access.
-- ═══════════════════════════════════════════════════════════════════════════════
-- RLS already enabled in 007; enable is idempotent.
ALTER TABLE public.sub_accounts ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS sub_accounts_tenant_isolation ON public.sub_accounts;
DROP POLICY IF EXISTS sub_accounts_select ON public.sub_accounts;
CREATE POLICY sub_accounts_select ON public.sub_accounts
    FOR SELECT
    TO authenticated
    USING (
        public.is_tenant_member(tenant_id)
        AND is_deleted = false
    );

DROP POLICY IF EXISTS sub_accounts_insert ON public.sub_accounts;
CREATE POLICY sub_accounts_insert ON public.sub_accounts
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS sub_accounts_update ON public.sub_accounts;
CREATE POLICY sub_accounts_update ON public.sub_accounts
    FOR UPDATE
    TO authenticated
    USING (public.is_tenant_member(tenant_id))
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- invoices
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.invoices ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS invoices_sub_account_scope ON public.invoices;
DROP POLICY IF EXISTS invoices_select ON public.invoices;
CREATE POLICY invoices_select ON public.invoices
    FOR SELECT
    TO authenticated
    USING (
        public.is_tenant_member(tenant_id)
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

DROP POLICY IF EXISTS invoices_insert ON public.invoices;
CREATE POLICY invoices_insert ON public.invoices
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS invoices_update ON public.invoices;
CREATE POLICY invoices_update ON public.invoices
    FOR UPDATE
    TO authenticated
    USING (public.is_tenant_member(tenant_id))
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- journal_entries
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.journal_entries ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS journal_entries_sub_account_scope ON public.journal_entries;
DROP POLICY IF EXISTS journal_entries_select ON public.journal_entries;
CREATE POLICY journal_entries_select ON public.journal_entries
    FOR SELECT
    TO authenticated
    USING (
        public.is_tenant_member(tenant_id)
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

DROP POLICY IF EXISTS journal_entries_insert ON public.journal_entries;
CREATE POLICY journal_entries_insert ON public.journal_entries
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS journal_entries_update ON public.journal_entries;
CREATE POLICY journal_entries_update ON public.journal_entries
    FOR UPDATE
    TO authenticated
    USING (public.is_tenant_member(tenant_id))
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- journal_entry_lines
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.journal_entry_lines ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS journal_entry_lines_select ON public.journal_entry_lines;
CREATE POLICY journal_entry_lines_select ON public.journal_entry_lines
    FOR SELECT
    TO authenticated
    USING (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS journal_entry_lines_insert ON public.journal_entry_lines;
CREATE POLICY journal_entry_lines_insert ON public.journal_entry_lines
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS journal_entry_lines_update ON public.journal_entry_lines;
CREATE POLICY journal_entry_lines_update ON public.journal_entry_lines
    FOR UPDATE
    TO authenticated
    USING (public.is_tenant_member(tenant_id))
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- payments
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.payments ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS payments_sub_account_scope ON public.payments;
DROP POLICY IF EXISTS payments_select ON public.payments;
CREATE POLICY payments_select ON public.payments
    FOR SELECT
    TO authenticated
    USING (
        public.is_tenant_member(tenant_id)
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

DROP POLICY IF EXISTS payments_insert ON public.payments;
CREATE POLICY payments_insert ON public.payments
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS payments_update ON public.payments;
CREATE POLICY payments_update ON public.payments
    FOR UPDATE
    TO authenticated
    USING (public.is_tenant_member(tenant_id))
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- chart_of_accounts
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.chart_of_accounts ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS chart_of_accounts_sub_account_scope ON public.chart_of_accounts;
DROP POLICY IF EXISTS chart_of_accounts_select ON public.chart_of_accounts;
CREATE POLICY chart_of_accounts_select ON public.chart_of_accounts
    FOR SELECT
    TO authenticated
    USING (
        public.is_tenant_member(tenant_id)
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

DROP POLICY IF EXISTS chart_of_accounts_insert ON public.chart_of_accounts;
CREATE POLICY chart_of_accounts_insert ON public.chart_of_accounts
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS chart_of_accounts_update ON public.chart_of_accounts;
CREATE POLICY chart_of_accounts_update ON public.chart_of_accounts
    FOR UPDATE
    TO authenticated
    USING (public.is_tenant_member(tenant_id))
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- expense_records
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.expense_records ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS expense_records_sub_account_scope ON public.expense_records;
DROP POLICY IF EXISTS expense_records_select ON public.expense_records;
CREATE POLICY expense_records_select ON public.expense_records
    FOR SELECT
    TO authenticated
    USING (
        public.is_tenant_member(tenant_id)
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

DROP POLICY IF EXISTS expense_records_insert ON public.expense_records;
CREATE POLICY expense_records_insert ON public.expense_records
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS expense_records_update ON public.expense_records;
CREATE POLICY expense_records_update ON public.expense_records
    FOR UPDATE
    TO authenticated
    USING (public.is_tenant_member(tenant_id))
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- contacts
-- ═══════════════════════════════════════════════════════════════════════════════
ALTER TABLE public.contacts ENABLE ROW LEVEL SECURITY;

DROP POLICY IF EXISTS contacts_sub_account_scope ON public.contacts;
DROP POLICY IF EXISTS contacts_select ON public.contacts;
CREATE POLICY contacts_select ON public.contacts
    FOR SELECT
    TO authenticated
    USING (
        public.is_tenant_member(tenant_id)
        AND public.sub_account_visible(sub_account_id)
        AND is_deleted = false
    );

DROP POLICY IF EXISTS contacts_insert ON public.contacts;
CREATE POLICY contacts_insert ON public.contacts
    FOR INSERT
    TO authenticated
    WITH CHECK (public.is_tenant_member(tenant_id));

DROP POLICY IF EXISTS contacts_update ON public.contacts;
CREATE POLICY contacts_update ON public.contacts
    FOR UPDATE
    TO authenticated
    USING (public.is_tenant_member(tenant_id))
    WITH CHECK (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- audit_logs  (migration 002 already enabled RLS and force-RLS)
-- Replace the tenant_users-based SELECT policy with is_tenant_member() for consistency.
-- INSERT policies from 002 are retained (service_role + authenticated can insert).
-- UPDATE/DELETE remain denied by default (no policies = deny).
-- ═══════════════════════════════════════════════════════════════════════════════
DROP POLICY IF EXISTS audit_logs_select_own_tenant ON public.audit_logs;
CREATE POLICY audit_logs_select_own_tenant ON public.audit_logs
    FOR SELECT
    TO authenticated
    USING (public.is_tenant_member(tenant_id));

-- ═══════════════════════════════════════════════════════════════════════════════
-- recurring_schedules  (created by EF Core migration when the feature ships)
-- Guard with DO $$ to avoid errors if the table does not yet exist.
-- ═══════════════════════════════════════════════════════════════════════════════
DO $$
BEGIN
    IF EXISTS (
        SELECT 1 FROM information_schema.tables
        WHERE table_schema = 'public' AND table_name = 'recurring_schedules'
    ) THEN
        EXECUTE 'ALTER TABLE public.recurring_schedules ENABLE ROW LEVEL SECURITY';

        EXECUTE 'DROP POLICY IF EXISTS recurring_schedules_select ON public.recurring_schedules';
        EXECUTE $policy$
            CREATE POLICY recurring_schedules_select ON public.recurring_schedules
                FOR SELECT TO authenticated
                USING (public.is_tenant_member(tenant_id))
        $policy$;

        EXECUTE 'DROP POLICY IF EXISTS recurring_schedules_insert ON public.recurring_schedules';
        EXECUTE $policy$
            CREATE POLICY recurring_schedules_insert ON public.recurring_schedules
                FOR INSERT TO authenticated
                WITH CHECK (public.is_tenant_member(tenant_id))
        $policy$;

        EXECUTE 'DROP POLICY IF EXISTS recurring_schedules_update ON public.recurring_schedules';
        EXECUTE $policy$
            CREATE POLICY recurring_schedules_update ON public.recurring_schedules
                FOR UPDATE TO authenticated
                USING  (public.is_tenant_member(tenant_id))
                WITH CHECK (public.is_tenant_member(tenant_id))
        $policy$;
    END IF;
END
$$;
