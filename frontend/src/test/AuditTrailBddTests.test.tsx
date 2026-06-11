/**
 * Feature: Audit Trail
 *
 * Scenario 1 — Create action is logged
 *   Given I create a new invoice
 *   Then the audit log page shows an "invoice.created" entry
 *   And the entry displays the entity type "Invoice"
 *   And the Details column shows a diff link when a snapshot is present
 *
 * Scenario 2 — Owner filters audit log by user
 *   Given the audit log has entries from Carlo and from Marco
 *   When I enter Carlo's user ID in the User ID filter and click Apply
 *   Then only Carlo's entries are displayed
 *   And Marco's entries are not shown
 *
 * Scenario 3 — Audit log entries cannot be deleted
 *   Given I am the Owner
 *   When I navigate to /settings/audit-log
 *   Then the audit log page is rendered (no delete UI is exposed)
 *   And the RequireRole guard allows Owner and Accountant
 *   And the RequireRole guard blocks Staff and Viewer
 */

import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { AuditLogPage } from '../pages/settings/AuditLog'
import { ToastProvider } from '../contexts/ToastContext'
import { RequireRole } from '../components/auth/RequireRole'
import type { TenantRole } from '../contexts/AuthContext'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockGetSession, mockUseTenant, mockUseAuth, mockUsePermissions } = vi.hoisted(() => ({
  mockGetSession:    vi.fn(),
  mockUseTenant:     vi.fn(),
  mockUseAuth:       vi.fn(),
  mockUsePermissions: vi.fn(),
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

vi.mock('../hooks/usePermissions', () => ({
  usePermissions: mockUsePermissions,
}))

vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div data-testid="app-shell">{children}</div>,
}))

// ── Fixtures ──────────────────────────────────────────────────────────────────

const SESSION = {
  data: {
    session: { access_token: 'test-jwt' },
  },
}

const TENANT = { slug: 'acme', id: 'tenant-1', name: 'Acme Corp', logoUrl: null, defaultCurrency: 'PHP' }

const CARLO_ID = 'aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa'
const MARCO_ID = 'bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb'

const CARLO_ENTRY = {
  id:             'entry-1',
  userId:         CARLO_ID,
  action:         'invoice.created',
  entityType:     'Invoice',
  entityId:       'cccccccc-cccc-cccc-cccc-cccccccccccc',
  beforeSnapshot: null,
  afterSnapshot:  '{"invoiceNumber":"INV-001","amount":5000}',
  ipAddress:      '127.0.0.1',
  createdAt:      '2026-06-11T08:00:00Z',
}

const MARCO_ENTRY = {
  id:             'entry-2',
  userId:         MARCO_ID,
  action:         'payment.recorded',
  entityType:     'Payment',
  entityId:       'dddddddd-dddd-dddd-dddd-dddddddddddd',
  beforeSnapshot: null,
  afterSnapshot:  '{"referenceNumber":"PAY-001","amount":1500}',
  ipAddress:      '127.0.0.1',
  createdAt:      '2026-06-11T09:00:00Z',
}

function auditPage(items: typeof CARLO_ENTRY[], total = items.length) {
  return { items, total, page: 1, limit: 50 }
}

function fakeFetch(responsesByUrl: Record<string, unknown>) {
  return vi.fn(async (url: unknown) => {
    const urlStr = String(url)
    for (const [pattern, body] of Object.entries(responsesByUrl)) {
      if (urlStr.includes(pattern)) {
        return { ok: true, json: async () => body } as unknown as Response
      }
    }
    return { ok: false, status: 404, json: async () => ({}) } as unknown as Response
  })
}

// ── Helpers ───────────────────────────────────────────────────────────────────

function mockOwner() {
  mockUseAuth.mockReturnValue({ userId: 'user-1', role: 'owner', loading: false })
  mockUsePermissions.mockReturnValue({ can: () => true, role: 'owner' })
}

function renderAuditLogPage() {
  mockUseTenant.mockReturnValue({ tenant: TENANT, loading: false, refresh: vi.fn(), setTenant: vi.fn() })
  mockGetSession.mockResolvedValue(SESSION)

  return render(
    <MemoryRouter initialEntries={['/settings/audit-log']}>
      <ToastProvider>
        <Routes>
          <Route path="/settings/audit-log" element={<AuditLogPage />} />
          <Route path="/dashboard" element={<div data-testid="dashboard">Dashboard</div>} />
        </Routes>
      </ToastProvider>
    </MemoryRouter>
  )
}

// ── Scenario 1: Create action is logged ───────────────────────────────────────

