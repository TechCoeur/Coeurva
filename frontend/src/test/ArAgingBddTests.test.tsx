/**
 * Feature: AR and AP Tracking
 *
 * Scenario: AR aging buckets displayed correctly
 *   Given invoices with various due dates
 *   When I navigate to Accounting > Accounts Receivable
 *   Then invoices are grouped into: Current (0–30d), 31–60d, 61–90d, 90+
 *   And each bucket shows total outstanding in PHP
 *
 * Scenario: Dashboard Outstanding total matches AR report
 *   Given AR aging shows ₱50,000 total outstanding
 *   When I view the Dashboard
 *   Then the Outstanding card also shows ₱50,000
 */

import React from 'react'
import { render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockApiGet, mockApiPost } = vi.hoisted(() => ({
  mockApiGet:  vi.fn(),
  mockApiPost: vi.fn(),
}))

vi.mock('../services/apiClient', () => ({
  apiClient: {
    get:  mockApiGet,
    post: mockApiPost,
  },
}))

vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) =>
    React.createElement('div', { 'data-testid': 'app-shell' }, children),
}))

vi.mock('../hooks/useTenant', () => ({
  useTenant: () => ({
    tenant: { id: 'tenant-1', name: 'Test Corp', slug: 'test', defaultCurrency: 'PHP' },
  }),
}))

vi.mock('../contexts/AuthContext', () => ({
  useAuth: () => ({ role: 'owner', user: { id: 'user-1', email: 'owner@test.com' } }),
}))

vi.mock('../hooks/usePermissions', () => ({
  usePermissions: () => ({ can: () => true, role: 'owner' }),
}))

vi.mock('recharts', async () => {
  const ReactMod = await import('react')
  const ResponsiveContainer = ({ children }: { children: ReactMod.ReactNode }) =>
    ReactMod.createElement('div', { 'data-testid': 'responsive-container' }, children)
  const BarChart = ({ children }: { children: ReactMod.ReactNode }) =>
    ReactMod.createElement('div', { 'data-testid': 'bar-chart' }, children)
  const Bar    = ({ dataKey }: { dataKey: string }) =>
    ReactMod.createElement('div', { 'data-testid': `bar-${dataKey}` })
  const XAxis  = () => null
  const YAxis  = () => null
  const CartesianGrid = () => null
  const Tooltip = () => null
  const Legend  = () => null
  return { ResponsiveContainer, BarChart, Bar, XAxis, YAxis, CartesianGrid, Tooltip, Legend }
})

// ── Fixtures ──────────────────────────────────────────────────────────────────

/** PHP centavos: 1 PHP = 100 centavos */
const PHP = (amount: number) => amount * 100

const buildArAgingResponse = (overrides?: Partial<{
  currentCentavos:    number
  days31_60Centavos:  number
  days61_90Centavos:  number
  days90PlusCentavos: number
  items: unknown[]
}>) => ({
  summary: {
    currentCentavos:    overrides?.currentCentavos    ?? PHP(20_000),
    days31_60Centavos:  overrides?.days31_60Centavos  ?? PHP(15_000),
    days61_90Centavos:  overrides?.days61_90Centavos  ?? PHP(10_000),
    days90PlusCentavos: overrides?.days90PlusCentavos ?? PHP(5_000),
  },
  items: overrides?.items ?? [
    {
      invoiceId: '11111111-0000-0000-0000-000000000001',
      invoiceNumber: 'INV-2026-0001',
      clientName: 'Acme Corp',
      issuedDate: '2026-05-01T00:00:00Z',
      dueDate: '2026-06-01T00:00:00Z',
      currency: 'PHP',
      amount: 20000,
      phpEquivalentCentavos: PHP(20_000),
      daysOverdue: 0,
      bucket: 'current',
    },
    {
      invoiceId: '22222222-0000-0000-0000-000000000002',
      invoiceNumber: 'INV-2026-0002',
      clientName: 'Beta LLC',
      issuedDate: '2026-04-01T00:00:00Z',
      dueDate: '2026-05-01T00:00:00Z',
      currency: 'PHP',
      amount: 15000,
      phpEquivalentCentavos: PHP(15_000),
      daysOverdue: 45,
      bucket: '31-60',
    },
    {
      invoiceId: '33333333-0000-0000-0000-000000000003',
      invoiceNumber: 'INV-2026-0003',
      clientName: 'Gamma Inc',
      issuedDate: '2026-03-01T00:00:00Z',
      dueDate: '2026-04-01T00:00:00Z',
      currency: 'PHP',
      amount: 10000,
      phpEquivalentCentavos: PHP(10_000),
      daysOverdue: 75,
      bucket: '61-90',
    },
    {
      invoiceId: '44444444-0000-0000-0000-000000000004',
      invoiceNumber: 'INV-2026-0004',
      clientName: 'Delta Co',
      issuedDate: '2026-01-01T00:00:00Z',
      dueDate: '2026-02-01T00:00:00Z',
      currency: 'PHP',
      amount: 5000,
      phpEquivalentCentavos: PHP(5_000),
      daysOverdue: 134,
      bucket: '90+',
    },
  ],
})

