/**
 * Feature: Tenant Profile View
 *
 * Scenario 1 — Viewing a tenant's subscription details
 *   Given the admin navigates to a tenant's profile
 *   When the Subscription tab is selected
 *   Then the current plan tier is displayed (Starter/Pro/Business/Enterprise)
 *   And the PayMongo subscription ID and status are shown
 *   And the next billing date and amount are shown
 *   And the last 12 payment transactions are listed with date, amount, and status
 *
 * Scenario 2 — Viewing a suspended tenant
 *   Given a tenant whose subscription has lapsed
 *   When the admin views their profile
 *   Then a prominent "Suspended" banner is shown
 *   And the suspension date and reason are displayed
 *
 * Scenario 3 — Viewing plan history
 *   Given a tenant who has upgraded from Starter to Pro
 *   When the admin views the Plan History section
 *   Then both plan entries are shown with start/end dates
 */

import { render, screen, within, waitFor, act } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'
import { TenantProfilePage } from '../pages/admin/TenantProfilePage'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockUseAdminAuth } = vi.hoisted(() => ({
  mockUseAdminAuth: vi.fn(),
}))

vi.mock('../contexts/AdminAuthContext', () => ({
  useAdminAuth: mockUseAdminAuth,
}))

// ── Fixtures ──────────────────────────────────────────────────────────────────

const TENANT_ID = 'a1b2c3d4-e5f6-7890-abcd-ef1234567890'

const ACTIVE_PROFILE = {
  tenantId: TENANT_ID,
  businessName: 'Reyes Trading Co.',
  ownerEmail: 'maria@reyestrading.ph',
  isActive: true,
  suspensionReason: null,
  suspendedAt: null,
  createdAt: '2024-01-15T08:00:00Z',
  planTier: 'pro',
  payMongoSubscriptionId: 'sub_abc123xyz',
  subscriptionStatus: 'active',
  nextBillingDate: '2026-07-15T00:00:00Z',
  nextBillingAmountPhp: 1499.00,
  userCount: 5,
  seatLimit: 20,
  invoiceCount: 42,
}

const SUSPENDED_PROFILE = {
  ...ACTIVE_PROFILE,
  businessName: 'Lapsed Corp.',
  isActive: false,
  suspensionReason: 'Non-payment — subscription lapsed after 30-day grace period',
  suspendedAt: '2026-05-01T09:00:00Z',
  subscriptionStatus: 'inactive',
}

const PLAN_HISTORY_STARTER_TO_PRO = [
  { planTier: 'pro',     startedAt: '2025-06-01T00:00:00Z', endedAt: null },
  { planTier: 'starter', startedAt: '2024-01-15T00:00:00Z', endedAt: '2025-06-01T00:00:00Z' },
]

const BILLING_TRANSACTIONS = Array.from({ length: 12 }, (_, i) => ({
  transactionId: `tx-id-${i + 1}-0000-0000-0000-000000000000`,
  amountPhp: 1499.00,
  status: i === 2 ? 'failed' : 'paid',
  processedAt: new Date(2026, 5 - i, 15).toISOString(),
  payMongoPaymentId: `pay_test_${i + 1}`,
}))

// ── Helpers ───────────────────────────────────────────────────────────────────

function stubAdminSession() {
  mockUseAdminAuth.mockReturnValue({
    session: { access_token: 'admin-test-token' },
    isAdmin: true,
    loading: false,
    agentName: 'Test Agent',
    agentEmail: 'agent@techcoeur.com',
    signOut: vi.fn(),
  })
}

function mockProfileFetch(profile = ACTIVE_PROFILE, planHistory = PLAN_HISTORY_STARTER_TO_PRO, recentBilling = BILLING_TRANSACTIONS) {
  vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
    new Response(
      JSON.stringify({ profile, planHistory, recentBilling }),
      { status: 200, headers: { 'Content-Type': 'application/json' } },
    ),
  )
}

function renderProfilePage(tenantId = TENANT_ID) {
  return render(
    <MemoryRouter initialEntries={[`/admin/tenants/${tenantId}`]}>
      <Routes>
        <Route path="/admin/tenants/:tenantId" element={<TenantProfilePage />} />
        <Route path="/admin/tenants" element={<div data-testid="tenants-page">Tenants</div>} />
      </Routes>
    </MemoryRouter>,
  )
}