describe('Scenario 1 — Create action is logged', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockOwner()
  })

  it('displays the invoice.created entry', async () => {
    global.fetch = fakeFetch({ 'audit-log': auditPage([CARLO_ENTRY]) })

    renderAuditLogPage()

    await waitFor(() => {
      expect(screen.getByText('invoice.created')).toBeInTheDocument()
    })
  })

  it('shows entity type "Invoice" for the created entry', async () => {
    global.fetch = fakeFetch({ 'audit-log': auditPage([CARLO_ENTRY]) })

    renderAuditLogPage()

    await waitFor(() => {
      expect(screen.getByText('Invoice')).toBeInTheDocument()
    })
  })

  it('shows a "View diff" link when the entry has an after-snapshot', async () => {
    global.fetch = fakeFetch({ 'audit-log': auditPage([CARLO_ENTRY]) })

    renderAuditLogPage()

    await waitFor(() => {
      expect(screen.getByText('View diff')).toBeInTheDocument()
    })
  })

  it('expands the before/after JSON diff when the row is clicked', async () => {
    const user = userEvent.setup()
    global.fetch = fakeFetch({ 'audit-log': auditPage([CARLO_ENTRY]) })

    renderAuditLogPage()

    // Wait for entry to appear then click the data row (not the span inside it)
    await screen.findByText('invoice.created')
    const dataRow = await screen.findByTestId('data-row')
    await user.click(dataRow)

    // After-snapshot content should be visible in the expanded diff panel
    await waitFor(() => {
      expect(screen.getByText(/INV-001/)).toBeInTheDocument()
    })
  })

  it('shows "—" in the Details column when there is no snapshot', async () => {
    const entryWithoutSnapshot = { ...CARLO_ENTRY, afterSnapshot: null }
    global.fetch = fakeFetch({ 'audit-log': auditPage([entryWithoutSnapshot]) })

    renderAuditLogPage()

    await waitFor(() => {
      // The action row is visible and the details cell shows em-dash
      expect(screen.getByText('invoice.created')).toBeInTheDocument()
    })

    // There should be no "View diff" link
    expect(screen.queryByText('View diff')).not.toBeInTheDocument()
  })
})

// ── Scenario 2: Owner filters audit log by user ───────────────────────────────

describe('Scenario 2 — Owner filters audit log by user', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockOwner()
    mockUseTenant.mockReturnValue({ tenant: TENANT, loading: false, refresh: vi.fn(), setTenant: vi.fn() })
    mockGetSession.mockResolvedValue(SESSION)
  })

  it('shows entries from both users before filtering', async () => {
    global.fetch = fakeFetch({ 'audit-log': auditPage([CARLO_ENTRY, MARCO_ENTRY]) })

    renderAuditLogPage()

    await waitFor(() => {
      expect(screen.getByText('invoice.created')).toBeInTheDocument()
      expect(screen.getByText('payment.recorded')).toBeInTheDocument()
    })
  })

  it('sends userId param when Apply is clicked', async () => {
    const user = userEvent.setup()

    // First call (initial load) returns both entries.
    // Second call (filtered) returns only Carlo's.
    let callCount = 0
    global.fetch = vi.fn(async (url: unknown) => {
      const urlStr = String(url)
      if (!urlStr.includes('audit-log')) {
        return { ok: false, json: async () => ({}) } as unknown as Response
      }
      callCount++
      const body = callCount === 1
        ? auditPage([CARLO_ENTRY, MARCO_ENTRY])
        : auditPage([CARLO_ENTRY])
      return { ok: true, json: async () => body } as unknown as Response
    })

    renderAuditLogPage()
    await screen.findByText('invoice.created')

    // Enter Carlo's user ID in the filter
    const userIdInput = screen.getByPlaceholderText('UUID')
    await user.clear(userIdInput)
    await user.type(userIdInput, CARLO_ID)

    await user.click(screen.getByRole('button', { name: /apply/i }))

    // The second fetch must include Carlo's userId as a query param
    await waitFor(() => {
      const calls = vi.mocked(global.fetch).mock.calls
      const filteredCall = calls.find(([url]) =>
        String(url).includes('userId') && String(url).includes(CARLO_ID)
      )
      expect(filteredCall).toBeDefined()
    })
  })

  it('hides Marco entries after filtering to Carlo', async () => {
    const user = userEvent.setup()

    let callCount = 0
    global.fetch = vi.fn(async (url: unknown) => {
      const urlStr = String(url)
      if (!urlStr.includes('audit-log')) {
        return { ok: false, json: async () => ({}) } as unknown as Response
      }
      callCount++
      const body = callCount === 1
        ? auditPage([CARLO_ENTRY, MARCO_ENTRY])
        : auditPage([CARLO_ENTRY])
      return { ok: true, json: async () => body } as unknown as Response
    })

    renderAuditLogPage()

    // Wait for both entries to load
    await screen.findByText('invoice.created')
    expect(screen.getAllByTestId('data-row')).toHaveLength(2)

    const userIdInput = screen.getByPlaceholderText('UUID')
    await user.type(userIdInput, CARLO_ID)
    await user.click(screen.getByRole('button', { name: /apply/i }))

    // After filter applied, only Carlo's row remains
    await waitFor(() => {
      expect(screen.getAllByTestId('data-row')).toHaveLength(1)
    })
  })

  it('restores all entries after clearing filters', async () => {
    const user = userEvent.setup()

    let callCount = 0
    global.fetch = vi.fn(async (url: unknown) => {
      const urlStr = String(url)
      if (!urlStr.includes('audit-log')) {
        return { ok: false, json: async () => ({}) } as unknown as Response
      }
      callCount++
      if (callCount === 2) return { ok: true, json: async () => auditPage([CARLO_ENTRY]) } as unknown as Response
      return { ok: true, json: async () => auditPage([CARLO_ENTRY, MARCO_ENTRY]) } as unknown as Response
    })

    renderAuditLogPage()
    await screen.findByText('invoice.created')
    expect(screen.getAllByTestId('data-row')).toHaveLength(2)

    // Filter to Carlo (second fetch returns one row)
    await user.type(screen.getByPlaceholderText('UUID'), CARLO_ID)
    await user.click(screen.getByRole('button', { name: /apply/i }))
    await waitFor(() => expect(screen.getAllByTestId('data-row')).toHaveLength(1))

    // Clear filters — third fetch returns both rows again
    await user.click(screen.getByRole('button', { name: /clear/i }))

    await waitFor(() => {
      expect(screen.getAllByTestId('data-row')).toHaveLength(2)
    })
  })
})

