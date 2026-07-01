-- Migration: 002_audit_log_rls
-- Description: Row-Level Security policies for audit_logs
-- Run against: Supabase (Staging-Coeurva)
-- IMPORTANT: audit_logs are append-only. UPDATE and DELETE are denied for ALL roles,
--            including service_role, to preserve tamper-evident history.

-- Enable RLS on the table (no policies = no access by default)
alter table audit_logs enable row level security;

-- ── INSERT ───────────────────────────────────────────────────────────────────
-- Allow the authenticated role (Supabase JWT-authenticated requests) to append rows.
-- The .NET API inserts audit entries using the service role key, which bypasses RLS
-- by default. We force-check RLS on the service role below so this policy applies.
drop policy if exists "audit_logs_insert_authenticated" on audit_logs;
create policy "audit_logs_insert_authenticated"
    on audit_logs
    for insert
    to authenticated
    with check (true);

-- Also allow the service_role to insert (backend uses service key for DB writes)
-- but we do NOT grant it UPDATE/DELETE — we'll force RLS on the service role.
drop policy if exists "audit_logs_insert_service" on audit_logs;
create policy "audit_logs_insert_service"
    on audit_logs
    for insert
    to service_role
    with check (true);

-- ── SELECT ───────────────────────────────────────────────────────────────────
-- Tenants can only read their own audit records.
-- auth.uid() resolves to the UUID from the JWT sub claim.
-- The tenant_id on the row must match a tenant the current user belongs to.
drop policy if exists "audit_logs_select_own_tenant" on audit_logs;
create policy "audit_logs_select_own_tenant"
    on audit_logs
    for select
    to authenticated
    using (
        tenant_id in (
            select tenant_id
            from tenant_users
            where user_id = auth.uid()
              and is_active = true
        )
    );

-- ── UPDATE / DELETE ───────────────────────────────────────────────────────────
-- No policies are created for UPDATE or DELETE.
-- RLS default-deny means these operations fail for ALL roles, including service_role,
-- because we force RLS on service_role (see below).

-- Force service_role to respect RLS on this table so backend code cannot
-- accidentally mutate audit records either.
alter table audit_logs force row level security;
