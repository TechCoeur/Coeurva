/**
 * Feature: Invite Portal User
 *
 * Scenario: Sending a valid invite
 *   Given an admin fills in Full Name, Email, and Role
 *   When they click "Send Invite"
 *   Then the invite is submitted, a success toast is shown, the modal closes,
 *     and the portal user list refreshes
 *
 * Scenario: Send Invite is disabled until the form is valid
 *   Given the Full Name or Email field is empty
 *   Then the "Send Invite" button is disabled
 *
 * Scenario: Selecting the Admin role shows a warning
 *   Given the admin selects "Admin" in the Role field
 *   Then a warning about admin privileges is shown
 *
 * Scenario: Inviting a duplicate email
 *   Given the email already has portal access
 *   When the admin submits the invite
 *   Then an inline error "This email already has portal access" is shown
 *   And the modal stays open
 *
 * Scenario: Pending agents show a "Pending" badge with a Resend Invite action
 *   Given a portal user has been invited but has not yet signed in
 *   When the list loads
 *   Then the user shows a "Pending" status badge
 *   And an admin can click "Resend Invite" to resend the invite email
 */

import { fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'
import { InvitePortalUserModal } from '../components/admin/InvitePortalUserModal'
import { PortalUsersPage } from '../pages/admin/PortalUsersPage'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockUseAdminAuth, mockShowToast } = vi.hoisted(() => ({
  mockUseAdminAuth: vi.fn(),
  mockShowToast: vi.fn(),
}))

vi.mock('../contexts/AdminAuthContext', () => ({
  useAdminAuth: mockUseAdminAuth,
}))

vi.mock('../contexts/ToastContext', () => ({
  useToast: () => ({
    success: (m: string) => mockShowToast('success', m),
    error: (m: string) => mockShowToast('error', m),
    info: (m: string) => mockShowToast('info', m),
  }),
}))

// ── Fixtures ──────────────────────────────────────────────────────────────────

const ADMIN_ID = 'admin-user-001'
const PENDING_ID = 'agent-user-004'

function stubAdminSession(currentUserId = ADMIN_ID) {
  mockUseAdminAuth.mockReturnValue({
    session: { access_token: 'admin-test-token', user: { id: currentUserId } },
    isAdmin: true,
    loading: false,
    agentName: 'Test Agent',
    agentEmail: 'agent@techcoeur.com',
    signOut: vi.fn(),
  })
}

beforeEach(() => {
  vi.clearAllMocks()
  stubAdminSession()
})
afterEach(() => vi.restoreAllMocks())

// ── Scenarios: modal ─────────────────────────────────────────────────────────

