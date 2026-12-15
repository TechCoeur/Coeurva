/**
 * Regression tests for the TechCoeur Support Portal (admin portal).
 *
 * Tests are grouped into three layers:
 *   1. Unauthenticated — redirect behaviour
 *   2. Login page — form rendering and error states
 *   3. Authenticated — all pages with a mocked admin session + mocked API
 *
 * No real Supabase or backend calls are made. The Supabase auth endpoint is
 * intercepted for login-error tests; the admin API is intercepted for all
 * post-login tests.
 */

import { test, expect, mockAdminSession } from './fixtures'

// ── Helpers ────────────────────────────────────────────────────────────────

const SUPABASE_TOKEN_URL = '**/auth/v1/token**'
const ADMIN_API = '**/api/admin/**'

/** Intercept the Supabase token endpoint and return an error response. */
async function stubSupabaseAuthError(page: Parameters<typeof test>[1]['page'], message: string) {
  await page.route(SUPABASE_TOKEN_URL, route =>
    route.fulfill({ status: 400, json: { error: 'invalid_grant', error_description: message } })
  )
}

/** Minimal tenant row fixture used across multiple tests. */
const MOCK_TENANT = {
  tenantId: 'aaaabbbb-cccc-dddd-eeee-ffffaaaabbbb',
  businessName: 'Acme Corp',
  ownerEmail: 'owner@acme.com',
  planTier: 'pro',
  isActive: true,
  createdAt: '2024-01-15T00:00:00Z',
  userCount: 4,
}

/** Shape expected by AdminDashboardPage (see DashboardData in that file). */
const DASHBOARD_MOCK = {
  stats: {
    totalTenants: 42,
    newThisWeek: 3,
    activeLast30Days: 30,
    totalTenantsForPct: 42,
    failedJobsLast24H: 0,
    pendingOnboarding: 2,
    cancelledOnboarding: 1,
  },
  plans: { starter: 20, pro: 15, business: 5, enterprise: 1, other: 1 },
  registrations: {
    last7: 3,
    last30: 12,
    daily: [
      { day: 'Mon', count: 1 },
      { day: 'Tue', count: 0 },
      { day: 'Wed', count: 2 },
    ],
  },
  errors: { count: 0, tenantsAffected: 0, recent: [] },
}

const MOCK_PROFILE_RESPONSE = {
  profile: {
    ...MOCK_TENANT,
    suspensionReason: null,
    suspendedAt: null,
    payMongoSubscriptionId: 'sub_test_123',
    subscriptionStatus: 'active',
    nextBillingDate: '2025-02-15T00:00:00Z',
    nextBillingAmountPhp: 1500,
    seatLimit: 10,
    invoiceCount: 12,
  },
  planHistory: [
    { planTier: 'free', startedAt: '2024-01-15T00:00:00Z', endedAt: '2024-03-01T00:00:00Z' },
    { planTier: 'pro', startedAt: '2024-03-01T00:00:00Z', endedAt: null },
  ],
  recentBilling: [
    {
      transactionId: 'txn-001',
      amountPhp: 1500,
      status: 'paid',
      processedAt: '2025-01-15T10:00:00Z',
      payMongoPaymentId: 'pay_001',
    },
  ],
}

// ── 1. Unauthenticated redirects ───────────────────────────────────────────

test.describe('Admin — unauthenticated redirects', () => {
  const adminRoutes = [
    '/admin',
    '/admin/dashboard',
    '/admin/tenants',
    '/admin/tenants/some-tenant-id',
    '/admin/infrastructure',
    '/admin/errors',
    '/admin/activity',
    '/admin/portal-users',
  ]

  for (const route of adminRoutes) {
    test(`${route} redirects to /admin/login`, async ({ page }) => {
      await page.goto(route)
      await expect(page).toHaveURL(/\/admin\/login/)
    })
  }
})

// ── 2. Login page ──────────────────────────────────────────────────────────

