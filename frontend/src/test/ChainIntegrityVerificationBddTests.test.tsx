/**
 * Feature: Chain Integrity Verification
 *
 * Scenario: Running chain verification for invoices
 *   Given the admin is on the Chain Verify tab of a tenant profile
 *   When they select "Invoices" and click "Run Verification"
 *   Then the API walks every invoice in sequence for that tenant
 *   And returns total checked, verified count, and broken count
 *
 * Scenario: All records verified clean
 *   Given a tenant's invoices have no tampered records
 *   When verification completes
 *   Then each record shows a green check and its truncated chain hash
 *   And the summary shows "X records verified — chain intact"
 *
 * Scenario: Tampered record detected
 *   Given invoice INV-0043 was modified directly in the database
 *   When verification runs
 *   Then INV-0043 shows a red cross with "hash mismatch — record may have been modified"
 *   And all downstream records show "chain broken from #43"
 *   And the summary shows "broken records — tampering detected"
 *
 * Scenario: Journal entries can also be verified
 *   Given the admin selects "Journal Entries" from the entity dropdown
 *   When they run verification
 *   Then the chain walk runs on the journal_entries sequence
 */

import { render, screen, waitFor, within } from '@testing-library/react'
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

const TENANT_ID = 'tenant-chain-001'

const PROFILE = {
  profile: {
    tenantId: TENANT_ID,
    businessName: 'Acme Corp',
    ownerEmail: 'owner@acme.com',
    isActive: true,
    suspensionReason: null,
    suspendedAt: null,
    createdAt: '2025-01-01T00:00:00Z',
    planTier: 'pro',
    payMongoSubscriptionId: null,
    subscriptionStatus: 'active',
    nextBillingDate: null,
    nextBillingAmountPhp: null,
    userCount: 3,
    seatLimit: 20,
    invoiceCount: 100,
  },
  planHistory: [],
  recentBilling: [],
}

function cleanVerificationResult(entity: string) {
  return {
    entity,
    total: 3,
    verified: 3,
    broken: 0,
    firstBrokenAt: 0,
    brokenReason: null,
    results: [
      { recordId: 'id-1', sequenceNumber: 'INV-0001', sequencePosition: 1, status: 'ok', storedHash: 'a'.repeat(64) },
      { recordId: 'id-2', sequenceNumber: 'INV-0002', sequencePosition: 2, status: 'ok', storedHash: 'b'.repeat(64) },
      { recordId: 'id-3', sequenceNumber: 'INV-0003', sequencePosition: 3, status: 'ok', storedHash: 'c'.repeat(64) },
    ],
  }
}

function tamperedVerificationResult() {
  return {
    entity: 'Invoice',
    total: 44,
    verified: 42,
    broken: 2,
    firstBrokenAt: 43,
    brokenReason: 'Hash mismatch at position 43 (id=inv-43).',
    results: [
      { recordId: 'inv-42', sequenceNumber: 'INV-0042', sequencePosition: 42, status: 'ok', storedHash: 'd'.repeat(64) },
      { recordId: 'inv-43', sequenceNumber: 'INV-0043', sequencePosition: 43, status: 'broken', storedHash: 'e'.repeat(64) },
      { recordId: 'inv-44', sequenceNumber: 'INV-0044', sequencePosition: 44, status: 'downstream_broken', storedHash: 'f'.repeat(64) },
    ],
  }
}

// ── Helpers ───────────────────────────────────────────────────────────────────

function setupDefaults() {
  mockUseAdminAuth.mockReturnValue({
    session: { access_token: 'admin-jwt' },
  })

  vi.stubGlobal('fetch', vi.fn((url: string) => {
    if (url.includes('/errors')) {
      return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) })
    }
    if (url.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
      return Promise.resolve({ ok: true, json: () => Promise.resolve(PROFILE) })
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

async function goToChainVerifyTab() {
  const user = userEvent.setup()
  renderPage()
  expect(await screen.findByText('Acme Corp')).toBeInTheDocument()
  await user.click(screen.getByRole('button', { name: 'Chain Integrity' }))
  return user
}

// ── Scenario: Running chain verification for invoices ──────────────────────────

describe('Scenario — Running chain verification for invoices', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults()
  })

  it('calls GET /verify-chain?entity=Invoice and shows total, verified, and broken counts', async () => {
    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/verify-chain')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(cleanVerificationResult('Invoice')) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      if (u.includes('/errors')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      if (u.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(PROFILE) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve({}) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
    })

    const user = await goToChainVerifyTab()
    await user.click(screen.getByRole('button', { name: 'Run Verification' }))

    await waitFor(() => {
      expect(fetch).toHaveBeenCalledWith(
        expect.stringContaining(`/api/admin/tenants/${TENANT_ID}/verify-chain?entity=Invoice`),
        expect.objectContaining({
          headers: expect.objectContaining({ Authorization: 'Bearer admin-jwt' }),
        })
      )
    })

    await screen.findByText('Verified')
    expect(screen.getAllByText('3')).toHaveLength(2) // Verified tile + Total tile
    expect(screen.getByText('0')).toBeInTheDocument() // Broken tile
  })

  it('does not render results before the button is clicked', async () => {
    await goToChainVerifyTab()
    expect(screen.queryByText(/records verified/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Run Verification/ })).toBeInTheDocument()
  })
})

