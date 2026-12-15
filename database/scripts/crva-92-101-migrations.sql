START TRANSACTION;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260728090000_AddPaymentsListIndexes') THEN
    CREATE INDEX IF NOT EXISTS ix_payments_tenant_paid_at
        ON public.payments (tenant_id, paid_at DESC) WHERE is_deleted = false;
    CREATE INDEX IF NOT EXISTS ix_payments_invoice_id
        ON public.payments (invoice_id) WHERE is_deleted = false;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260728090000_AddPaymentsListIndexes') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260728090000_AddPaymentsListIndexes', '9.0.5');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260729090000_AddCashFlowCategory') THEN
    ALTER TABLE public.chart_of_accounts ADD COLUMN IF NOT EXISTS cash_flow_category text NULL;
    DO $$ BEGIN
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_coa_cash_flow_category') THEN
            ALTER TABLE public.chart_of_accounts ADD CONSTRAINT ck_coa_cash_flow_category
                CHECK (cash_flow_category IS NULL OR cash_flow_category IN
                    ('cash','working_capital','non_cash','investing','financing','excluded'));
        END IF;
    END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260729090000_AddCashFlowCategory') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260729090000_AddCashFlowCategory', '9.0.5');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260730090000_AddTaxProfile') THEN
    ALTER TABLE public.tenants ADD COLUMN IF NOT EXISTS vat_registered boolean NOT NULL DEFAULT false;
    ALTER TABLE public.tenants ADD COLUMN IF NOT EXISTS vat_rate numeric(6,4) NOT NULL DEFAULT 0.12;
    ALTER TABLE public.tenants ADD COLUMN IF NOT EXISTS percentage_tax_rate numeric(6,4) NOT NULL DEFAULT 0.03;
    ALTER TABLE public.invoices ADD COLUMN IF NOT EXISTS vat_treatment text NULL;
    DO $$ BEGIN
        IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_invoices_vat_treatment') THEN
            ALTER TABLE public.invoices ADD CONSTRAINT ck_invoices_vat_treatment
                CHECK (vat_treatment IS NULL OR vat_treatment IN ('vatable','zero_rated','exempt'));
        END IF;
    END $$;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260730090000_AddTaxProfile') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260730090000_AddTaxProfile', '9.0.5');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260731090000_AddAiAnalysis') THEN
    CREATE TABLE IF NOT EXISTS public.tenant_ai_settings (
        tenant_id        uuid PRIMARY KEY,
        consent_at       timestamptz NULL,
        consent_by       uuid NULL,
        admin_disabled   boolean NOT NULL DEFAULT false,
        admin_disabled_reason text NULL,
        updated_at       timestamptz NOT NULL DEFAULT now()
    );
    CREATE TABLE IF NOT EXISTS public.ai_usage_log (
        id              uuid PRIMARY KEY,
        tenant_id       uuid NOT NULL,
        user_id         uuid NULL,
        model           text NOT NULL,
        tools           text NOT NULL DEFAULT '',
        input_tokens    bigint NOT NULL DEFAULT 0,
        output_tokens   bigint NOT NULL DEFAULT 0,
        latency_ms      integer NOT NULL DEFAULT 0,
        cost_usd        numeric(12,6) NOT NULL DEFAULT 0,
        outcome         text NOT NULL,
        created_at      timestamptz NOT NULL DEFAULT now()
    );
    CREATE INDEX IF NOT EXISTS ix_ai_usage_tenant_created ON public.ai_usage_log (tenant_id, created_at DESC);
    CREATE INDEX IF NOT EXISTS ix_ai_usage_user_created ON public.ai_usage_log (user_id, created_at DESC);
    CREATE TABLE IF NOT EXISTS public.ai_feedback (
        id          uuid PRIMARY KEY,
        tenant_id   uuid NOT NULL,
        user_id     uuid NULL,
        usage_id    uuid NOT NULL,
        rating      smallint NOT NULL CHECK (rating IN (-1, 1)),
        comment     text NULL,
        created_at  timestamptz NOT NULL DEFAULT now()
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260731090000_AddAiAnalysis') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260731090000_AddAiAnalysis', '9.0.5');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260801090000_AddVendorsAndBills') THEN
    CREATE TABLE IF NOT EXISTS public.vendors (
        id            uuid PRIMARY KEY,
        tenant_id     uuid NOT NULL,
        sub_account_id uuid NULL,
        name          text NOT NULL,
        contact_name  text NULL,
        email         text NULL,
        phone         text NULL,
        address       text NULL,
        tin           text NULL,
        bank_name     text NULL,
        bank_account_number text NULL,
        payment_terms_days integer NOT NULL DEFAULT 30 CHECK (payment_terms_days BETWEEN 0 AND 365),
        notes         text NULL,
        is_deleted    boolean NOT NULL DEFAULT false,
        deleted_at    timestamptz NULL,
        created_at    timestamptz NOT NULL DEFAULT now(),
        updated_at    timestamptz NOT NULL DEFAULT now()
    );
    CREATE INDEX IF NOT EXISTS ix_vendors_tenant ON public.vendors (tenant_id) WHERE is_deleted = false;
    CREATE UNIQUE INDEX IF NOT EXISTS ux_vendors_tenant_name ON public.vendors (tenant_id, lower(name)) WHERE is_deleted = false;

    CREATE TABLE IF NOT EXISTS public.bills (
        id            uuid PRIMARY KEY,
        tenant_id     uuid NOT NULL,
        sub_account_id uuid NULL,
        vendor_id     uuid NOT NULL REFERENCES public.vendors(id),
        bill_number   text NOT NULL,
        bill_date     date NOT NULL,
        due_date      date NOT NULL,
        currency      text NOT NULL DEFAULT 'PHP',
        fx_rate       numeric(18,8) NOT NULL DEFAULT 1 CHECK (fx_rate > 0),
        total_amount  numeric(18,2) NOT NULL CHECK (total_amount >= 0),
        amount_paid   numeric(18,2) NOT NULL DEFAULT 0,
        total_php_centavos bigint NOT NULL DEFAULT 0,
        paid_php_centavos  bigint NOT NULL DEFAULT 0,
        status        text NOT NULL DEFAULT 'draft' CHECK (status IN ('draft','open','partially_paid','paid','void')),
        notes         text NULL,
        approved_at   timestamptz NULL,
        approved_by   uuid NULL,
        voided_at     timestamptz NULL,
        voided_by     uuid NULL,
        void_reason   text NULL,
        created_by    uuid NULL,
        is_deleted    boolean NOT NULL DEFAULT false,
        created_at    timestamptz NOT NULL DEFAULT now(),
        updated_at    timestamptz NOT NULL DEFAULT now()
    );
    CREATE INDEX IF NOT EXISTS ix_bills_tenant_status_due ON public.bills (tenant_id, status, due_date) WHERE is_deleted = false;
    CREATE INDEX IF NOT EXISTS ix_bills_vendor ON public.bills (vendor_id);
    CREATE UNIQUE INDEX IF NOT EXISTS ux_bills_vendor_number ON public.bills (tenant_id, vendor_id, lower(bill_number)) WHERE is_deleted = false AND status <> 'void';

    CREATE TABLE IF NOT EXISTS public.bill_line_items (
        id           uuid PRIMARY KEY,
        tenant_id    uuid NOT NULL,
        bill_id      uuid NOT NULL REFERENCES public.bills(id) ON DELETE CASCADE,
        description  text NOT NULL,
        account_code text NOT NULL,
        amount       numeric(18,2) NOT NULL CHECK (amount > 0),
        sort_order   integer NOT NULL DEFAULT 0
    );
    CREATE INDEX IF NOT EXISTS ix_bill_lines_bill ON public.bill_line_items (bill_id);

    CREATE TABLE IF NOT EXISTS public.bill_payments (
        id            uuid PRIMARY KEY,
        tenant_id     uuid NOT NULL,
        bill_id       uuid NOT NULL REFERENCES public.bills(id),
        amount        numeric(18,2) NOT NULL CHECK (amount > 0),
        amount_php_centavos bigint NOT NULL,
        paid_at       date NOT NULL,
        method        text NOT NULL DEFAULT 'bank_transfer',
        reference     text NULL,
        cash_account_code text NOT NULL DEFAULT '1010',
        is_voided     boolean NOT NULL DEFAULT false,
        voided_at     timestamptz NULL,
        created_by    uuid NULL,
        created_at    timestamptz NOT NULL DEFAULT now()
    );
    CREATE INDEX IF NOT EXISTS ix_bill_payments_bill ON public.bill_payments (bill_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260801090000_AddVendorsAndBills') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260801090000_AddVendorsAndBills', '9.0.5');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260802090000_AddBillingState') THEN
    ALTER TABLE public.tenant_subscriptions ADD COLUMN IF NOT EXISTS cancel_at_period_end boolean NOT NULL DEFAULT false;
    ALTER TABLE public.tenant_subscriptions ADD COLUMN IF NOT EXISTS current_period_end timestamptz NULL;
    ALTER TABLE public.tenant_subscriptions ADD COLUMN IF NOT EXISTS past_due_since timestamptz NULL;
    ALTER TABLE public.tenant_subscriptions ADD COLUMN IF NOT EXISTS last_event_at timestamptz NULL;

    CREATE TABLE IF NOT EXISTS public.billing_events (
        id                uuid PRIMARY KEY,
        tenant_id         uuid NOT NULL,
        provider_event_id text NOT NULL,
        event_type        text NOT NULL,
        occurred_at       timestamptz NOT NULL,
        outcome           text NOT NULL,
        plan_tier         text NULL,
        amount_php        numeric(18,2) NULL,
        created_at        timestamptz NOT NULL DEFAULT now()
    );
    CREATE UNIQUE INDEX IF NOT EXISTS ux_billing_events_provider_event ON public.billing_events (provider_event_id);
    CREATE INDEX IF NOT EXISTS ix_billing_events_tenant ON public.billing_events (tenant_id, occurred_at DESC);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260802090000_AddBillingState') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260802090000_AddBillingState', '9.0.5');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260803090000_AddAdminLogs') THEN
    ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS severity text NOT NULL DEFAULT 'error';
    ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS fingerprint text NULL;
    ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS correlation_id text NULL;
    ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS triage_state text NOT NULL DEFAULT 'open';
    ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS triage_note text NULL;
    ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS triaged_by uuid NULL;
    ALTER TABLE public.app_errors ADD COLUMN IF NOT EXISTS triaged_at timestamptz NULL;
    CREATE INDEX IF NOT EXISTS ix_app_errors_occurred ON public.app_errors (occurred_at DESC);
    CREATE INDEX IF NOT EXISTS ix_app_errors_fingerprint ON public.app_errors (fingerprint, occurred_at DESC);

    CREATE TABLE IF NOT EXISTS public.admin_activity_logs (
        id           uuid PRIMARY KEY,
        occurred_at  timestamptz NOT NULL DEFAULT now(),
        actor_id     uuid NULL,
        actor_email  text NULL,
        actor_role   text NULL,
        action       text NOT NULL,
        target_type  text NULL,
        target_id    text NULL,
        tenant_id    uuid NULL,
        ip_address   text NULL,
        http_status  integer NULL,
        detail       text NULL
    );
    CREATE INDEX IF NOT EXISTS ix_admin_activity_occurred ON public.admin_activity_logs (occurred_at DESC);
    CREATE INDEX IF NOT EXISTS ix_admin_activity_actor ON public.admin_activity_logs (actor_id, occurred_at DESC);
    CREATE INDEX IF NOT EXISTS ix_admin_activity_tenant ON public.admin_activity_logs (tenant_id, occurred_at DESC);
    CREATE INDEX IF NOT EXISTS ix_admin_activity_action ON public.admin_activity_logs (action, occurred_at DESC);

    CREATE OR REPLACE FUNCTION public.admin_activity_logs_guard() RETURNS trigger AS $$
    BEGIN
        IF TG_OP = 'UPDATE' THEN
            RAISE EXCEPTION 'admin_activity_logs is append-only';
        END IF;
        IF TG_OP = 'DELETE' AND COALESCE(current_setting('coeurva.retention', true), '') <> 'on' THEN
            RAISE EXCEPTION 'admin_activity_logs rows can only be removed by the retention job';
        END IF;
        RETURN CASE TG_OP WHEN 'DELETE' THEN OLD ELSE NEW END;
    END;
    $$ LANGUAGE plpgsql;

    DROP TRIGGER IF EXISTS trg_admin_activity_logs_guard ON public.admin_activity_logs;
    CREATE TRIGGER trg_admin_activity_logs_guard BEFORE UPDATE OR DELETE ON public.admin_activity_logs
        FOR EACH ROW EXECUTE FUNCTION public.admin_activity_logs_guard();
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20260803090000_AddAdminLogs') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20260803090000_AddAdminLogs', '9.0.5');
    END IF;
END $EF$;
COMMIT;

