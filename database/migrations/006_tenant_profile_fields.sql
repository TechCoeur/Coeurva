-- Add business profile fields to tenants table
ALTER TABLE public.tenants
    ADD COLUMN IF NOT EXISTS address       text,
    ADD COLUMN IF NOT EXISTS phone         varchar(30),
    ADD COLUMN IF NOT EXISTS contact_email varchar(254),
    ADD COLUMN IF NOT EXISTS logo_url      text;