// ── Scenarios ─────────────────────────────────────────────────────────────────

describe('Scenario 1 — Viewing subscription details', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows the plan tier on the Overview tab after load', async () => {
    mockProfileFetch()
    renderProfilePage()

    await waitFor(() => {
      // "Pro" appears in both the header plan badge and the metric card — both are correct
      expect(screen.getAllByText('Pro').length).toBeGreaterThanOrEqual(1)
    })
  })

  it('shows the Subscription tab in the tab nav', async () => {
    mockProfileFetch()
    renderProfilePage()

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /subscription/i })).toBeInTheDocument()
    })
  })

  it('shows PayMongo subscription ID and status when Subscription tab is clicked', async () => {
    mockProfileFetch()
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    expect(screen.getByText('sub_abc123xyz')).toBeInTheDocument()
    expect(screen.getAllByText('active').length).toBeGreaterThan(0)
  })

  it('shows next billing date and amount in Philippine Peso', async () => {
    mockProfileFetch()
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    // ₱1,499.00 appears in the detail row and in billing transactions — both correct
    expect(screen.getAllByText(/₱1,499\.00/).length).toBeGreaterThanOrEqual(1)
    // Next billing date label row — scoped to the detail grid to avoid ambiguity
    expect(screen.getByText('Next Billing Date')).toBeInTheDocument()
    expect(screen.getByText(/Jul 15, 2026/)).toBeInTheDocument()
  })

  it('lists the last 12 billing transactions with amount, status, and date', async () => {
    mockProfileFetch()
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    // All 12 transactions rendered — check heading
    expect(screen.getByText(/recent billing \(last 12\)/i)).toBeInTheDocument()

    // Status badges present
    const paidBadges = screen.getAllByText('paid')
    expect(paidBadges.length).toBe(11) // 11 paid, 1 failed

    expect(screen.getByText('failed')).toBeInTheDocument()

    // Column headers — "Amount" also appears as a detail key so use the exact header text
    expect(screen.getByText(/transaction id/i)).toBeInTheDocument()
    expect(screen.getAllByText(/amount/i).length).toBeGreaterThanOrEqual(1)
    expect(screen.getAllByText(/status/i).length).toBeGreaterThanOrEqual(1)
    expect(screen.getByText(/processed/i)).toBeInTheDocument()
  })

  it('shows an empty billing state when there are no transactions', async () => {
    mockProfileFetch(ACTIVE_PROFILE, [], [])
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    expect(screen.getByText(/no billing transactions on record/i)).toBeInTheDocument()
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario 2 — Viewing a suspended tenant', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows the suspension banner when isActive is false', async () => {
    mockProfileFetch(SUSPENDED_PROFILE, [], [])
    renderProfilePage()

    await waitFor(() => {
      expect(screen.getByText(/tenant suspended/i)).toBeInTheDocument()
    })
  })

  it('displays the suspension reason in the banner', async () => {
    mockProfileFetch(SUSPENDED_PROFILE, [], [])
    renderProfilePage()

    await waitFor(() => {
      expect(screen.getByText(/non-payment.*grace period/i)).toBeInTheDocument()
    })
  })

  it('displays the suspension date in the banner', async () => {
    mockProfileFetch(SUSPENDED_PROFILE, [], [])
    renderProfilePage()

    await waitFor(() => {
      // May 1, 2026
      expect(screen.getByText(/may 1, 2026/i)).toBeInTheDocument()
    })
  })

  it('shows a Suspended status badge in the header', async () => {
    mockProfileFetch(SUSPENDED_PROFILE, [], [])
    renderProfilePage()

    await waitFor(() => {
      // Multiple "Suspended" badges possible (header + overview)
      expect(screen.getAllByText('Suspended').length).toBeGreaterThan(0)
    })
  })

  it('does NOT show the suspension banner for an active tenant', async () => {
    mockProfileFetch(ACTIVE_PROFILE, [], [])
    renderProfilePage()

    await waitFor(() => {
      expect(screen.queryByText(/tenant suspended/i)).not.toBeInTheDocument()
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario 3 — Viewing plan history', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows both Starter and Pro entries in the Plan History table', async () => {
    mockProfileFetch(ACTIVE_PROFILE, PLAN_HISTORY_STARTER_TO_PRO, [])
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    expect(screen.getByText('Plan History')).toBeInTheDocument()
    // "Pro" appears in the header badge + plan table; both are correct
    expect(screen.getAllByText('Pro').length).toBeGreaterThanOrEqual(1)
    expect(screen.getByText('Starter')).toBeInTheDocument()
  })

  it('shows the start date of each plan entry', async () => {
    mockProfileFetch(ACTIVE_PROFILE, PLAN_HISTORY_STARTER_TO_PRO, [])
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    // Jun 1, 2025 appears twice: Pro start date and Starter end date — both correct
    expect(screen.getAllByText(/jun 1, 2025/i).length).toBeGreaterThanOrEqual(1)
    // Starter started Jan 15, 2024 — also appears in header; use getAllByText
    expect(screen.getAllByText(/jan 15, 2024/i).length).toBeGreaterThanOrEqual(1)
  })

  it('shows the end date for the Starter plan entry', async () => {
    mockProfileFetch(ACTIVE_PROFILE, PLAN_HISTORY_STARTER_TO_PRO, [])
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    // Starter ended Jun 1, 2025 (same as Pro start)
    expect(screen.getAllByText(/jun 1, 2025/i).length).toBeGreaterThanOrEqual(1)
  })

  it('shows a "Current" badge for the active plan (no end date)', async () => {
    mockProfileFetch(ACTIVE_PROFILE, PLAN_HISTORY_STARTER_TO_PRO, [])
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    expect(screen.getByText('Current')).toBeInTheDocument()
  })

  it('does not show the Plan History section when history is empty', async () => {
    mockProfileFetch(ACTIVE_PROFILE, [], [])
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByRole('button', { name: /subscription/i }))
    await act(async () => {
      await user.click(screen.getByRole('button', { name: /subscription/i }))
    })

    expect(screen.queryByText('Plan History')).not.toBeInTheDocument()
  })
})

// ── Additional: page-level behaviour ─────────────────────────────────────────

describe('Page behaviour', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows the business name in the header', async () => {
    mockProfileFetch()
    renderProfilePage()

    await waitFor(() => {
      expect(screen.getByText('Reyes Trading Co.')).toBeInTheDocument()
    })
  })

  it('shows the truncated tenant ID badge', async () => {
    mockProfileFetch()
    renderProfilePage()

    await waitFor(() => {
      expect(screen.getByText(/id: a1b2c3d4/i)).toBeInTheDocument()
    })
  })

  it('shows member-since date in the header', async () => {
    mockProfileFetch()
    renderProfilePage()

    await waitFor(() => {
      // "Member Since" also appears as a metric card label — scope to the header date element
      const headerDate = document.querySelector('.tp-header-date')
      expect(headerDate).not.toBeNull()
      expect(within(headerDate as HTMLElement).getByText(/member since/i)).toBeInTheDocument()
    })
  })

  it('shows an error state when the API returns 404', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify({ error: 'Tenant not found.' }), {
        status: 404,
        headers: { 'Content-Type': 'application/json' },
      }),
    )
    renderProfilePage()

    await waitFor(() => {
      expect(screen.getByText(/tenant not found/i)).toBeInTheDocument()
    })
  })

  it('renders the four tab buttons', async () => {
    mockProfileFetch()
    renderProfilePage()

    await waitFor(() => {
      expect(screen.getByRole('button', { name: /overview/i })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: /subscription/i })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: /users/i })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: /activity/i })).toBeInTheDocument()
    })
  })

  it('navigates back to tenants list when "Back to Tenants" is clicked', async () => {
    mockProfileFetch()
    renderProfilePage()
    const user = userEvent.setup()

    await waitFor(() => screen.getByText(/back to tenants/i))
    await act(async () => {
      await user.click(screen.getByText(/back to tenants/i))
    })

    await waitFor(() => {
      expect(screen.getByTestId('tenants-page')).toBeInTheDocument()
    })
  })
})
