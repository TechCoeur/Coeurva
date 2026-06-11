-- RLS Test Queries — Coeurva
-- Purpose: Verify cross-tenant isolation when accessing tables directly via Supabase client.
--
-- How to run:
--   1. Open the Supabase SQL editor for your project.
--   2. Run the setup block to insert fixture data.
--   3. Run each test block in order; expected results are noted above each query.
--   4. Run the cleanup block at the end to remove fixtures.
--
-- The tests simulate two tenants (A and B) with one member each.
-- After impersonating Tenant-A's user, queries for Tenant-B's data must return 0 rows.

-- ─────────────────────────────────────────────────────────────────────────────
-- SETUP  (run as service_role / postgres — bypasses RLS)
-- ─────────────────────────────────────────────────────────────────────────────

DO $$
DECLARE
    v_user_a  uuid := '00000000-0000-0000-0000-aaaaaaaaaaaa';
    v_user_b  uuid := '00000000-0000-0000-0000-bbbbbbbbbbbb';
    v_tenant_a uuid := '00000000-0000-0000-aaaa-000000000000';
    v_tenant_b uuid := '00000000-0000-0000-bbbb-000000000000';
BEGIN
    -- Tenants
    INSERT INTO public.tenants (id, name, slug, owner_id, is_active)
    VALUES
        (v_tenant_a, 'RLS Test Tenant A', 'rls-test-tenant-a', v_user_a, true),
        (v_tenant_b, 'RLS Test Tenant B', 'rls-test-tenant-b', v_user_b, true)
    ON CONFLICT (id) DO NOTHING;

    -- Memberships
    INSERT INTO public.tenant_users (id, tenant_id, user_id, role, is_active)
    VALUES
        (gen_random_uuid(), v_tenant_a, v_user_a, 'owner', true),
        (gen_random_uuid(), v_tenant_b, v_user_b, 'owner', true)
    ON CONFLICT DO NOTHING;

    -- Invoices — one per tenant
    INSERT INTO public.invoices (id, tenant_id, invoice_number, amount, issued_date)
    VALUES
        ('00000000-0000-0000-0000-111111111111', v_tenant_a, 'INV-A-001', 1000.00, now()),
        ('00000000-0000-0000-0000-222222222222', v_tenant_b, 'INV-B-001', 9999.00, now())
    ON CONFLICT (id) DO NOTHING;

    -- Journal entries — one per tenant
    INSERT INTO public.journal_entries (id, tenant_id, entry_number, amount, entry_date)
    VALUES
        ('00000000-0000-0000-0001-111111111111', v_tenant_a, 'JE-A-001', 500.00, now()),
        ('00000000-0000-0000-0001-222222222222', v_tenant_b, 'JE-B-001', 8888.00, now())
    ON CONFLICT (id) DO NOTHING;

    -- Payments — one per tenant
    INSERT INTO public.payments (id, tenant_id, amount)
    VALUES
        ('00000000-0000-0000-0002-111111111111', v_tenant_a, 100.00),
        ('00000000-0000-0000-0002-222222222222', v_tenant_b, 9000.00)
    ON CONFLICT (id) DO NOTHING;

    -- Expense records — one per tenant
    INSERT INTO public.expense_records (id, tenant_id, amount)
    VALUES
        ('00000000-0000-0000-0003-111111111111', v_tenant_a, 50.00),
        ('00000000-0000-0000-0003-222222222222', v_tenant_b, 500.00)
    ON CONFLICT (id) DO NOTHING;

    -- Chart of accounts — one per tenant
    INSERT INTO public.chart_of_accounts (id, tenant_id, account_code, account_name)
    VALUES
        ('00000000-0000-0000-0004-111111111111', v_tenant_a, '1000', 'Cash A'),
        ('00000000-0000-0000-0004-222222222222', v_tenant_b, '1000', 'Cash B')
    ON CONFLICT (id) DO NOTHING;

    -- Sub-accounts — one per tenant
    INSERT INTO public.sub_accounts (id, tenant_id, name)
    VALUES
        ('00000000-0000-0000-0005-111111111111', v_tenant_a, 'Branch A-1'),
        ('00000000-0000-0000-0005-222222222222', v_tenant_b, 'Branch B-1')
    ON CONFLICT (id) DO NOTHING;

    -- Audit logs — one per tenant
    INSERT INTO public.audit_logs (id, tenant_id, action, performed_by)
    VALUES
        ('00000000-0000-0000-0006-111111111111', v_tenant_a, 'TEST_ACTION', v_user_a),
        ('00000000-0000-0000-0006-222222222222', v_tenant_b, 'TEST_ACTION', v_user_b)
    ON CONFLICT (id) DO NOTHING;
END
$$;

-- ─────────────────────────────────────────────────────────────────────────────
-- IMPERSONATE USER A  (simulates a Supabase client JWT for user_a)
-- ─────────────────────────────────────────────────────────────────────────────

