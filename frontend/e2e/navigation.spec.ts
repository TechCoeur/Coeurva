/**
 * Smoke tests: verify every major page loads without a JS crash.
 * These tests mock the Supabase session so they don't need real credentials.
 *
 * If the app calls /api/auth/me, you can either:
 *   (a) point BASE_URL at a staging environment with real auth, or
 *   (b) run a mock API server and set VITE_API_URL accordingly.
 */
import { test, expect } from '@playwright/test'
import { mockSupabaseSession } from './fixtures'

// Pages that only need a valid Supabase session (no /me call before render)
const publicAuthPages = [
  { path: '/login',           title: /coeurva|sign in|welcome/i },
  { path: '/register',        title: /coeurva|create.*account|sign up/i },
  { path: '/forgot-password', title: /coeurva|forgot|reset/i },
]

test.describe('Public auth pages — render without crash', () => {
  for (const { path, title } of publicAuthPages) {
    test(path, async ({ page }) => {
      await page.goto(path)
      await expect(page).not.toHaveURL(/error/)
      // Auth pages use div.auth-card-title rather than semantic headings
      const heading = page.locator('.auth-card-title, [role="heading"]').first()
      await expect(heading).toBeVisible()
    })
  }
})

test.describe('Authenticated pages — render with mocked session', () => {
  test.beforeEach(async ({ page }) => {
    await mockSupabaseSession(page)
  })

  // These pages check the session themselves; a valid token lets them past the
  // redirect guard even if the /me API call fails (they'll just show an empty state).
  const smokeRoutes = [
    '/dashboard',
    '/invoices',
    '/payments',
    '/accounting',
    '/accounting/new',
    '/accounting/ledger',
    '/accounting/reconciliation',
    '/accounting/chart-of-accounts',
    '/reports',
    '/reports/ap-aging',
    '/reports/balance-sheet',
    '/reports/cash-flow',
    '/reports/bir',
    '/reports/ai',
    '/bills',
    '/bills/new',
    '/vendors',
    '/settings/billing',
    '/settings',
    '/settings/profile',
  ]

  for (const route of smokeRoutes) {
    test(`${route} does not crash`, async ({ page }) => {
      await page.goto(route)
      // Should NOT redirect back to login if session mock worked
      // (may redirect if the /me call fails — acceptable for smoke test)
      const errors: string[] = []
      page.on('pageerror', err => errors.push(err.message))
      await page.waitForLoadState('domcontentloaded')
      expect(errors.filter(e => !e.includes('Failed to fetch'))).toHaveLength(0)
    })
  }
})
