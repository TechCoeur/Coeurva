/* eslint-disable @typescript-eslint/no-explicit-any */
/**
 * Feature: Manual Subscription Management
 *
 * Scenario — Manually upgrading a tenant's plan
 *   Given a tenant is on the Starter plan
 *   When the admin selects "Override Plan" and sets it to Pro with an expiry date
 *   Then POST /api/admin/tenants/{tenantId}/plan-override is called with the new plan, expiry, and reason
 *   And the profile is refreshed and a success toast is shown
 *
 * Scenario — Suspending a tenant account
 *   Given an active tenant account
 *   When the admin clicks Suspend Account and provides a reason
 *   Then POST /api/admin/tenants/{tenantId}/suspend is called with the reason
 *   And a success toast is shown
 *
 * Scenario — Reinstating a suspended account
 *   Given a suspended tenant
 *   When the admin clicks Reinstate Account
 *   Then POST /api/admin/tenants/{tenantId}/reinstate is called
 *   And a success toast is shown
 *
 * Scenario — All admin actions require a reason field
 *   Given the admin is about to perform a plan override or suspension
 *   When the reason field is empty
 *   Then the Confirm button is disabled and a validation message is shown
 */

import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { TenantProfilePage } from '../pages/admin/TenantProfilePage'
import { ToastProvider } from '../contexts/ToastContext'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockUseAdminAuth } = vi.hoisted(() => ({
  mockUseAdminAuth: vi.fn(),
}))

vi.mock('../contexts/AdminAuthContext', () => ({
  useAdminAuth: mockUseAdminAuth,
}))

// ── Fixtures ──────────────────────────────────────────────────────────────────

const TENANT_ID = 'tenant-abc-123'

const ACTIVE_PROFILE = {
  profile: {
    tenantId: TENANT_ID,
    businessName: 'Acme Corp',
    ownerEmail: 'owner@acme.com',
    isActive: true,
    suspensionReason: null,
    suspendedAt: null,
    createdAt: '2025-01-01T00:00:00Z',
    planTier: 'starter',
    payMongoSubscriptionId: null,
    subscriptionStatus: 'active',
    nextBillingDate: null,
    nextBillingAmountPhp: null,
    userCount: 3,
    seatLimit: 20,
    invoiceCount: 10,
  },
  planHistory: [],
  recentBilling: [],
}

const SUSPENDED_PROFILE = {
  ...ACTIVE_PROFILE,
  profile: {
    ...ACTIVE_PROFILE.profile,
    isActive: false,
    suspensionReason: 'Non-payment',
    suspendedAt: '2025-06-01T00:00:00Z',
  },
}

// ── Helpers ───────────────────────────────────────────────────────────────────

function setupDefaults(profile = ACTIVE_PROFILE) {
  mockUseAdminAuth.mockReturnValue({
    session: { access_token: 'admin-jwt' },
  })

  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url.includes(`/api/admin/tenants/${TENANT_ID}/errors`)) {
      return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) })
    }
    if (url.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
      return Promise.resolve({ ok: true, json: () => Promise.resolve(profile) })
    }
    return Promise.resolve({ ok: true, json: () => Promise.resolve({}) })
  }))
}

function renderPage() {
  return render(
    <MemoryRouter initialEntries={[`/admin/tenants/${TENANT_ID}`]}>
      <ToastProvider>
        <Routes>
          <Route path="/admin/tenants/:tenantId" element={<TenantProfilePage />} />
        </Routes>
      </ToastProvider>
    </MemoryRouter>
  )
}

// ── Scenario: Manually upgrading a tenant's plan ───────────────────────────────

describe("Scenario — Manually upgrading a tenant's plan", () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults()
  })

  it('calls POST /plan-override with the selected plan, expiry, and reason', async () => {
    const user = userEvent.setup()

    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/plan-override')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ message: 'Plan override applied.' }) }) as any
      }
      if (u.includes('/errors')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) }) as any
      }
      if (u.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(ACTIVE_PROFILE) }) as any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve({}) }) as any
    })

    renderPage()

    expect(await screen.findByText('Acme Corp')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Override Plan' }))
    expect(await screen.findByText('Override Plan', { selector: '.admin-modal-title' })).toBeInTheDocument()

    await user.selectOptions(screen.getByDisplayValue('Starter'), 'Pro')
    await user.type(screen.getByLabelText(/Reason \(required\)/), 'Customer requested upgrade')

    await user.click(screen.getByRole('button', { name: 'Confirm' }))

    await waitFor(() => {
      expect(fetch).toHaveBeenCalledWith(
        expect.stringContaining(`/api/admin/tenants/${TENANT_ID}/plan-override`),
        expect.objectContaining({
          method: 'POST',
          body: expect.stringContaining('"new_plan":"Pro"'),
        })
      )
    })

    const call = vi.mocked(fetch).mock.calls.find(c => (c[0] as string).includes('/plan-override'))!
    const body = JSON.parse((call[1] as RequestInit).body as string)
    expect(body.reason).toBe('Customer requested upgrade')
  })

  it('shows a success toast after applying the override', async () => {
    const user = userEvent.setup()

    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/plan-override')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ message: 'Plan override applied.' }) }) as any
      }
      if (u.includes('/errors')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) }) as any
      }
      if (u.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(ACTIVE_PROFILE) }) as any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve({}) }) as any
    })

    renderPage()
    expect(await screen.findByText('Acme Corp')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Override Plan' }))
    await screen.findByText('Override Plan', { selector: '.admin-modal-title' })
    await user.type(screen.getByLabelText(/Reason \(required\)/), 'Promo upgrade')
    await user.click(screen.getByRole('button', { name: 'Confirm' }))

    expect(await screen.findByText('Plan override applied.')).toBeInTheDocument()
  })
})