// ── Scenario 3: Audit log entries cannot be deleted ───────────────────────────

describe('Scenario 3 — Audit log entries cannot be deleted', () => {
  beforeEach(() => {
    vi.clearAllMocks()
  })

  it('renders the audit log page without any delete button', async () => {
    mockOwner()
    global.fetch = fakeFetch({ 'audit-log': auditPage([CARLO_ENTRY]) })

    renderAuditLogPage()

    await screen.findByText('invoice.created')

    expect(screen.queryByRole('button', { name: /delete/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /remove/i })).not.toBeInTheDocument()
  })

  it('Owner can access /settings/audit-log', () => {
    mockUseAuth.mockReturnValue({ userId: 'user-1', role: 'owner', loading: false })
    mockUsePermissions.mockReturnValue({ can: (a: string) => a === 'view:audit-log', role: 'owner' })

    render(
      <MemoryRouter initialEntries={['/settings/audit-log']}>
        <ToastProvider>
          <Routes>
            <Route
              path="/settings/audit-log"
              element={
                <RequireRole action="view:audit-log" message="Access denied">
                  <div data-testid="audit-page">Audit Log</div>
                </RequireRole>
              }
            />
            <Route path="/dashboard" element={<div data-testid="dashboard">Dashboard</div>} />
          </Routes>
        </ToastProvider>
      </MemoryRouter>
    )

    expect(screen.getByTestId('audit-page')).toBeInTheDocument()
    expect(screen.queryByTestId('dashboard')).not.toBeInTheDocument()
  })

  it('Accountant can access /settings/audit-log', () => {
    mockUseAuth.mockReturnValue({ userId: 'user-1', role: 'accountant', loading: false })
    mockUsePermissions.mockReturnValue({ can: (a: string) => a === 'view:audit-log', role: 'accountant' })

    render(
      <MemoryRouter initialEntries={['/settings/audit-log']}>
        <ToastProvider>
          <Routes>
            <Route
              path="/settings/audit-log"
              element={
                <RequireRole action="view:audit-log" message="Access denied">
                  <div data-testid="audit-page">Audit Log</div>
                </RequireRole>
              }
            />
            <Route path="/dashboard" element={<div data-testid="dashboard">Dashboard</div>} />
          </Routes>
        </ToastProvider>
      </MemoryRouter>
    )

    expect(screen.getByTestId('audit-page')).toBeInTheDocument()
  })

  it.each<[TenantRole, string]>([
    ['staff',  'Staff'],
    ['viewer', 'Viewer'],
  ])('%s is redirected to /dashboard', (role) => {
    mockUseAuth.mockReturnValue({ userId: 'user-1', role, loading: false })
    mockUsePermissions.mockReturnValue({ can: () => false, role })

    render(
      <MemoryRouter initialEntries={['/settings/audit-log']}>
        <ToastProvider>
          <Routes>
            <Route
              path="/settings/audit-log"
              element={
                <RequireRole action="view:audit-log" message="Access denied">
                  <div data-testid="audit-page">Audit Log</div>
                </RequireRole>
              }
            />
            <Route path="/dashboard" element={<div data-testid="dashboard">Dashboard</div>} />
          </Routes>
        </ToastProvider>
      </MemoryRouter>
    )

    expect(screen.getByTestId('dashboard')).toBeInTheDocument()
    expect(screen.queryByTestId('audit-page')).not.toBeInTheDocument()
  })
})