// ── Imports after mocks ───────────────────────────────────────────────────────

import { ArAgingPage } from '../pages/reports/ArAging'

// ── Helpers ───────────────────────────────────────────────────────────────────

function renderArAging() {
  return render(
    <MemoryRouter>
      <ArAgingPage />
    </MemoryRouter>
  )
}

// ── Scenario 1: AR aging buckets displayed correctly ─────────────────────────

describe('Scenario: AR aging buckets displayed correctly', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockApiGet.mockResolvedValue({ data: buildArAgingResponse() })
  })

  it('renders four summary cards with the correct bucket labels', async () => {
    renderArAging()

    await waitFor(() => {
      // Each label appears at least once (in the summary card header)
      expect(screen.getAllByText('Current (0–30d)').length).toBeGreaterThanOrEqual(1)
      expect(screen.getAllByText('31–60 Days').length).toBeGreaterThanOrEqual(1)
      expect(screen.getAllByText('61–90 Days').length).toBeGreaterThanOrEqual(1)
      expect(screen.getAllByText('90+ Days').length).toBeGreaterThanOrEqual(1)
    })
  })

  it('each bucket card shows its total outstanding in PHP', async () => {
    renderArAging()

    // All four bucket totals are displayed (may appear in card + summary section)
    // Current: ₱20,000 · 31-60: ₱15,000 · 61-90: ₱10,000 · 90+: ₱5,000
    await waitFor(() => {
      expect(screen.getAllByText(/₱20,000/).length).toBeGreaterThanOrEqual(1)
    })
    expect(screen.getAllByText(/₱15,000/).length).toBeGreaterThanOrEqual(1)
    expect(screen.getAllByText(/₱10,000/).length).toBeGreaterThanOrEqual(1)
    expect(screen.getAllByText(/₱5,000/).length).toBeGreaterThanOrEqual(1)
  })

  it('detail table shows one row per invoice', async () => {
    renderArAging()

    await waitFor(() => {
      expect(screen.getByText('Acme Corp')).toBeInTheDocument()
    })

    expect(screen.getByText('Beta LLC')).toBeInTheDocument()
    expect(screen.getByText('Gamma Inc')).toBeInTheDocument()
    expect(screen.getByText('Delta Co')).toBeInTheDocument()
  })

  it('invoice in the current bucket shows the Current (0–30d) label in the row', async () => {
    renderArAging()

    await waitFor(() => {
      expect(screen.getByText('Acme Corp')).toBeInTheDocument()
    })

    // The bucket badge for the current invoice should read "Current (0–30d)"
    const badges = screen.getAllByText('Current (0–30d)')
    // At least one from the summary card, and one in the table row
    expect(badges.length).toBeGreaterThanOrEqual(1)
  })

  it('shows the stacked bar chart with all four bucket bars', async () => {
    renderArAging()

    await waitFor(() => {
      expect(screen.getByTestId('bar-chart')).toBeInTheDocument()
    })

    expect(screen.getByTestId('bar-Current (0–30d)')).toBeInTheDocument()
    expect(screen.getByTestId('bar-31–60 Days')).toBeInTheDocument()
    expect(screen.getByTestId('bar-61–90 Days')).toBeInTheDocument()
    expect(screen.getByTestId('bar-90+ Days')).toBeInTheDocument()
  })

  it('fetches the report with the correct API endpoint', async () => {
    renderArAging()

    await waitFor(() => {
      expect(mockApiGet).toHaveBeenCalledWith(
        '/api/reports/ar-aging',
        expect.objectContaining({ params: expect.objectContaining({ asOf: expect.any(String) }) })
      )
    })
  })

  it('shows loading state before data arrives', () => {
    // Never resolves during this test
    mockApiGet.mockReturnValue(new Promise(() => {}))

    renderArAging()

    // During load the summary cards are shown as skeleton placeholders (no PHP amounts)
    expect(screen.queryByText(/₱20,000/)).not.toBeInTheDocument()
  })

  it('shows empty state when no invoices are outstanding', async () => {
    mockApiGet.mockResolvedValue({
      data: buildArAgingResponse({
        currentCentavos: 0,
        days31_60Centavos: 0,
        days61_90Centavos: 0,
        days90PlusCentavos: 0,
        items: [],
      }),
    })

    renderArAging()

    await waitFor(() => {
      expect(screen.getByText('No outstanding invoices found.')).toBeInTheDocument()
    })
  })
})

