-- Allow tenants to specify a preferred/corrected email when submitting a wrong-info ticket
ALTER TABLE public.onboarding_tickets
    ADD COLUMN IF NOT EXISTS requested_email TEXT;