describe('Scenario — Sending a valid invite', () => {
  it('submits the invite, shows a success toast, and closes the modal', async () => {
    const onSuccess = vi.fn()
    const onClose = vi.fn()
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      new Response(JSON.stringify({ id: 'new-id' }), { status: 201 }),
    )

    render(<InvitePortalUserModal onClose={onClose} onSuccess={onSuccess} />)

    fireEvent.change(screen.getByLabelText(/full name/i), { target: { value: 'New Agent' } })
    fireEvent.change(screen.getByLabelText(/email address/i), { target: { value: 'new@techcoeur.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send invite/i }))

    await waitFor(() => {
      expect(mockShowToast).toHaveBeenCalledWith('success', 'Invite sent to new@techcoeur.com')
      expect(onSuccess).toHaveBeenCalled()
      expect(onClose).toHaveBeenCalled()
    })
  })
})

describe('Scenario — Send Invite is disabled until the form is valid', () => {
  it('disables the Send Invite button when required fields are empty', () => {
    render(<InvitePortalUserModal onClose={vi.fn()} onSuccess={vi.fn()} />)
    expect(screen.getByRole('button', { name: /send invite/i })).toBeDisabled()
  })

  it('enables the Send Invite button once Full Name and Email are filled', () => {
    render(<InvitePortalUserModal onClose={vi.fn()} onSuccess={vi.fn()} />)

    fireEvent.change(screen.getByLabelText(/full name/i), { target: { value: 'New Agent' } })
    fireEvent.change(screen.getByLabelText(/email address/i), { target: { value: 'new@techcoeur.com' } })

    expect(screen.getByRole('button', { name: /send invite/i })).toBeEnabled()
  })
})

describe('Scenario — Selecting the Admin role shows a warning', () => {
  it('shows an admin privileges warning when Role is set to Admin', () => {
    render(<InvitePortalUserModal onClose={vi.fn()} onSuccess={vi.fn()} />)

    expect(screen.queryByText(/grants ability to invite and suspend/i)).not.toBeInTheDocument()

    fireEvent.change(screen.getByLabelText(/role/i), { target: { value: 'admin' } })

    expect(screen.getByText(/grants ability to invite and suspend/i)).toBeInTheDocument()
  })
})

describe('Scenario — Inviting a duplicate email', () => {
  it('shows an inline error and keeps the modal open on a 409 response', async () => {
    const onClose = vi.fn()
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      new Response(JSON.stringify({ error: 'This email already has portal access.' }), { status: 409 }),
    )

    render(<InvitePortalUserModal onClose={onClose} onSuccess={vi.fn()} />)

    fireEvent.change(screen.getByLabelText(/full name/i), { target: { value: 'Existing Agent' } })
    fireEvent.change(screen.getByLabelText(/email address/i), { target: { value: 'existing@techcoeur.com' } })
    fireEvent.click(screen.getByRole('button', { name: /send invite/i }))

    await waitFor(() => {
      expect(screen.getByText(/this email already has portal access/i)).toBeInTheDocument()
    })
    expect(onClose).not.toHaveBeenCalled()
  })
})

// ── Scenario: list page ──────────────────────────────────────────────────────

describe('Scenario — Pending agents show a "Pending" badge with a Resend Invite action', () => {
  const PENDING_USERS = [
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
      id: PENDING_ID,
      fullName: 'New Agent',
      email: 'newagent@techcoeur.com',
      portalRole: 'support_agent',
      isActive: false,
      lastLoginAt: null,
      createdAt: '2026-07-01T00:00:00Z',
      createdByName: 'Maria Santos',
    },
  ]

  it('shows a "Pending" badge and a "Resend Invite" button for an unaccepted invite', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      new Response(JSON.stringify(PENDING_USERS), { status: 200 }),
    )

    render(
      <MemoryRouter>
        <PortalUsersPage />
      </MemoryRouter>,
    )

    await waitFor(() => {
      expect(screen.getByText('New Agent')).toBeInTheDocument()
    })

    expect(screen.getByText('Pending')).toBeInTheDocument()
    const pendingRow = screen.getByText('New Agent').closest('tr')!
    expect(within(pendingRow).getByRole('button', { name: /resend invite/i })).toBeInTheDocument()
    expect(within(pendingRow).queryByRole('button', { name: /^suspend$/i })).not.toBeInTheDocument()
  })

  it('resends the invite and shows a success toast when clicked', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const url = typeof input === 'string' ? input : input.toString()
      if (url.includes('resend-invite')) {
        return new Response(null, { status: 204 })
      }
      return new Response(JSON.stringify(PENDING_USERS), { status: 200 })
    })

    render(
      <MemoryRouter>
        <PortalUsersPage />
      </MemoryRouter>,
    )

    await waitFor(() => expect(screen.getByText('New Agent')).toBeInTheDocument())

    fireEvent.click(screen.getByRole('button', { name: /resend invite/i }))

    await waitFor(() => {
      expect(mockShowToast).toHaveBeenCalledWith('success', 'Invite resent to newagent@techcoeur.com')
    })
    expect(fetchMock).toHaveBeenCalledWith(
      expect.stringContaining(`/api/admin/portal-users/${PENDING_ID}/resend-invite`),
      expect.objectContaining({ method: 'POST' }),
    )
  })
})