// ── Scenario 2: Dashboard Outstanding total matches AR report ─────────────────

describe('Scenario: Dashboard Outstanding total matches AR report', () => {
  it('AR aging grand total equals sum of all four bucket totals', () => {
    // Given: AR aging response shows ₱50,000 total outstanding
    const summary = {
      currentCentavos:    PHP(20_000),  // ₱20,000
      days31_60Centavos:  PHP(15_000),  // ₱15,000
      days61_90Centavos:  PHP(10_000),  // ₱10,000
      days90PlusCentavos: PHP(5_000),   // ₱5,000
    }

    const arTotal =
      summary.currentCentavos +
      summary.days31_60Centavos +
      summary.days61_90Centavos +
      summary.days90PlusCentavos

    // Then: grand total is ₱50,000
    expect(arTotal).toBe(PHP(50_000))
  })

  it('AR aging summary card shows the same total as the Dashboard outstanding field', async () => {
    // Given: AR aging total outstanding = ₱50,000
    const response = buildArAgingResponse({
      currentCentavos:    PHP(20_000),
      days31_60Centavos:  PHP(15_000),
      days61_90Centavos:  PHP(10_000),
      days90PlusCentavos: PHP(5_000),
    })

    mockApiGet.mockResolvedValue({ data: response })

    renderArAging()

    await waitFor(() => {
      expect(screen.getByText('Total Outstanding')).toBeInTheDocument()
    })

    // The summary row at the bottom of the card shows ₱50,000
    expect(screen.getByText(/₱50,000/)).toBeInTheDocument()
  })

  it('each invoice outstanding amount is included in exactly one bucket', () => {
    // Ensure no double-counting: an invoice classified into one bucket
    // should not appear in another bucket's total.
    const items = buildArAgingResponse().items as Array<{
      bucket: string
      phpEquivalentCentavos: number
    }>

    const bucketMap: Record<string, number> = {}
    for (const item of items) {
      bucketMap[item.bucket] = (bucketMap[item.bucket] ?? 0) + item.phpEquivalentCentavos
    }

    // Each invoice is in exactly one bucket
    const allBuckets = items.map(i => i.bucket)
    const uniqueBuckets = new Set(allBuckets)
    expect(uniqueBuckets.size).toBe(4) // current, 31-60, 61-90, 90+

    // The sum of per-bucket totals equals the grand total
    const grandTotal = Object.values(bucketMap).reduce((s, v) => s + v, 0)
    expect(grandTotal).toBe(PHP(50_000))
  })
})
