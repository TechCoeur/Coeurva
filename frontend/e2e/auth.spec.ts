import { test, expect } from '@playwright/test'

test.describe('Auth — unauthenticated redirects', () => {
  // Only routes that actively redirect to /login when there is no session.
  // Pages that rely purely on AuthContext (invoices, payments, accounting, settings/profile)
  // show an empty shell instead of redirecting — those are covered in navigation.spec.ts.
  const protectedRoutes = [
    '/dashboard',
    '/reports',
    '/team',
    '/settings/team',
    '/settings/audit-log',
    '/settings/sub-accounts',
  ]

  for (const route of protectedRoutes) {
    test(`${route} redirects to /login when unauthenticated`, async ({ page }) => {
      await page.goto(route)
      await expect(page).toHaveURL(/\/login/)
    })
  }
})

test.describe('Login page', () => {
  test.beforeEach(async ({ page }) => {
    await page.goto('/login')
  })

  test('renders sign-in form', async ({ page }) => {
    await expect(page.locator('#email')).toBeVisible()
    await expect(page.locator('#password')).toBeVisible()
    await expect(page.getByRole('button', { name: /sign in/i })).toBeVisible()
  })

  test('shows Google sign-in button', async ({ page }) => {
    await expect(page.getByRole('button', { name: /google/i })).toBeVisible()
  })

  test('links to register and forgot-password', async ({ page }) => {
    await expect(page.getByRole('link', { name: /create one free|sign up|register/i })).toBeVisible()
    await expect(page.getByRole('link', { name: /forgot password/i })).toBeVisible()
  })

  test('navigates to register page', async ({ page }) => {
    await page.getByRole('link', { name: /create one free|sign up|register/i }).click()
    await expect(page).toHaveURL(/\/register/)
  })

  test('navigates to forgot-password page', async ({ page }) => {
    await page.getByRole('link', { name: /forgot password/i }).click()
    await expect(page).toHaveURL(/\/forgot-password/)
  })

  test('shows session-expired banner when ?reason=inactivity', async ({ page }) => {
    await page.goto('/login?reason=inactivity')
    await expect(page.getByRole('status')).toContainText(/session expired/i)
  })

  test('shows password-updated banner when ?message=password-updated', async ({ page }) => {
    await page.goto('/login?message=password-updated')
    await expect(page.getByRole('status')).toContainText(/password updated/i)
  })
})

test.describe('Register page', () => {
  test('renders registration form', async ({ page }) => {
    await page.goto('/register')
    await expect(page.locator('input[type="email"]')).toBeVisible()
    await expect(page.locator('#password')).toBeVisible()
    await expect(page.locator('button[type="submit"].auth-submit')).toBeVisible()
  })

  test('links back to login', async ({ page }) => {
    await page.goto('/register')
    await expect(page.getByRole('link', { name: /sign in|log in/i })).toBeVisible()
  })
})

test.describe('Forgot-password page', () => {
  test('renders email input and submit button', async ({ page }) => {
    await page.goto('/forgot-password')
    await expect(page.locator('input[type="email"]')).toBeVisible()
    await expect(page.getByRole('button', { name: /send|reset/i })).toBeVisible()
  })
})

test.describe('Unknown routes', () => {
  test('redirects unknown paths to /login', async ({ page }) => {
    await page.goto('/this-does-not-exist')
    await expect(page).toHaveURL(/\/login/)
  })
})
