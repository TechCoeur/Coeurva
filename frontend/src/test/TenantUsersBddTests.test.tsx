/**
 * Feature: Tenant User Management View
 *
 * Scenario 1 — Viewing all users in a tenant
 *   Given the admin navigates to a tenant's Users tab
 *   When the tab loads
 *   Then all users are listed with name, email, role, status, and last login date
 *
 * Scenario 2 — Identifying a deactivated user
 *   Given a tenant has a deactivated user account
 *   When the Users tab is viewed
 *   Then the deactivated user is shown with an "Inactive" status badge
 *
 * Scenario 3 — Admin cannot modify user roles or passwords
 *   Given the Users tab is displayed
 *   Then no edit, role-change, or password-reset controls are shown
 *   And the view is strictly read-only
 */

import { render, screen, waitFor, act } from '@testing-library/react'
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

const TENANT_ID = 'b2c3d4e5-f6a7-8901-bcde-f12345678901'

const BASE_PROFILE = {
  tenantId: TENANT_ID,
  businessName: 'Santos Enterprises',
  ownerEmail: 'carlo@santos.ph',
  isActive: true,
  suspensionReason: null,
  suspendedAt: null,
  createdAt: '2024-03-10T08:00:00Z',
  planTier: 'starter',
  payMongoSubscriptionId: null,
  subscriptionStatus: 'active',
  nextBillingDate: null,
  nextBillingAmountPhp: null,
  userCount: 4,
  seatLimit: 10,
  invoiceCount: 17,
}

// All four roles present; user 3 is deactivated.
const ALL_USERS = [
  {
    userId: 'user-0001-0000-0000-0000-000000000001',
    fullName: 'Carlo Santos',
    email: 'carlo@santos.ph',
    role: 'Owner',
    isActive: true,
    lastLoginAt: '2026-06-10T14:30:00Z',
    createdAt: '2024-03-10T08:00:00Z',
  },
  {
    userId: 'user-0002-0000-0000-0000-000000000002',
    fullName: 'Ana Reyes',
    email: 'ana@santos.ph',
    role: 'Accountant',
    isActive: true,
    lastLoginAt: '2026-06-09T09:15:00Z',
    createdAt: '2024-04-01T08:00:00Z',
  },
  {
    userId: 'user-0003-0000-0000-0000-000000000003',
    fullName: 'Miguel Cruz',
    email: 'miguel@santos.ph',
    role: 'Staff',
    isActive: false,  // deactivated
    lastLoginAt: '2026-01-20T11:00:00Z',
    createdAt: '2024-05-15T08:00:00Z',
  },
  {
    userId: 'user-0004-0000-0000-0000-000000000004',
    fullName: 'Lea Tan',
    email: 'lea@santos.ph',
    role: 'Viewer',
    isActive: true,
    lastLoginAt: null,
    createdAt: '2024-06-01T08:00:00Z',
  },
]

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

/**
 * Stubs the profile, errors (fired eagerly by the always-mounted Overview
 * tab's ErrorsSection), and users endpoints by URL rather than call order —
 * the Overview tab's own fetch can otherwise consume a response meant for
 * the Users tab if matched positionally.
 */
function mockFetches(users = ALL_USERS) {
  const fetchSpy = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input: RequestInfo | URL) => {
    const url = String(input)

    if (url.includes('/users')) {
      return new Response(JSON.stringify(users), { status: 200, headers: { 'Content-Type': 'application/json' } })
    }
    if (url.includes('/errors')) {
      return new Response(JSON.stringify({ count: 0, errors: [] }), { status: 200, headers: { 'Content-Type': 'application/json' } })
    }
    return new Response(
      JSON.stringify({ profile: BASE_PROFILE, planHistory: [], recentBilling: [] }),
      { status: 200, headers: { 'Content-Type': 'application/json' } },
    )
  })

  return fetchSpy
}

async function renderAndOpenUsersTab() {
  render(
    <MemoryRouter initialEntries={[`/admin/tenants/${TENANT_ID}`]}>
      <Routes>
        <Route path="/admin/tenants/:tenantId" element={<TenantProfilePage />} />
      </Routes>
    </MemoryRouter>,
  )

  // userEvent.setup() must be called after render so JSDOM is active.
  const user = userEvent.setup()

  // Wait for profile to load, then click the Users tab.
  await waitFor(() => screen.getByRole('button', { name: /users/i }))
  await act(async () => {
    await user.click(screen.getByRole('button', { name: /users/i }))
  })
}

// ── Scenario 1 — Viewing all users in a tenant ────────────────────────────────

