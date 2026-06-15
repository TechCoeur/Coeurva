/* eslint-disable @typescript-eslint/no-explicit-any */
/**
 * Feature: Team Member Removal
 *
 * Scenario 1 — Owner removes a team member
 *   Given team member "Jane Doe" has role "Staff"
 *   When I click "Remove" and confirm
 *   Then Jane is removed from the member list (optimistic UI)
 *   And DELETE /api/team/members/{userId} is called
 *   And a success toast "Jane Doe has been removed." is shown
 *
 * Scenario 2 — Owner cannot remove themselves as the sole Owner
 *   Given I am the only Owner
 *   When I attempt to remove myself
 *   Then the Remove button is disabled
 *   And the tooltip reads "You cannot remove yourself as the only Owner"
 *
 * Scenario 3 — Removal failure restores the member row
 *   Given team member "Bob Smith" has role "Staff"
 *   When I click "Remove", confirm, and the API returns 500
 *   Then Bob reappears in the list
 *   And an error toast is shown
 */

import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { TeamSettingsPage } from '../pages/settings/Team'
import { ToastProvider } from '../contexts/ToastContext'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockGetSession, mockUseTenant, mockUseAuth } = vi.hoisted(() => ({
  mockGetSession: vi.fn(),
  mockUseTenant:  vi.fn(),
  mockUseAuth:    vi.fn(),
}))

vi.mock('../lib/supabase', () => ({
  supabase: { auth: { getSession: mockGetSession } },
}))

vi.mock('../hooks/useTenant', () => ({
  useTenant: mockUseTenant,
}))

vi.mock('../contexts/AuthContext', () => ({
  useAuth: mockUseAuth,
}))

vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div>,
}))

// ── Fixtures ──────────────────────────────────────────────────────────────────

const SESSION = {
  data: {
    session: {
      access_token: 'test-jwt',
      user: { id: 'owner-uuid', email: 'owner@example.com' },
    },
  },
}

const TENANT = { id: 'tenant-1', slug: 'acme', name: 'Acme' }

const OWNER_MEMBER = {
  userId:   'owner-uuid',
  email:    'owner@example.com',
  fullName: 'Alice Owner',
  avatarUrl: null,
  role:     'owner',
  joinedAt: '2025-01-01T00:00:00Z',
}

const JANE = {
  userId:   'jane-uuid',
  email:    'jane@example.com',
  fullName: 'Jane Doe',
  avatarUrl: null,
  role:     'staff',
  joinedAt: '2025-02-01T00:00:00Z',
}

const BOB = {
  userId:   'bob-uuid',
  email:    'bob@example.com',
  fullName: 'Bob Smith',
  avatarUrl: null,
  role:     'staff',
  joinedAt: '2025-03-01T00:00:00Z',
}

// ── Helpers ───────────────────────────────────────────────────────────────────

function setupDefaults(members = [OWNER_MEMBER, JANE]) {
  mockGetSession.mockResolvedValue(SESSION)
  mockUseTenant.mockReturnValue({ tenant: TENANT })
  mockUseAuth.mockReturnValue({
    userId: 'owner-uuid',
    email:  'owner@example.com',
    role:   'owner',
    tenantId: 'tenant-1',
    loading: false,
    refresh: vi.fn(),
  })

  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url.includes('/api/team/members') && !url.includes('/api/team/members/')) {
      return Promise.resolve({
        ok: true,
        json: () => Promise.resolve(members),
      })
    }
    if (url.includes('/api/team/invitations')) {
      return Promise.resolve({ ok: true, json: () => Promise.resolve([]) })
    }
    return Promise.resolve({ ok: true, json: () => Promise.resolve([]) })
  }))
}

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/settings/team']}>
      <ToastProvider>
        <Routes>
          <Route path="/settings/team" element={<TeamSettingsPage />} />
        </Routes>
      </ToastProvider>
    </MemoryRouter>
  )
}

// ── Scenario 1: Owner removes a team member ───────────────────────────────────