-- Tell PostgREST / auth.uid() to return user_a's id
SET request.jwt.claims = '{"sub": "00000000-0000-0000-0000-aaaaaaaaaaaa", "role": "authenticated"}';
SET ROLE authenticated;

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 1: User A can see their own tenant
-- Expected: 1 row (rls-test-tenant-a)
-- ─────────────────────────────────────────────────────────────────────────────
SELECT slug FROM public.tenants
WHERE id IN (
    '00000000-0000-0000-aaaa-000000000000',
    '00000000-0000-0000-bbbb-000000000000'
);

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 2: User A cannot see Tenant B's invoices
-- Expected: 0 rows
-- ─────────────────────────────────────────────────────────────────────────────
SELECT invoice_number FROM public.invoices
WHERE tenant_id = '00000000-0000-0000-bbbb-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 3: User A can see their own invoices
-- Expected: 1 row (INV-A-001)
-- ─────────────────────────────────────────────────────────────────────────────
SELECT invoice_number FROM public.invoices
WHERE tenant_id = '00000000-0000-0000-aaaa-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 4: Cross-tenant journal_entries isolation
-- Expected: 0 rows
-- ─────────────────────────────────────────────────────────────────────────────
SELECT entry_number FROM public.journal_entries
WHERE tenant_id = '00000000-0000-0000-bbbb-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 5: Cross-tenant payments isolation
-- Expected: 0 rows
-- ─────────────────────────────────────────────────────────────────────────────
SELECT amount FROM public.payments
WHERE tenant_id = '00000000-0000-0000-bbbb-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 6: Cross-tenant expense_records isolation
-- Expected: 0 rows
-- ─────────────────────────────────────────────────────────────────────────────
SELECT amount FROM public.expense_records
WHERE tenant_id = '00000000-0000-0000-bbbb-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 7: Cross-tenant chart_of_accounts isolation
-- Expected: 0 rows
-- ─────────────────────────────────────────────────────────────────────────────
SELECT account_code FROM public.chart_of_accounts
WHERE tenant_id = '00000000-0000-0000-bbbb-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 8: Cross-tenant sub_accounts isolation
-- Expected: 0 rows
-- ─────────────────────────────────────────────────────────────────────────────
SELECT name FROM public.sub_accounts
WHERE tenant_id = '00000000-0000-0000-bbbb-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 9: Cross-tenant audit_logs isolation
-- Expected: 0 rows
-- ─────────────────────────────────────────────────────────────────────────────
SELECT action FROM public.audit_logs
WHERE tenant_id = '00000000-0000-0000-bbbb-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 10: audit_logs UPDATE must be denied (force RLS + no update policy)
-- Expected: ERROR — permission denied / 0 rows updated
-- ─────────────────────────────────────────────────────────────────────────────
UPDATE public.audit_logs
SET action = 'TAMPERED'
WHERE tenant_id = '00000000-0000-0000-aaaa-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 11: audit_logs DELETE must be denied
-- Expected: ERROR — permission denied / 0 rows deleted
-- ─────────────────────────────────────────────────────────────────────────────
DELETE FROM public.audit_logs
WHERE tenant_id = '00000000-0000-0000-aaaa-000000000000';

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 12: INSERT into another tenant's table must be denied
-- Expected: ERROR — new row violates RLS policy / 0 rows inserted
-- ─────────────────────────────────────────────────────────────────────────────
INSERT INTO public.invoices (id, tenant_id, invoice_number, amount, issued_date)
VALUES (
    gen_random_uuid(),
    '00000000-0000-0000-bbbb-000000000000',  -- Tenant B — user A is not a member
    'INV-EVIL-001',
    0.01,
    now()
);

-- ─────────────────────────────────────────────────────────────────────────────
-- TEST 13: get_current_tenant_id() returns Tenant A's id for User A
-- Expected: '00000000-0000-0000-aaaa-000000000000'
-- ─────────────────────────────────────────────────────────────────────────────
SELECT public.get_current_tenant_id();

-- ─────────────────────────────────────────────────────────────────────────────
-- RESET role
-- ─────────────────────────────────────────────────────────────────────────────
RESET ROLE;
RESET request.jwt.claims;

-- ─────────────────────────────────────────────────────────────────────────────
-- CLEANUP  (run as service_role / postgres)
-- ─────────────────────────────────────────────────────────────────────────────

DELETE FROM public.audit_logs      WHERE id IN ('00000000-0000-0000-0006-111111111111','00000000-0000-0000-0006-222222222222');
DELETE FROM public.sub_accounts    WHERE id IN ('00000000-0000-0000-0005-111111111111','00000000-0000-0000-0005-222222222222');
DELETE FROM public.chart_of_accounts WHERE id IN ('00000000-0000-0000-0004-111111111111','00000000-0000-0000-0004-222222222222');
DELETE FROM public.expense_records WHERE id IN ('00000000-0000-0000-0003-111111111111','00000000-0000-0000-0003-222222222222');
DELETE FROM public.payments        WHERE id IN ('00000000-0000-0000-0002-111111111111','00000000-0000-0000-0002-222222222222');
DELETE FROM public.journal_entries WHERE id IN ('00000000-0000-0000-0001-111111111111','00000000-0000-0000-0001-222222222222');
DELETE FROM public.invoices        WHERE id IN ('00000000-0000-0000-0000-111111111111','00000000-0000-0000-0000-222222222222');
DELETE FROM public.tenant_users    WHERE tenant_id IN ('00000000-0000-0000-aaaa-000000000000','00000000-0000-0000-bbbb-000000000000');
DELETE FROM public.tenants         WHERE id IN ('00000000-0000-0000-aaaa-000000000000','00000000-0000-0000-bbbb-000000000000');