test.describe('Admin login page', () => {
  test.beforeEach(async ({ page }) => {
    await page.goto('/admin/login')
  })

  test('renders the Support Portal branding', async ({ page }) => {
    await expect(page.locator('.admin-login-brand-sub')).toHaveText('Support Portal')
    await expect(page.locator('.admin-login-lockup')).toContainText('TechCoeur')
    await expect(page.locator('.admin-login-lockup')).toContainText('Coeurva')
  })

  test('renders sign-in form with email and password fields', async ({ page }) => {
    await expect(page.locator('#admin-email')).toBeVisible()
    await expect(page.locator('#admin-password')).toBeVisible()
    await expect(page.getByRole('button', { name: /sign in/i })).toBeVisible()
  })

  test('shows footer disclaimer', async ({ page }) => {
    await expect(page.getByText(/TechCoeur internal use only/i)).toBeVisible()
  })

  test('shows error when Supabase returns bad credentials', async ({ page }) => {
    await stubSupabaseAuthError(page, 'Invalid login credentials')
    await page.locator('#admin-email').fill('bad@techcoeur.com')
    await page.locator('#admin-password').fill('wrongpass')
    await page.getByRole('button', { name: /sign in/i }).click()
    await expect(page.locator('.auth-error')).toBeVisible()
    await expect(page.locator('.auth-error')).toContainText(/invalid login credentials/i)
  })

  test('shows "Access denied" for non-admin user (no techcoeur_admin claim)', async ({ page }) => {
    // Return a JWT whose payload lacks the techcoeur_admin claim
    const makeNonAdminJwt = () => {
      const enc = (obj: unknown) => Buffer.from(JSON.stringify(obj)).toString('base64url')
      const h = enc({ alg: 'HS256', typ: 'JWT' })
      const p = enc({ sub: 'user-id', email: 'user@example.com', app_metadata: {} })
      return `${h}.${p}.sig`
    }
    const supabaseSession = {
      access_token: makeNonAdminJwt(),
      token_type: 'bearer',
      expires_in: 3600,
      expires_at: Math.floor(Date.now() / 1000) + 3600,
      refresh_token: 'r',
      user: { id: 'user-id', email: 'user@example.com' },
    }
    await page.route(SUPABASE_TOKEN_URL, route =>
      route.fulfill({ status: 200, json: supabaseSession })
    )
    // Also intercept the signOut call that fires after the claim check fails
    await page.route('**/auth/v1/logout**', route => route.fulfill({ status: 204, body: '' }))

    await page.locator('#admin-email').fill('user@example.com')
    await page.locator('#admin-password').fill('somepass')
    await page.getByRole('button', { name: /sign in/i }).click()
    await expect(page.locator('.auth-error')).toContainText(/access denied/i)
  })

  test('submit button is disabled while signing in', async ({ page }) => {
    // Delay the response so we can observe the loading state
    await page.route(SUPABASE_TOKEN_URL, async route => {
      await new Promise(r => setTimeout(r, 500))
      await route.fulfill({ status: 400, json: { error: 'invalid_grant' } })
    })
    await page.locator('#admin-email').fill('agent@techcoeur.com')
    await page.locator('#admin-password').fill('pass')
    const btn = page.getByRole('button', { name: /sign in|signing in/i })
    await btn.click()
    await expect(btn).toBeDisabled()
    await expect(btn).toHaveText(/signing in…/i)
  })
})

// ── 3. Authenticated — shared setup ───────────────────────────────────────

const ME_ADMIN = {
  id: 'admin-test-id',
  fullName: 'Test Agent',
  email: 'agent@techcoeur.com',
  portalRole: 'admin',
  mfaVerified: true,
}

