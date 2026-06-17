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
    // Supabase stores the session under a project-keyed key; use a wildcard approach
    localStorage.setItem(
      'sb-fnyxhsictgsmdleceadg-auth-token',
      JSON.stringify({ currentSession: session, expiresAt: session.expires_at })
    )
  }, fakeSession)
}

export const test = base
export { expect } from '@playwright/test'