// ── Scenario: All records verified clean ────────────────────────────────────────

describe('Scenario — All records verified clean', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults()
    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/verify-chain')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(cleanVerificationResult('Invoice')) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      if (u.includes('/errors')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      if (u.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(PROFILE) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve({}) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
    })
  })

  it('shows a green check and truncated hash for each record, and a chain-intact summary', async () => {
    const user = await goToChainVerifyTab()
    await user.click(screen.getByRole('button', { name: 'Run Verification' }))

    expect(await screen.findByText('3 records verified — chain intact')).toBeInTheDocument()

    const rows = screen.getAllByText('✓')
    expect(rows).toHaveLength(3)

    // Truncated hash is shown, not the full 64-char hash
    expect(screen.queryByText('a'.repeat(64))).not.toBeInTheDocument()
    expect(screen.getByText(/^a{10}…/)).toBeInTheDocument()
  })
})

// ── Scenario: Tampered record detected ───────────────────────────────────────────

describe('Scenario — Tampered record detected', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults()
    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/verify-chain')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(tamperedVerificationResult()) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      if (u.includes('/errors')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      if (u.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(PROFILE) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve({}) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
    })
  })

  it('shows INV-0043 with a red cross and "hash mismatch — record may have been modified"', async () => {
    const user = await goToChainVerifyTab()
    await user.click(screen.getByRole('button', { name: 'Run Verification' }))

    const brokenRow = (await screen.findByText('INV-0043')).closest('.tp-chain-row')!
    expect(within(brokenRow as HTMLElement).getByText('✗')).toBeInTheDocument()
    expect(within(brokenRow as HTMLElement).getByText('Hash mismatch — record may have been modified')).toBeInTheDocument()
  })

  it('shows downstream records with "chain broken from #43"', async () => {
    const user = await goToChainVerifyTab()
    await user.click(screen.getByRole('button', { name: 'Run Verification' }))

    const downstreamRow = (await screen.findByText('INV-0044')).closest('.tp-chain-row')!
    expect(within(downstreamRow as HTMLElement).getByText('Chain broken from #43')).toBeInTheDocument()
  })

  it('shows a tampering-detected summary with the broken record count', async () => {
    const user = await goToChainVerifyTab()
    await user.click(screen.getByRole('button', { name: 'Run Verification' }))

    expect(await screen.findByText('2 broken records — tampering detected')).toBeInTheDocument()
  })
})

// ── Scenario: Journal entries can also be verified ──────────────────────────────

describe('Scenario — Journal entries can also be verified', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    setupDefaults()
  })

  it('calls GET /verify-chain?entity=JournalEntry when "Journal Entries" is selected', async () => {
    vi.mocked(fetch).mockImplementation((url: unknown) => {
      const u = url as string
      if (u.includes('/verify-chain')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(cleanVerificationResult('JournalEntry')) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      if (u.includes('/errors')) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve({ count: 0, errors: [] }) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      if (u.endsWith(`/api/admin/tenants/${TENANT_ID}`)) {
        return Promise.resolve({ ok: true, json: () => Promise.resolve(PROFILE) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
      }
      return Promise.resolve({ ok: true, json: () => Promise.resolve({}) }) as any // eslint-disable-line @typescript-eslint/no-explicit-any
    })

    const user = await goToChainVerifyTab()
    await user.selectOptions(screen.getByDisplayValue('Invoices'), 'JournalEntry')
    await user.click(screen.getByRole('button', { name: 'Run Verification' }))

    await waitFor(() => {
      expect(fetch).toHaveBeenCalledWith(
        expect.stringContaining(`/api/admin/tenants/${TENANT_ID}/verify-chain?entity=JournalEntry`),
        expect.anything()
      )
    })
  })
})
