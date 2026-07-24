/**
 * Feature: Portal User List
 *
 * Scenario: Viewing all portal users
 *   Given the admin navigates to /admin/portal-users
 *   When the page loads
 *   Then all TechCoeur support agents are listed with:
 *     name, email, role (Admin | Support Agent), status (Active | Suspended),
 *     last login date, and date added
 *
 * Scenario: Roles are visually distinguished
 *   Given the portal user list is displayed
 *   Then Admin role shows in navy and Support Agent in amber
 *
 * Scenario: Suspended agents are shown
 *   Given a portal user has been suspended
 *   When the list loads
 *   Then the user appears with a "Suspended" status badge
 *   And their row is visually dimmed
 *
 * Scenario: Only portal admins see the Invite and Suspend controls
 *   Given the signed-in agent has role="Support Agent" (not Admin)
 *   When they view /admin/portal-users
 *   Then the Invite Agent button and per-row action controls are hidden
 *   And the page is read-only
 */

import { render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'
import { PortalUsersPage } from '../pages/admin/PortalUsersPage'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockUseAdminAuth } = vi.hoisted(() => ({
  mockUseAdminAuth: vi.fn(),
}))

vi.mock('../contexts/AdminAuthContext', () => ({
  useAdminAuth: mockUseAdminAuth,
}))

vi.mock('../contexts/ToastContext', () => ({
  useToast: () => ({ success: vi.fn(), error: vi.fn(), info: vi.fn() }),
}))

// ── Fixtures ──────────────────────────────────────────────────────────────────

const ADMIN_ID = 'admin-user-001'
const AGENT_ID = 'agent-user-002'
const SUSPENDED_ID = 'agent-user-003'

const BASE_USERS = [
  {
    id: ADMIN_ID,
    fullName: 'Maria Santos',
    email: 'maria@techcoeur.com',
    portalRole: 'admin',
    isActive: true,
    lastLoginAt: '2026-07-02T09:00:00Z',
    createdAt: '2026-01-15T00:00:00Z',
    createdByName: null,
  },
  {
    id: AGENT_ID,
    fullName: 'Jon Reyes',
    email: 'jon@techcoeur.com',
    portalRole: 'support_agent',
    isActive: true,
    lastLoginAt: '2026-07-01T12:00:00Z',
    createdAt: '2026-02-01T00:00:00Z',
    createdByName: 'Maria Santos',
  },
  {
    id: SUSPENDED_ID,
    fullName: 'Ana Cruz',
    email: 'ana@techcoeur.com',
    portalRole: 'support_agent',
    isActive: false,
    lastLoginAt: '2026-04-01T00:00:00Z',
    createdAt: '2026-03-01T00:00:00Z',
    createdByName: 'Maria Santos',
  },
]

// ── Helpers ───────────────────────────────────────────────────────────────────

function stubAdminSession(currentUserId: string) {
  mockUseAdminAuth.mockReturnValue({
    session: { access_token: 'admin-test-token', user: { id: currentUserId } },
    isAdmin: true,
    loading: false,
    agentName: 'Test Agent',
    agentEmail: 'agent@techcoeur.com',
    signOut: vi.fn(),
  })
}

function mockPortalUsersFetch(users: unknown[] = BASE_USERS) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(async () =>
    new Response(JSON.stringify(users), { status: 200, headers: { 'Content-Type': 'application/json' } }),
  )
}

function renderPortalUsersPage() {
  return render(
    <MemoryRouter>
      <PortalUsersPage />
    </MemoryRouter>,
  )
}

// ── Scenarios ─────────────────────────────────────────────────────────────────