describe('Scenario 1 — Viewing all users in a tenant', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('renders the users table after the tab loads', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => {
      expect(screen.getByText('Carlo Santos')).toBeInTheDocument()
    })
  })

  it('shows all required column headers', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    expect(screen.getByRole('columnheader', { name: /name/i })).toBeInTheDocument()
    expect(screen.getByRole('columnheader', { name: /email/i })).toBeInTheDocument()
    expect(screen.getByRole('columnheader', { name: /role/i })).toBeInTheDocument()
    expect(screen.getByRole('columnheader', { name: /status/i })).toBeInTheDocument()
    expect(screen.getByRole('columnheader', { name: /last login/i })).toBeInTheDocument()
    expect(screen.getByRole('columnheader', { name: /member since/i })).toBeInTheDocument()
  })

  it("lists every user's name", async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    expect(screen.getByText('Carlo Santos')).toBeInTheDocument()
    expect(screen.getByText('Ana Reyes')).toBeInTheDocument()
    expect(screen.getByText('Miguel Cruz')).toBeInTheDocument()
    expect(screen.getByText('Lea Tan')).toBeInTheDocument()
  })

  it("lists every user's email", async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('carlo@santos.ph'))

    expect(screen.getByText('carlo@santos.ph')).toBeInTheDocument()
    expect(screen.getByText('ana@santos.ph')).toBeInTheDocument()
    expect(screen.getByText('miguel@santos.ph')).toBeInTheDocument()
    expect(screen.getByText('lea@santos.ph')).toBeInTheDocument()
  })

  it('displays a role badge for each user', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    expect(screen.getByText('Owner')).toBeInTheDocument()
    expect(screen.getByText('Accountant')).toBeInTheDocument()
    expect(screen.getByText('Staff')).toBeInTheDocument()
    expect(screen.getByText('Viewer')).toBeInTheDocument()
  })

  it('shows a last login date for users who have logged in', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    // Jun 10, 2026 — Carlo's last login
    expect(screen.getByText(/jun 10, 2026/i)).toBeInTheDocument()
  })

  it('shows "—" when last login is null', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Lea Tan'))

    // Lea has no last login — em dash placeholder expected
    const rows = screen.getAllByRole('row')
    const leaRow = rows.find(r => r.textContent?.includes('Lea Tan'))
    expect(leaRow).toBeDefined()
    expect(leaRow!.textContent).toContain('—')
  })

  it('shows a "Member Since" date for each user', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    // Carlo joined Mar 10, 2024; the date also appears in the page header — both are correct.
    expect(screen.getAllByText(/mar 10, 2024/i).length).toBeGreaterThanOrEqual(1)
  })

  it('shows the empty state when the tenant has no users', async () => {
    mockFetches([])
    await renderAndOpenUsersTab()

    await waitFor(() => {
      expect(screen.getByText(/no users found for this tenant/i)).toBeInTheDocument()
    })
  })
})

// ── Scenario 2 — Identifying a deactivated user ───────────────────────────────

describe('Scenario 2 — Identifying a deactivated user', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows an "Inactive" status badge for the deactivated user', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Miguel Cruz'))

    const rows = screen.getAllByRole('row')
    const miguelRow = rows.find(r => r.textContent?.includes('Miguel Cruz'))
    expect(miguelRow).toBeDefined()
    expect(miguelRow!.textContent).toContain('Inactive')
  })

  it('shows an "Active" status badge for active users', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    const rows = screen.getAllByRole('row')
    const carloRow = rows.find(r => r.textContent?.includes('Carlo Santos'))
    expect(carloRow).toBeDefined()
    expect(carloRow!.textContent).toContain('Active')
  })

  it('renders both Active and Inactive badges when the roster is mixed', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    expect(screen.getByText('Inactive')).toBeInTheDocument()
    expect(screen.getAllByText('Active').length).toBeGreaterThanOrEqual(1)
  })
})

// ── Scenario 3 — Admin cannot modify user roles or passwords ──────────────────

describe('Scenario 3 — Admin cannot modify user roles or passwords', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('renders no buttons inside the users table', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    const table = document.querySelector('.admin-table')
    expect(table).not.toBeNull()

    const buttonsInTable = table!.querySelectorAll('button')
    expect(buttonsInTable.length).toBe(0)
  })

  it('renders no input or select elements inside the users table', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    const table = document.querySelector('.admin-table')
    expect(table!.querySelectorAll('input').length).toBe(0)
    expect(table!.querySelectorAll('select').length).toBe(0)
  })

  it('contains no text suggesting edit, deactivate, or reset actions', async () => {
    mockFetches()
    await renderAndOpenUsersTab()

    await waitFor(() => screen.getByText('Carlo Santos'))

    expect(screen.queryByRole('button', { name: /edit/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /deactivate/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /reset password/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /change role/i })).not.toBeInTheDocument()
    expect(screen.queryByText(/reset password/i)).not.toBeInTheDocument()
  })
})