describe('Scenario 1 — Owner removes a team member', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults()
  })

  it('calls DELETE /api/team/members/{userId} when confirmed', async () => {
    const user = userEvent.setup()

    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/api/team/members/jane-uuid')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(null) }) as any
      }
      if (u.includes('/api/team/members') && !u.includes('jane-uuid')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve([OWNER_MEMBER, JANE]) }) as any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve([]) }) as any
    })

    renderPage()

    // Wait for member list to render
    expect(await screen.findByText('Jane Doe')).toBeInTheDocument()

    // Click Remove on Jane's row (first non-disabled Remove button)
    const removeBtns = screen.getAllByRole('button', { name: /^remove$/i })
    await user.click(removeBtns.find(b => !b.disabled)!)

    // Confirmation modal — "Jane Doe" is inside <strong> so match surrounding text separately
    expect(await screen.findByText('Remove member')).toBeInTheDocument()
    expect(screen.getByText(/They will lose access immediately/)).toBeInTheDocument()

    // Confirm — use the danger button (last Remove button in DOM)
    const confirmBtn = screen.getAllByRole('button', { name: /^Remove$/ }).at(-1)!
    await user.click(confirmBtn)

    await waitFor(() => {
      expect(fetch).toHaveBeenCalledWith(
        expect.stringContaining('/api/team/members/jane-uuid'),
        expect.objectContaining({ method: 'DELETE' })
      )
    })
  })

  it('removes the row optimistically before the API responds', async () => {
    const user = userEvent.setup()

    let resolveDelete!: (v: unknown) => void
    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/api/team/members/jane-uuid')) {
        return new Promise(res => { resolveDelete = res }) as any
      }
      if (u.includes('/api/team/members')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve([OWNER_MEMBER, JANE]) }) as any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve([]) }) as any
    })

    renderPage()
    expect(await screen.findByText('Jane Doe')).toBeInTheDocument()

    const removeBtns = screen.getAllByRole('button', { name: /^remove$/i })
    await user.click(removeBtns.find(b => !b.disabled)!)

    await screen.findByText('Remove member')
    await user.click(screen.getAllByRole('button', { name: /^Remove$/ }).at(-1)!)

    // Row gone before API settles
    await waitFor(() => expect(screen.queryByText('Jane Doe')).not.toBeInTheDocument())

    // Let API resolve
    resolveDelete({ ok: true, json: () => Promise.resolve(null) })
  })

  it('shows a success toast after removal', async () => {
    const user = userEvent.setup()

    let memberCallCount = 0
    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/api/team/members/jane-uuid')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(null) }) as any
      }
      if (u.includes('/api/team/members')) {
        memberCallCount++
        const list = memberCallCount === 1 ? [OWNER_MEMBER, JANE] : [OWNER_MEMBER]
        return Promise.resolve({ ok: true, json: () => Promise.resolve(list) }) as any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve([]) }) as any
    })

    renderPage()
    expect(await screen.findByText('Jane Doe')).toBeInTheDocument()

    const removeBtns = screen.getAllByRole('button', { name: /^remove$/i })
    await user.click(removeBtns.find(b => !b.disabled)!)
    await screen.findByText('Remove member')
    await user.click(screen.getAllByRole('button', { name: /^Remove$/ }).at(-1)!)

    expect(await screen.findByText('Jane Doe has been removed.')).toBeInTheDocument()
  })
})

// ── Scenario 2: Owner cannot remove themselves as sole Owner ──────────────────

describe('Scenario 2 — Owner cannot remove themselves as the sole Owner', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    // Only one owner in the list (no other members)
    setupDefaults([OWNER_MEMBER])
  })

  it('renders the Remove button as disabled for the sole Owner', async () => {
    renderPage()

    // Wait for member list
    expect(await screen.findByText('Alice Owner')).toBeInTheDocument()

    const removeBtn = screen.getByRole('button', { name: /^remove$/i })
    expect(removeBtn).toBeDisabled()
  })

  it('does not open a confirmation modal when the disabled button is activated', async () => {
    const user = userEvent.setup()
    renderPage()

    expect(await screen.findByText('Alice Owner')).toBeInTheDocument()

    const removeBtn = screen.getByRole('button', { name: /^remove$/i })
    // Attempt click (disabled buttons don't fire click events, but guard anyway)
    await user.click(removeBtn).catch(() => {})

    expect(screen.queryByText(/They will lose access immediately/)).not.toBeInTheDocument()
  })
})

// ── Scenario 3: Removal failure restores the member row ───────────────────────

describe('Scenario 3 — Removal failure restores the member row', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults([OWNER_MEMBER, BOB])
  })

  it('restores the member row and shows an error toast on API failure', async () => {
    const user = userEvent.setup()

    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/api/team/members/bob-uuid')) {
        return Promise.resolve({
          ok: false,
          json: () => Promise.resolve({ error: 'Internal server error.' }),
        }) as any
      }
      if (u.includes('/api/team/members')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve([OWNER_MEMBER, BOB]) }) as any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve([]) }) as any
    })

    renderPage()
    expect(await screen.findByText('Bob Smith')).toBeInTheDocument()

    const removeBtns = screen.getAllByRole('button', { name: /^remove$/i })
    await user.click(removeBtns.find(b => !b.disabled)!)
    await screen.findByText('Remove member')
    await user.click(screen.getAllByRole('button', { name: /^Remove$/ }).at(-1)!)

    // Row is restored after failure
    expect(await screen.findByText('Bob Smith')).toBeInTheDocument()

    // Error toast
    expect(await screen.findByText('Internal server error.')).toBeInTheDocument()
  })
})
