/**
 * Feature: Role-Based Access Control
 *
 * Scenario 1 — Staff cannot access financial reports
 *   Given I am logged in with the "Staff" role
 *   When I navigate to /reports
 *   Then I am redirected to /dashboard
 *   And a toast "You don't have permission to access Reports" is displayed
 *
 * Scenario 2 — Viewer cannot create an invoice
 *   Given I am logged in as Viewer
 *   When I navigate to /invoices
 *   Then the "New Invoice" button is not rendered
 *
 * Scenario 3 — Accountant cannot access billing
 *   Given I am logged in as Accountant
 *   When I navigate to /settings/billing
 *   Then I am redirected to /dashboard
 *   And a toast "You don't have permission to access Billing" is displayed
 *
 * Scenario 4 — Owner has full access
 *   Given I am logged in as Owner
 *   Then I can navigate to /reports, /team, and /settings/billing without redirect
 *   And the "New Invoice" button is rendered on /invoices
 */

import { render, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import type { TenantRole } from '../contexts/AuthContext'
import { RequireRole } from '../components/auth/RequireRole'
import { InvoicesPage } from '../pages/InvoicesPage'
import { ToastProvider } from '../contexts/ToastContext'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockUseAuth } = vi.hoisted(() => ({
  mockUseAuth: vi.fn(),
}))

vi.mock('../contexts/AuthContext', () => ({
  useAuth: mockUseAuth,
}))

vi.mock('../hooks/usePermissions', async (importOriginal) => {
  // Re-implement usePermissions against the mocked useAuth so logic stays real
  const { useAuth } = await import('../contexts/AuthContext')

  type Action =
    | 'create:invoice'
    | 'view:reports'
    | 'manage:team'
    | 'manage:billing'
    | 'record:payment'
    | 'create:expense'

  const rolePermissions: Record<TenantRole, Action[]> = {
    owner:      ['create:invoice', 'view:reports', 'manage:team', 'manage:billing', 'record:payment', 'create:expense'],
    accountant: ['create:invoice', 'view:reports', 'record:payment', 'create:expense'],
    staff:      ['create:invoice', 'record:payment', 'create:expense'],
    viewer:     ['view:reports'],
  }

  return {
    usePermissions: () => {
      const { role } = useAuth()
      return {
        role,
        can: (action: Action) => role !== null && rolePermissions[role as TenantRole]?.includes(action),
      }
    },
  }
})

vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div data-testid="app-shell">{children}</div>,
}))

// ── Helpers ───────────────────────────────────────────────────────────────────

function mockRole(role: TenantRole | null) {
  mockUseAuth.mockReturnValue({
    userId: 'user-1',
    email: 'user@example.com',
    tenantId: 'tenant-1',
    role,
    loading: false,
    refresh: vi.fn(),
  })
}

/** Renders a guarded route and a /dashboard landing so we can detect redirects. */
function renderGuardedRoute(
  path: string,
  element: React.ReactElement,
  initialEntry = path
) {
  return render(
    <MemoryRouter initialEntries={[initialEntry]}>
      <ToastProvider>
        <Routes>
          <Route path={path} element={element} />
          <Route path="/dashboard" element={<div data-testid="dashboard">Dashboard</div>} />
          <Route path="/invoices" element={<InvoicesPage />} />
        </Routes>
      </ToastProvider>
    </MemoryRouter>
  )
}

// ── Scenario 1: Staff cannot access /reports ──────────────────────────────────

describe('Scenario 1 — Staff cannot access financial reports', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockRole('staff')
  })

  it('redirects to /dashboard', () => {
    renderGuardedRoute(
      '/reports',
      <RequireRole action="view:reports" message="You don't have permission to access Reports">
        <div data-testid="reports-page">Reports</div>
      </RequireRole>
    )

    expect(screen.getByTestId('dashboard')).toBeInTheDocument()
    expect(screen.queryByTestId('reports-page')).not.toBeInTheDocument()
  })

  it('displays the permission-denied toast', async () => {
    renderGuardedRoute(
      '/reports',
      <RequireRole action="view:reports" message="You don't have permission to access Reports">
        <div data-testid="reports-page">Reports</div>
      </RequireRole>
    )

    expect(
      await screen.findByText("You don't have permission to access Reports")
    ).toBeInTheDocument()
  })
})

// ── Scenario 2: Viewer cannot create an invoice ───────────────────────────────

describe('Scenario 2 — Viewer cannot create an invoice', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockRole('viewer')
  })

  it('does not render the New Invoice button', () => {
    render(
      <MemoryRouter initialEntries={['/invoices']}>
        <ToastProvider>
          <Routes>
            <Route path="/invoices" element={<InvoicesPage />} />
          </Routes>
        </ToastProvider>
      </MemoryRouter>
    )

    expect(screen.queryByRole('button', { name: /new invoice/i })).not.toBeInTheDocument()
  })
})

// ── Scenario 3: Accountant cannot access billing ──────────────────────────────

describe('Scenario 3 — Accountant cannot access billing', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockRole('accountant')
  })

  it('redirects to /dashboard', () => {
    renderGuardedRoute(
      '/settings/billing',
      <RequireRole action="manage:billing" message="You don't have permission to access Billing">
        <div data-testid="billing-page">Billing</div>
      </RequireRole>
    )

    expect(screen.getByTestId('dashboard')).toBeInTheDocument()
    expect(screen.queryByTestId('billing-page')).not.toBeInTheDocument()
  })

  it('displays the permission-denied toast', async () => {
    renderGuardedRoute(
      '/settings/billing',
      <RequireRole action="manage:billing" message="You don't have permission to access Billing">
        <div data-testid="billing-page">Billing</div>
      </RequireRole>
    )

    expect(
      await screen.findByText("You don't have permission to access Billing")
    ).toBeInTheDocument()
  })
})

// ── Scenario 4: Owner has full access ─────────────────────────────────────────

describe('Scenario 4 — Owner has full access', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockRole('owner')
  })

  it('can access /reports without redirect', () => {
    renderGuardedRoute(
      '/reports',
      <RequireRole action="view:reports" message="You don't have permission to access Reports">
        <div data-testid="reports-page">Reports</div>
      </RequireRole>
    )

    expect(screen.getByTestId('reports-page')).toBeInTheDocument()
    expect(screen.queryByTestId('dashboard')).not.toBeInTheDocument()
  })

  it('can access /team without redirect', () => {
    renderGuardedRoute(
      '/team',
      <RequireRole action="manage:team" message="You don't have permission to manage the team">
        <div data-testid="team-page">Team</div>
      </RequireRole>
    )

    expect(screen.getByTestId('team-page')).toBeInTheDocument()
    expect(screen.queryByTestId('dashboard')).not.toBeInTheDocument()
  })

  it('can access /settings/billing without redirect', () => {
    renderGuardedRoute(
      '/settings/billing',
      <RequireRole action="manage:billing" message="You don't have permission to access Billing">
        <div data-testid="billing-page">Billing</div>
      </RequireRole>
    )

    expect(screen.getByTestId('billing-page')).toBeInTheDocument()
    expect(screen.queryByTestId('dashboard')).not.toBeInTheDocument()
  })

  it('renders the New Invoice button on /invoices', () => {
    render(
      <MemoryRouter initialEntries={['/invoices']}>
        <ToastProvider>
          <Routes>
            <Route path="/invoices" element={<InvoicesPage />} />
          </Routes>
        </ToastProvider>
      </MemoryRouter>
    )

    expect(screen.getByRole('button', { name: /new invoice/i })).toBeInTheDocument()
  })
})