// ── Scenario: Suspending a tenant account ───────────────────────────────────────

describe('Scenario — Suspending a tenant account', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults()
  })

  it('calls POST /suspend with the reason and shows a success toast', async () => {
    const user = userEvent.setup()

    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/suspend')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ message: 'Tenant suspended.' }) }) as any
      }
      if (u.includes('/errors')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) }) as any
      }
      if (u.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(ACTIVE_PROFILE) }) as any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve({}) }) as any
    })

    renderPage()
    expect(await screen.findByText('Acme Corp')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Suspend Account' }))
    expect(await screen.findByText('Suspend Account', { selector: '.admin-modal-title' })).toBeInTheDocument()

    await user.type(screen.getByLabelText(/Reason \(required\)/), 'Non-payment after two reminders')
    await user.click(screen.getByRole('button', { name: 'Confirm' }))

    await waitFor(() => {
      expect(fetch).toHaveBeenCalledWith(
        expect.stringContaining(`/api/admin/tenants/${TENANT_ID}/suspend`),
        expect.objectContaining({
          method: 'POST',
          body: JSON.stringify({ reason: 'Non-payment after two reminders' }),
        })
      )
    })

    expect(await screen.findByText('Tenant suspended.')).toBeInTheDocument()
  })
})

// ── Scenario: Reinstating a suspended account ───────────────────────────────────

describe('Scenario — Reinstating a suspended account', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults(SUSPENDED_PROFILE)
  })

  it('calls POST /reinstate and shows a success toast', async () => {
    const user = userEvent.setup()

    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/reinstate')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ message: 'Tenant reinstated.' }) }) as any
      }
      if (u.includes('/errors')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) }) as any
      }
      if (u.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(SUSPENDED_PROFILE) }) as any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve({}) }) as any
    })

    renderPage()
    expect(await screen.findByText('Acme Corp')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Reinstate Account' }))
    expect(await screen.findByText('Reinstate Account', { selector: '.admin-modal-title' })).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Confirm' }))

    await waitFor(() => {
      expect(fetch).toHaveBeenCalledWith(
        expect.stringContaining(`/api/admin/tenants/${TENANT_ID}/reinstate`),
        expect.objectContaining({ method: 'POST' })
      )
    })

    expect(await screen.findByText('Tenant reinstated.')).toBeInTheDocument()
  })
})

// ── Scenario: All admin actions require a reason field ──────────────────────────

describe('Scenario — All admin actions require a reason field', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults()
  })

  it('disables Confirm and shows a validation message on the Override Plan modal when reason is empty', async () => {
    const user = userEvent.setup()
    renderPage()

    expect(await screen.findByText('Acme Corp')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Override Plan' }))
    await screen.findByText('Override Plan', { selector: '.admin-modal-title' })

    expect(screen.getByRole('button', { name: 'Confirm' })).toBeDisabled()
    expect(screen.getByText('A reason is required.')).toBeInTheDocument()

    await user.type(screen.getByLabelText(/Reason \(required\)/), 'Now has a reason')
    expect(screen.getByRole('button', { name: 'Confirm' })).toBeEnabled()
  })

  it('disables Confirm and shows a validation message on the Suspend Account modal when reason is empty', async () => {
    const user = userEvent.setup()
    renderPage()

    expect(await screen.findByText('Acme Corp')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Suspend Account' }))
    await screen.findByText('Suspend Account', { selector: '.admin-modal-title' })

    expect(screen.getByRole('button', { name: 'Confirm' })).toBeDisabled()
    expect(screen.getByText('A reason is required.')).toBeInTheDocument()

    await user.type(screen.getByLabelText(/Reason \(required\)/), 'Now has a reason')
    expect(screen.getByRole('button', { name: 'Confirm' })).toBeEnabled()
  })

  it('does not require a reason on the Reinstate Account modal', async () => {
    const user = userEvent.setup()
    setupDefaults(SUSPENDED_PROFILE)
    renderPage()

    expect(await screen.findByText('Acme Corp')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Reinstate Account' }))
    await screen.findByText('Reinstate Account', { selector: '.admin-modal-title' })

    expect(screen.getByRole('button', { name: 'Confirm' })).toBeEnabled()
  })

  it('does not call the API when Confirm is clicked while disabled', async () => {
    const user = userEvent.setup()
    renderPage()

    expect(await screen.findByText('Acme Corp')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Override Plan' }))
    await screen.findByText('Override Plan', { selector: '.admin-modal-title' })

    await user.click(screen.getByRole('button', { name: 'Confirm' })).catch(() => {})

    expect(fetch).not.toHaveBeenCalledWith(
      expect.stringContaining('/plan-override'),
      expect.anything()
    )
  })
})
