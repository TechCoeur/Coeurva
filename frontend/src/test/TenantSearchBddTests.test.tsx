/**
 * Feature: Tenant Search
 *
 * Scenario 1 — Searching by business name
 *   Given multiple tenants exist in the system
 *   When the admin types "Reyes" into the search bar
 *   Then all matching tenants are shown in the results table
 *   And each row shows tenant ID, business name, plan tier, status, and created date
 *
 * Scenario 2 — Searching by owner email
 *   Given a tenant whose owner email is "maria@reyestrading.ph"
 *   When the admin types that email address in the search bar
 *   Then the matching tenant row appears in the results table
 *
 * Scenario 3 — Searching by tenant ID
 *   Given a known tenant UUID
 *   When the admin pastes that UUID into the search field
 *   Then the exact matching tenant is shown
 *
 * Scenario 4 — No results found
 *   Given the search term matches no tenants
 *   When the API returns an empty array
 *   Then the empty state message is shown: "No tenants found for"
 */

import { render, screen, waitFor, act } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'
import { TenantSearch } from '../components/admin/TenantSearch'

// ── Hoisted mocks ──────────────────────────────────────────────────────────────

const { mockUseAdminAuth } = vi.hoisted(() => ({
  mockUseAdminAuth: vi.fn(),
}))

vi.mock('../contexts/AdminAuthContext', () => ({
  useAdminAuth: mockUseAdminAuth,
}))

// ── Test fixtures ──────────────────────────────────────────────────────────────

const TENANT_REYES_TRADING = {
  tenantId: 'a1b2c3d4-e5f6-7890-abcd-ef1234567890',
  businessName: 'Reyes Trading Co.',
  ownerEmail: 'maria@reyestrading.ph',
  planTier: null,
  isActive: true,
  createdAt: '2024-03-15T08:00:00Z',
  userCount: 4,
}

const TENANT_REYES_GENERAL = {
  tenantId: 'b2c3d4e5-f6a7-8901-bcde-f12345678901',
  businessName: 'Reyes General Merchandise',
  ownerEmail: 'jreyes@rgm.ph',
  planTier: null,
  isActive: false,
  createdAt: '2023-11-01T10:00:00Z',
  userCount: 2,
}

// ── Helpers ────────────────────────────────────────────────────────────────────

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

function renderSearch() {
  return render(
    <MemoryRouter>
      <TenantSearch />
    </MemoryRouter>,
  )
}

// ── Scenarios ─────────────────────────────────────────────────────────────────

describe('Scenario 1 — Searching by business name', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })

  afterEach(() => vi.restoreAllMocks())

  it('shows the search input on mount', () => {
    renderSearch()
    expect(screen.getByPlaceholderText(/search by business name/i)).toBeInTheDocument()
  })

  it('shows matching tenants in the results table when the admin types "Reyes"', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([TENANT_REYES_TRADING, TENANT_REYES_GENERAL]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(screen.getByPlaceholderText(/search by business name/i), 'Reyes')
    })

    await waitFor(() => {
      expect(screen.getByText('Reyes Trading Co.')).toBeInTheDocument()
      expect(screen.getByText('Reyes General Merchandise')).toBeInTheDocument()
    })
  })

  it('shows table columns: Tenant ID, Business Name, Plan, Status, Created', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([TENANT_REYES_TRADING]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(screen.getByPlaceholderText(/search by business name/i), 'Reyes')
    })

    await waitFor(() => {
      expect(screen.getByText(/tenant id/i)).toBeInTheDocument()
      expect(screen.getByText(/business name/i)).toBeInTheDocument()
      expect(screen.getByText(/plan/i)).toBeInTheDocument()
      expect(screen.getByText(/status/i)).toBeInTheDocument()
      expect(screen.getByText(/created/i)).toBeInTheDocument()
    })
  })

  it('shows an Active badge for is_active = true and Suspended for is_active = false', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([TENANT_REYES_TRADING, TENANT_REYES_GENERAL]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(screen.getByPlaceholderText(/search by business name/i), 'Reyes')
    })

    await waitFor(() => {
      expect(screen.getByText('Active')).toBeInTheDocument()
      expect(screen.getByText('Suspended')).toBeInTheDocument()
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario 2 — Searching by owner email', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })

  afterEach(() => vi.restoreAllMocks())

  it('returns the tenant matching the owner email', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([TENANT_REYES_TRADING]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(
        screen.getByPlaceholderText(/search by business name/i),
        'maria@reyestrading.ph',
      )
    })

    await waitFor(() => {
      expect(screen.getByText('Reyes Trading Co.')).toBeInTheDocument()
      expect(screen.getByText('maria@reyestrading.ph')).toBeInTheDocument()
    })
  })

  it('calls the API with the email as the q parameter', async () => {
    const user = userEvent.setup({ delay: null })
    const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([TENANT_REYES_TRADING]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(
        screen.getByPlaceholderText(/search by business name/i),
        'maria@reyestrading.ph',
      )
    })

    await waitFor(() => {
      const [url] = fetchSpy.mock.calls[0] as [string]
      expect(url).toContain('q=')
      expect(decodeURIComponent(url)).toContain('maria@reyestrading.ph')
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario 3 — Searching by tenant ID', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })

  afterEach(() => vi.restoreAllMocks())

  it('returns the exact tenant when a UUID is pasted', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([TENANT_REYES_TRADING]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(
        screen.getByPlaceholderText(/search by business name/i),
        TENANT_REYES_TRADING.tenantId,
      )
    })

    await waitFor(() => {
      expect(screen.getByText('Reyes Trading Co.')).toBeInTheDocument()
    })
  })

  it('shows the truncated tenant ID in the ID column with a copy button', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([TENANT_REYES_TRADING]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(
        screen.getByPlaceholderText(/search by business name/i),
        TENANT_REYES_TRADING.tenantId,
      )
    })

    await waitFor(() => {
      // Truncated to last 8 chars with a leading ellipsis
      expect(screen.getByText('…34567890')).toBeInTheDocument()
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario 4 — No results found', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })

  afterEach(() => vi.restoreAllMocks())

  it('shows the empty state message when the API returns an empty array', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(
        screen.getByPlaceholderText(/search by business name/i),
        'zzz-no-match',
      )
    })

    await waitFor(() => {
      expect(screen.getByText(/no tenants found/i)).toBeInTheDocument()
    })
  })

  it('includes the search term in the empty state message', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()
    await act(async () => {
      await user.type(
        screen.getByPlaceholderText(/search by business name/i),
        'zzz-no-match',
      )
    })

    await waitFor(() => {
      expect(screen.getByText(/zzz-no-match/i)).toBeInTheDocument()
    })
  })

  it('shows the idle search hint on mount, since results only load once a query or plan filter is set', () => {
    // With no query and no plan, the effect short-circuits and sets loading
    // false immediately — no skeleton, just the idle hint prompting a search.
    renderSearch()

    expect(document.querySelectorAll('.admin-skeleton').length).toBe(0)
    expect(screen.getByText(/search by business name, owner email address, or paste a tenant uuid/i)).toBeInTheDocument()
  })

  it('shows the empty state once a search returns no results', async () => {
    const user = userEvent.setup({ delay: null })
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(
      new Response(JSON.stringify([]), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      }),
    )

    renderSearch()

    await act(async () => {
      await user.type(
        screen.getByPlaceholderText(/search by business name/i),
        'nope',
      )
    })

    await waitFor(() => {
      expect(screen.queryByText(/paste a tenant uuid/i)).not.toBeInTheDocument()
      expect(screen.getByText(/no tenants found/i)).toBeInTheDocument()
    })
  })
})
