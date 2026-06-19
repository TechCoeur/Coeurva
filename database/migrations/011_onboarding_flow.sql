-- Migration: onboarding flow support
-- Adds onboarded_by_email to tenants, and two new tables for
-- token-gated cancel/wrong-info actions and support tickets.

ALTER TABLE public.tenants
    ADD COLUMN IF NOT EXISTS onboarded_by_email VARCHAR(254);

CREATE TABLE IF NOT EXISTS public.onboarding_tokens (
    id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       UUID NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
    token           UUID NOT NULL UNIQUE DEFAULT gen_random_uuid(),
    action          VARCHAR(50) NOT NULL,   -- 'cancel' | 'wrong_info'
    expires_at      TIMESTAMP NOT NULL DEFAULT NOW() + INTERVAL '7 days',
    used_at         TIMESTAMP,
    created_at      TIMESTAMP NOT NULL DEFAULT NOW(),
    updated_at      TIMESTAMP NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_onboarding_tokens_token ON public.onboarding_tokens(token);
CREATE INDEX IF NOT EXISTS idx_onboarding_tokens_tenant ON public.onboarding_tokens(tenant_id);

CREATE TABLE IF NOT EXISTS public.onboarding_tickets (
    id                  UUID PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id           UUID NOT NULL REFERENCES public.tenants(id) ON DELETE CASCADE,
    assigned_to_email   VARCHAR(254) NOT NULL,
    message             TEXT,
    status              VARCHAR(50) NOT NULL DEFAULT 'open',   -- 'open' | 'resolved'
    created_at          TIMESTAMP NOT NULL DEFAULT NOW(),
    updated_at          TIMESTAMP NOT NULL DEFAULT NOW(),
    resolved_at         TIMESTAMP
);

CREATE INDEX IF NOT EXISTS idx_onboarding_tickets_tenant ON public.onboarding_tickets(tenant_id);
CREATE INDEX IF NOT EXISTS idx_onboarding_tickets_status ON public.onboarding_tickets(status);
