import { test as base, type Page } from '@playwright/test'

/**
 * Injects a fake Supabase session into localStorage so tests can reach
 * authenticated pages without hitting a real Supabase backend.
 *
 * Set TEST_USER_EMAIL / TEST_USER_PASSWORD env vars and call
 * `test.use({ storageState: 'e2e/.auth/user.json' })` after running
 * the `auth:setup` project to use real credentials instead.
 */
export async function mockSupabaseSession(page: Page, overrides: Record<string, unknown> = {}) {
  const fakeSession = {
    access_token: 'fake-access-token',
    token_type: 'bearer',
    expires_in: 3600,
    expires_at: Math.floor(Date.now() / 1000) + 3600,
    refresh_token: 'fake-refresh-token',
    user: {
      id: 'test-user-id',
      email: 'test@example.com',
      role: 'authenticated',
      app_metadata: { provider: 'email' },
      user_metadata: { full_name: 'Test User' },
      ...overrides,
    },
  }

  await page.addInitScript((session) => {
    // Supabase v2 stores the Session object directly (not wrapped in { currentSession: ... }).
    // _isValidSession() checks for access_token/refresh_token/expires_at at the top level.
    localStorage.setItem('sb-fnyxhsictgsmdleceadg-auth-token', JSON.stringify(session))
  }, fakeSession)
}

/**
 * Injects a fake Supabase session for an admin (TechCoeur support agent).
 * The access_token is a crafted JWT carrying app_metadata.techcoeur_admin = true
 * so AdminAuthContext's hasAdminClaim() passes without a real Supabase call.
 */
export async function mockAdminSession(page: Page, overrides: Record<string, unknown> = {}) {
  // Build a minimal JWT whose payload satisfies hasAdminClaim() / hasVerifiedMfa()
  const makeAdminJwt = () => {
    // Use standard base64 (not base64url) — the browser's atob() in hasAdminClaim()
    // requires standard base64 with +/= chars, not the URL-safe -/_ variant.
    const enc = (obj: unknown) =>
      Buffer.from(JSON.stringify(obj)).toString('base64')
    const header = enc({ alg: 'HS256', typ: 'JWT' })
    const payload = enc({
      sub: 'admin-test-id',
      email: 'agent@techcoeur.com',
      app_metadata: { techcoeur_admin: true },
      aal: 'aal2', // MFA-verified session; aal1 would be redirected to /admin/mfa
      exp: Math.floor(Date.now() / 1000) + 3600,
    })
    return `${header}.${payload}.fake-signature`
  }

  const fakeSession = {
    access_token: makeAdminJwt(),
    token_type: 'bearer',
    expires_in: 3600,
    expires_at: Math.floor(Date.now() / 1000) + 3600,
    refresh_token: 'fake-admin-refresh-token',
    user: {
      id: 'admin-test-id',
      email: 'agent@techcoeur.com',
      role: 'authenticated',
      app_metadata: { provider: 'email', techcoeur_admin: true },
      user_metadata: { full_name: 'Test Agent' },
      ...overrides,
    },
  }

  await page.addInitScript((session) => {
    localStorage.setItem('sb-fnyxhsictgsmdleceadg-auth-token', JSON.stringify(session))
  }, fakeSession)
}

export const test = base
export { expect } from '@playwright/test'
