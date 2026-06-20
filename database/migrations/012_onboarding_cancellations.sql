-- Audit log for tenants who cancelled during onboarding.
-- The tenant record is hard-deleted on cancel, so this table preserves the snapshot.
CREATE TABLE IF NOT EXISTS public.onboarding_cancellations (
    id                  UUID            PRIMARY KEY DEFAULT gen_random_uuid(),
    business_name       VARCHAR(255)    NOT NULL,
    owner_email         VARCHAR(254)    NOT NULL,
    phone               VARCHAR(50),
    plan_tier           VARCHAR(50)     NOT NULL DEFAULT 'starter',
    onboarded_by_email  VARCHAR(254),
    cancelled_at        TIMESTAMPTZ     NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_onboarding_cancellations_cancelled_at
    ON public.onboarding_cancellations (cancelled_at DESC);