describe('Scenario — Viewing all portal users', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession(ADMIN_ID)
  })
  afterEach(() => vi.restoreAllMocks())

  it('lists every portal user with name, email, role, status, last login, and date added', async () => {
    mockPortalUsersFetch()
    renderPortalUsersPage()

    await waitFor(() => {
      expect(screen.getByText('Maria Santos')).toBeInTheDocument()
      expect(screen.getByText('maria@techcoeur.com')).toBeInTheDocument()
      expect(screen.getByText('Jon Reyes')).toBeInTheDocument()
      expect(screen.getByText('jon@techcoeur.com')).toBeInTheDocument()
      expect(screen.getByText('Ana Cruz')).toBeInTheDocument()
      expect(screen.getByText('ana@techcoeur.com')).toBeInTheDocument()
    })

    expect(screen.getByText('Admin')).toBeInTheDocument()
    expect(screen.getAllByText('Support Agent').length).toBe(2)
    expect(screen.getAllByText('Active').length).toBe(2)
    expect(screen.getByText('Suspended')).toBeInTheDocument()
    expect(screen.getByText('Jul 1, 2026')).toBeInTheDocument() // Jon's last login
    expect(screen.getByText('Jan 15, 2026')).toBeInTheDocument() // Maria's date added
  })

  it('shows the table column headers', async () => {
    mockPortalUsersFetch()
    renderPortalUsersPage()

    await waitFor(() => {
      expect(screen.getByText('Agent')).toBeInTheDocument()
      expect(screen.getByText('Email')).toBeInTheDocument()
      expect(screen.getByText('Role')).toBeInTheDocument()
      expect(screen.getByText('Status')).toBeInTheDocument()
      expect(screen.getByText('Last Login')).toBeInTheDocument()
      expect(screen.getByText('Added')).toBeInTheDocument()
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario — Roles are visually distinguished', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession(ADMIN_ID)
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows the Admin badge in navy and Support Agent badge in amber', async () => {
    mockPortalUsersFetch()
    renderPortalUsersPage()

    const adminBadge = await screen.findByText('Admin')
    expect(adminBadge).toHaveStyle({ color: '#1C2A4A' })

    const agentBadges = screen.getAllByText('Support Agent')
    for (const badge of agentBadges) {
      expect(badge).toHaveStyle({ color: '#D97706' })
    }
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario — Suspended agents are shown', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession(ADMIN_ID)
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows a "Suspended" status badge for the suspended user', async () => {
    mockPortalUsersFetch()
    renderPortalUsersPage()

    const badge = await screen.findByText('Suspended')
    expect(badge).toHaveClass('admin-status-badge--suspended')
  })

  it('dims the suspended user\'s row', async () => {
    mockPortalUsersFetch()
    renderPortalUsersPage()

    await waitFor(() => {
      const name = screen.getByText('Ana Cruz')
      const row = name.closest('tr') as HTMLElement
      expect(row).toHaveStyle({ opacity: 0.6 })
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario — Only portal admins see the Invite and Suspend controls', () => {
  beforeEach(() => {
    vi.clearAllMocks()
  })
  afterEach(() => vi.restoreAllMocks())

  it('hides the Invite Agent button and per-row action controls for a Support Agent', async () => {
    stubAdminSession(AGENT_ID)
    mockPortalUsersFetch()
    renderPortalUsersPage()

    await waitFor(() => {
      expect(screen.getByText('Jon Reyes')).toBeInTheDocument()
    })

    expect(screen.queryByText('+ Invite Agent')).not.toBeInTheDocument()
    expect(screen.queryByText('Actions')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /suspend/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /reinstate/i })).not.toBeInTheDocument()
  })

  it('shows the Invite Agent button and per-row action controls for an Admin', async () => {
    stubAdminSession(ADMIN_ID)
    mockPortalUsersFetch()
    renderPortalUsersPage()

    await waitFor(() => {
      expect(screen.getByText('+ Invite Agent')).toBeInTheDocument()
      expect(screen.getByText('Actions')).toBeInTheDocument()
    })

    expect(screen.getAllByRole('button', { name: /suspend/i }).length).toBeGreaterThan(0)
    expect(screen.getByRole('button', { name: /reinstate/i })).toBeInTheDocument()
  })
})
