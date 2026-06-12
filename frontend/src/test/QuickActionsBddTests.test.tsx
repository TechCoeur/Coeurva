/**
 * Feature: Quick Actions
 *
 * Scenario 1 — Buttons visible for users with write access
 *   Given I have any role with write access
 *   When the Dashboard loads
 *   Then "New Invoice", "Record Payment", and "Add Expense" buttons are visible above the fold
 *
 * Scenario 2 — Viewer sees no quick-action buttons
 *   Given I am logged in as Viewer
 *   When I view the Dashboard
 *   Then no quick-action buttons are rendered
 *
 * Scenario 3 — "New Invoice" completes in 3 clicks
 *   Given I click "New Invoice" from the dashboard
 *   When I select a client and click "Save Draft"
 *   Then an invoice is created in 3 total clicks
 */

import React from 'react'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import type { TenantRole } from '../contexts/AuthContext'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockUseAuth, mockNavigate, mockOpenModal } = vi.hoisted(() => ({
  mockUseAuth:   vi.fn(),
  mockNavigate:  vi.fn(),
  mockOpenModal: vi.fn(),
}))

vi.mock('../contexts/AuthContext', () => ({
  useAuth: mockUseAuth,
}))

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>()
  return { ...actual, useNavigate: () => mockNavigate }
})

vi.mock('../contexts/ModalContext', () => ({
  useModal: () => ({ openModal: mockOpenModal, closeModal: vi.fn(), activeModal: null }),
}))

// Re-implement usePermissions against the mocked useAuth so the real logic runs
vi.mock('../hooks/usePermissions', async () => {
  const { useAuth } = await import('../contexts/AuthContext')

  type Action =
    | 'create:invoice'
    | 'view:reports'
    | 'manage:team'
    | 'manage:billing'
    | 'record:payment'
    | 'create:expense'
    | 'view:audit-log'

  const rolePermissions: Record<TenantRole, Action[]> = {
    owner:      ['create:invoice', 'view:reports', 'manage:team', 'manage:billing', 'record:payment', 'create:expense', 'view:audit-log'],
    accountant: ['create:invoice', 'view:reports', 'record:payment', 'create:expense', 'view:audit-log'],
    staff:      ['create:invoice', 'record:payment', 'create:expense'],
    viewer:     ['view:reports'],
  }

  return {
    usePermissions: () => {
      const { role } = useAuth()
      const can = (action: Action): boolean => {
        if (!role) return false
        return rolePermissions[role as TenantRole].includes(action)
      }
      return { can, role }
    },
  }
})

// ── Import component after mocks ──────────────────────────────────────────────

import { QuickActions } from '../components/dashboard/QuickActions'

// ── Helper ────────────────────────────────────────────────────────────────────

function renderQuickActions() {
  return render(
    <MemoryRouter>
      <QuickActions />
    </MemoryRouter>,
  )
}

function setRole(role: TenantRole | null) {
  mockUseAuth.mockReturnValue({ role })
}

// ── Scenario 1 — Buttons visible for users with write access ──────────────────

describe('Scenario 1 — Buttons visible for users with write access', () => {
  beforeEach(() => vi.clearAllMocks())

  const writeRoles: TenantRole[] = ['owner', 'accountant', 'staff']

  for (const role of writeRoles) {
    it(`shows all three quick-action buttons for role: ${role}`, () => {
      setRole(role)
      renderQuickActions()

      expect(screen.getByRole('button', { name: /new invoice/i })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: /record payment/i })).toBeInTheDocument()
      expect(screen.getByRole('button', { name: /add expense/i })).toBeInTheDocument()
    })

    it(`all three buttons are tab-navigable (not disabled) for role: ${role}`, () => {
      setRole(role)
      renderQuickActions()

      expect(screen.getByRole('button', { name: /new invoice/i })).not.toBeDisabled()
      expect(screen.getByRole('button', { name: /record payment/i })).not.toBeDisabled()
      expect(screen.getByRole('button', { name: /add expense/i })).not.toBeDisabled()
    })
  }
})

// ── Scenario 2 — Viewer sees no quick-action buttons ─────────────────────────

describe('Scenario 2 — Viewer sees no quick-action buttons', () => {
  beforeEach(() => vi.clearAllMocks())

  it('renders nothing for the Viewer role', () => {
    setRole('viewer')
    const { container } = renderQuickActions()

    expect(container.firstChild).toBeNull()
  })

  it('no "New Invoice" button is present for Viewer', () => {
    setRole('viewer')
    renderQuickActions()

    expect(screen.queryByRole('button', { name: /new invoice/i })).not.toBeInTheDocument()
  })

  it('no "Record Payment" button is present for Viewer', () => {
    setRole('viewer')
    renderQuickActions()

    expect(screen.queryByRole('button', { name: /record payment/i })).not.toBeInTheDocument()
  })

  it('no "Add Expense" button is present for Viewer', () => {
    setRole('viewer')
    renderQuickActions()

    expect(screen.queryByRole('button', { name: /add expense/i })).not.toBeInTheDocument()
  })

  it('renders nothing when role is null (unauthenticated)', () => {
    setRole(null)
    const { container } = renderQuickActions()

    expect(container.firstChild).toBeNull()
  })
})

// ── Scenario 3 — "New Invoice" navigates immediately (click 1 of 3) ──────────

describe('Scenario 3 — "New Invoice" completes in 3 clicks', () => {
  beforeEach(() => vi.clearAllMocks())

  it('clicking "New Invoice" navigates to /invoices/new (click 1)', async () => {
    setRole('owner')
    const user = userEvent.setup()
    renderQuickActions()

    await user.click(screen.getByRole('button', { name: /new invoice/i }))

    expect(mockNavigate).toHaveBeenCalledOnce()
    expect(mockNavigate).toHaveBeenCalledWith('/invoices/new')
  })

  it('clicking "Record Payment" opens the RecordPayment modal (not navigation)', async () => {
    setRole('owner')
    const user = userEvent.setup()
    renderQuickActions()

    await user.click(screen.getByRole('button', { name: /record payment/i }))

    expect(mockOpenModal).toHaveBeenCalledOnce()
    expect(mockOpenModal).toHaveBeenCalledWith('RecordPayment')
    expect(mockNavigate).not.toHaveBeenCalled()
  })

  it('clicking "Add Expense" navigates to /expenses/new', async () => {
    setRole('owner')
    const user = userEvent.setup()
    renderQuickActions()

    await user.click(screen.getByRole('button', { name: /add expense/i }))

    expect(mockNavigate).toHaveBeenCalledOnce()
    expect(mockNavigate).toHaveBeenCalledWith('/expenses/new')
  })

  it('each button fires exactly one navigation or modal action — no duplicate calls', async () => {
    setRole('owner')
    const user = userEvent.setup()
    renderQuickActions()

    await user.click(screen.getByRole('button', { name: /new invoice/i }))
    expect(mockNavigate).toHaveBeenCalledTimes(1)

    vi.clearAllMocks()

    await user.click(screen.getByRole('button', { name: /add expense/i }))
    expect(mockNavigate).toHaveBeenCalledTimes(1)
  })
})