test.describe('Admin portal — authenticated', () => {
  test.beforeEach(async ({ page }) => {
    await mockAdminSession(page)
    // Prevent any real API calls from affecting tests
    await page.route(ADMIN_API, route =>
      route.fulfill({ status: 200, json: [] })
    )
  })

  // ── Dashboard ────────────────────────────────────────────────────────────

  test.describe('Dashboard', () => {
    test.beforeEach(async ({ page }) => {
      // AdminDashboardPage indexes into `data.stats`/`data.plans` unconditionally
      // once the fetch resolves — the outer beforeEach's catch-all `[]` mock has
      // no `.stats`, which crashes the component. Override with a matching shape.
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: DASHBOARD_MOCK })
      )
      await page.goto('/admin/dashboard')
    })

    test('renders the dashboard heading', async ({ page }) => {
      await expect(page.getByRole('heading', { name: 'Platform Overview' })).toBeVisible()
      await expect(page.getByText(/total tenants/i)).toBeVisible()
    })
  })

  // ── Sidebar / layout ─────────────────────────────────────────────────────

  test.describe('AdminLayout sidebar', () => {
    test.beforeEach(async ({ page }) => {
      // Same reason as the Dashboard describe above: /admin/dashboard renders
      // AdminDashboardPage, which needs a properly-shaped response.
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: DASHBOARD_MOCK })
      )
      // Registered last, so it wins over the catch-all above.
      await page.route('**/api/admin/me', route =>
        route.fulfill({ status: 200, json: ME_ADMIN })
      )
      await page.goto('/admin/dashboard')
    })

    test('shows the current page title and MFA badge in the topbar', async ({ page }) => {
      await expect(page.locator('.admin-topbar-title')).toHaveText('Dashboard')
      await expect(page.locator('.admin-topbar-secure')).toContainText('MFA verified')
    })

    test('renders all nav items', async ({ page }) => {
      const nav = page.locator('.admin-nav')
      await expect(nav.getByRole('link', { name: /dashboard/i })).toBeVisible()
      await expect(nav.getByRole('link', { name: /coeurva tenants/i })).toBeVisible()
      await expect(nav.getByRole('link', { name: /onboarding tickets/i })).toBeVisible()
      await expect(nav.getByRole('link', { name: /error log/i })).toBeVisible()
      await expect(nav.getByRole('link', { name: /activity log/i })).toBeVisible()
      await expect(nav.getByRole('link', { name: /portal users/i })).toBeVisible()
    })

    test('shows agent identity in sidebar', async ({ page }) => {
      await expect(page.locator('.admin-agent-name')).toBeVisible()
      await expect(page.locator('.admin-role-badge')).toHaveText('Portal Admin')
    })

    test('hides Portal Users from support agents', async ({ page }) => {
      await page.route('**/api/admin/me', route =>
        route.fulfill({ status: 200, json: { ...ME_ADMIN, portalRole: 'support_agent' } })
      )
      await page.goto('/admin/dashboard')
      await expect(page.locator('.admin-role-badge')).toHaveText('Support Agent')
      await expect(
        page.locator('.admin-nav').getByRole('link', { name: /portal users/i })
      ).toHaveCount(0)
    })

    test('nav links navigate to correct routes', async ({ page }) => {
      await page.locator('.admin-nav').getByRole('link', { name: /coeurva tenants/i }).click()
      await expect(page).toHaveURL(/\/admin\/tenants/)
    })

    test('sign out button redirects to /admin/login', async ({ page }) => {
      await page.route('**/auth/v1/logout**', route => route.fulfill({ status: 204, body: '' }))
      await page.getByRole('button', { name: /sign out/i }).click()
      await expect(page).toHaveURL(/\/admin\/login/)
    })

    test('"Open Coeurva App" link points to /', async ({ page }) => {
      const link = page.getByRole('link', { name: /open coeurva app/i })
      await expect(link).toHaveAttribute('href', '/')
    })
  })

  // ── Tenants page ─────────────────────────────────────────────────────────

  test.describe('Tenants search page', () => {
    test.beforeEach(async ({ page }) => {
      await page.goto('/admin/tenants')
    })

    test('renders the search input', async ({ page }) => {
      await expect(page.locator('.admin-search-input')).toBeVisible()
    })

    test('does not fetch or show the tenant table before any typing', async ({ page }) => {
      // The search is search-first: with no query and no plan filter the
      // component skips the fetch and renders no table at all.
      await expect(page.locator('.admin-search-input')).toBeVisible()
      await expect(page.locator('.admin-table-wrap')).toHaveCount(0)
    })

    test('shows skeleton rows while fetching', async ({ page }) => {
      // Delay the API response to observe loading state
      await page.route(ADMIN_API, async route => {
        await new Promise(r => setTimeout(r, 400))
        await route.fulfill({ status: 200, json: [] })
      })
      await page.locator('.admin-search-input').fill('Acme')
      await expect(page.locator('.admin-skeleton').first()).toBeVisible()
    })

    test('shows results when API returns data', async ({ page }) => {
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: [MOCK_TENANT] })
      )
      await page.locator('.admin-search-input').fill('Acme')
      await expect(page.locator('.admin-table-row--clickable').first()).toBeVisible()
      await expect(page.locator('.admin-table-cell--name').first()).toHaveText('Acme Corp')
    })

    test('shows active status badge for active tenant', async ({ page }) => {
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: [MOCK_TENANT] })
      )
      await page.locator('.admin-search-input').fill('Acme')
      await expect(page.locator('.admin-status-badge--active').first()).toHaveText('Active')
    })

    test('shows suspended badge for inactive tenant', async ({ page }) => {
      const suspended = { ...MOCK_TENANT, isActive: false }
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: [suspended] })
      )
      await page.locator('.admin-search-input').fill('suspended')
      await expect(page.locator('.admin-status-badge--suspended').first()).toHaveText('Suspended')
    })

    test('shows empty-state message when no results', async ({ page }) => {
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: [] })
      )
      await page.locator('.admin-search-input').fill('zzz-no-match')
      await expect(page.locator('.admin-table-empty')).toBeVisible()
      await expect(page.locator('.admin-table-empty')).toContainText('zzz-no-match')
    })

    test('clicking a tenant row navigates to the tenant profile', async ({ page }) => {
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: [MOCK_TENANT] })
      )
      await page.locator('.admin-search-input').fill('Acme')
      await page.locator('.admin-table-row--clickable').first().click()
      await expect(page).toHaveURL(new RegExp(`/admin/tenants/${MOCK_TENANT.tenantId}`))
    })

    test('clear button resets the search input', async ({ page }) => {
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: [MOCK_TENANT] })
      )
      await page.locator('.admin-search-input').fill('Acme')
      await expect(page.locator('.admin-table-row--clickable').first()).toBeVisible()

      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: [] })
      )
      await page.locator('.admin-search-clear').click()
      await expect(page.locator('.admin-search-input')).toHaveValue('')
      await expect(page.locator('.admin-table-wrap')).toHaveCount(0)
    })

    test('table header columns are correct', async ({ page }) => {
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: [MOCK_TENANT] })
      )
      await page.locator('.admin-search-input').fill('Acme')
      await expect(page.locator('.admin-table-wrap')).toBeVisible()
      const headers = page.locator('.admin-table-th')
      await expect(headers.nth(0)).toHaveText('Tenant ID')
      await expect(headers.nth(1)).toHaveText('Business Name')
      await expect(headers.nth(2)).toHaveText('Owner Email')
      await expect(headers.nth(3)).toHaveText('Plan')
      await expect(headers.nth(4)).toHaveText('Status')
      await expect(headers.nth(5)).toHaveText('Created')
      await expect(headers.nth(6)).toHaveText('Users')
    })
  })

  // ── Tenant profile page ───────────────────────────────────────────────────

  test.describe('Tenant profile page', () => {
    const profileUrl = `/admin/tenants/${MOCK_TENANT.tenantId}`

    test.beforeEach(async ({ page }) => {
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: MOCK_PROFILE_RESPONSE })
      )
      await page.goto(profileUrl)
    })

    test('renders the tenant business name as heading', async ({ page }) => {
      await expect(page.getByText('Acme Corp')).toBeVisible()
    })

    test('shows active status badge', async ({ page }) => {
      await expect(page.locator('.admin-status-badge--active').first()).toBeVisible()
    })

    test('does not show suspension banner for active tenant', async ({ page }) => {
      await expect(page.locator('.tp-suspension-banner')).not.toBeVisible()
    })

    test('renders metric cards', async ({ page }) => {
      await expect(page.locator('.tp-metric-card')).not.toHaveCount(0)
    })

    test('shows suspension banner for suspended tenant', async ({ page }) => {
      const suspendedProfile: typeof MOCK_PROFILE_RESPONSE = {
        ...MOCK_PROFILE_RESPONSE,
        profile: {
          ...MOCK_PROFILE_RESPONSE.profile,
          isActive: false,
          suspensionReason: 'Non-payment',
          suspendedAt: '2025-01-01T00:00:00Z',
        },
      }
      await page.route(ADMIN_API, route =>
        route.fulfill({ status: 200, json: suspendedProfile })
      )
      await page.goto(profileUrl)
      await expect(page.locator('.tp-suspension-banner')).toBeVisible()
      await expect(page.locator('.tp-suspension-banner')).toContainText(/Tenant Suspended/i)
      await expect(page.locator('.tp-suspension-reason')).toContainText('Non-payment')
    })

    test('renders plan history with correct tier labels', async ({ page }) => {
      await page.getByRole('button', { name: /^subscription$/i }).click()
      // 'Free' only appears in plan history; 'Pro' appears in current-plan row
      await expect(page.getByText('Free').first()).toBeVisible()
      await expect(page.getByText('Pro').first()).toBeVisible()
    })

    test('renders billing transaction with Paid badge', async ({ page }) => {
      await page.getByRole('button', { name: /^subscription$/i }).click()
      await expect(page.locator('.tp-tx-badge--paid')).toBeVisible()
      await expect(page.locator('.tp-tx-badge--paid')).toHaveText('paid')
    })
  })

  // ── Stub / placeholder routes ─────────────────────────────────────────────

  test.describe('Stub routes — no crash', () => {
    const NOW = '2026-01-01T00:00:00Z'
    const HEALTH_MOCK = {
      checkedAt: NOW,
      overallStatus: 'operational',
      services: [
        { name: 'API', status: 'healthy', checkedAt: NOW, metrics: [{ key: 'Latency', value: '12ms', status: 'healthy' }] },
      ],
      heartbeat: {
        apiLatencyP50Ms: 12, apiLatencyP95Ms: 40, apiErrorRate1H: 0, apiRequestsPerMin: 5,
        jobsRunning: 0, jobsPending: 0, jobsFailed24H: 0, jobsCompleted24H: 10,
        activeSessions: 3, activeTenants: 2,
      },
      deployment: {
        version: '1.0.0', commitHash: 'abc1234', branch: 'main', deployedAt: NOW,
        deployedBy: null, uptime30DPct: 99.9, errorRate1H: 0,
      },
      incidents: [],
    }
    const PORTAL_USERS_MOCK = [
      {
        id: 'agent-1', fullName: 'Test Agent', email: 'agent@techcoeur.com',
        portalRole: 'support_agent', isActive: true, lastLoginAt: null, createdAt: NOW,
        createdByName: null, suspensionReason: null, suspendedAt: null,
      },
    ]

    // Each stub route renders a different page, so each gets a response of
    // the shape that page expects.
    const stubs: { route: string; mock: unknown }[] = [
      { route: '/admin/infrastructure', mock: HEALTH_MOCK },
      { route: '/admin/errors', mock: { items: [], total: 0, page: 1, pageSize: 25, grouped: true } },
      { route: '/admin/activity', mock: { items: [], total: 0, page: 1, pageSize: 25, canExport: false } },
      { route: '/admin/portal-users', mock: PORTAL_USERS_MOCK },
    ]

    for (const { route, mock } of stubs) {
      test(`${route} loads inside admin shell without JS error`, async ({ page }) => {
        await page.route(ADMIN_API, r => r.fulfill({ status: 200, json: mock }))
        const errors: string[] = []
        page.on('pageerror', err => errors.push(err.message))
        await page.goto(route)
        await page.waitForLoadState('domcontentloaded')
        // Should still be inside the admin shell (sidebar visible)
        await expect(page.locator('.admin-sidebar')).toBeVisible()
        await page.waitForLoadState('networkidle')
        expect(errors.filter(e => !e.includes('Failed to fetch'))).toHaveLength(0)
      })
    }
  })
})
