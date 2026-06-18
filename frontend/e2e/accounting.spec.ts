/**
 * Accounting page regression tests.
 * Verifies UI structure and interactions that should survive refactors.
 */
import { test, expect } from '@playwright/test'
import { mockSupabaseSession } from './fixtures'

// Accounting pages use div.page-title or AppShell subtitle rather than semantic h1-h3.
// We locate by text content to be resilient to markup changes.

test.describe('Chart of Accounts page', () => {
  test.beforeEach(async ({ page }) => {
    await mockSupabaseSession(page)
    await page.goto('/accounting/chart-of-accounts')
  })

  test('page renders the chart-of-accounts subtitle', async ({ page }) => {
    // AppShell renders this as a subtitle in the topbar
    await expect(page.getByText(/chart of accounts/i).first()).toBeVisible({ timeout: 10_000 })
  })
})

test.describe('General Ledger page', () => {
  test.beforeEach(async ({ page }) => {
    await mockSupabaseSession(page)
    await page.goto('/accounting/ledger')
  })

  test('page renders the general-ledger title', async ({ page }) => {
    await expect(page.locator('.page-title').filter({ hasText: /general ledger/i })).toBeVisible({ timeout: 10_000 })
  })
})

test.describe('Bank Reconciliation page', () => {
  test.beforeEach(async ({ page }) => {
    await mockSupabaseSession(page)
    await page.goto('/accounting/reconciliation')
  })

  test('page renders the reconciliation heading', async ({ page }) => {
    await expect(page.getByRole('heading', { name: /bank reconciliation/i }).first()).toBeVisible({ timeout: 10_000 })
  })
})

test.describe('New Journal Entry page', () => {
  test.beforeEach(async ({ page }) => {
    await mockSupabaseSession(page)
    await page.goto('/accounting/new')
  })

  test('page renders the new-journal-entry title', async ({ page }) => {
    await expect(page.locator('.page-title').filter({ hasText: /new journal entry/i })).toBeVisible({ timeout: 10_000 })
  })
})
