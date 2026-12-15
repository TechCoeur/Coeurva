/**
 * Feature: CRVA-93 — Reports hub shows live data
 *
 * Scenario 1 — shows the tenant's real P&L, name and period (no hardcoded numbers)
 * Scenario 2 — empty tenant sees the empty state and zeros
 * Scenario 3 — changing the period refetches and updates the URL query
 * Scenario 4 — zero revenue renders ratios as "—"
 * Scenario 5 — API failure shows an error with retry and no stale numbers
 * Scenario 6 — Staff are blocked with the permission message; Accountant and Viewer can view
 * Scenario 7 — source contains no demo strings
 */
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ReportsPage } from '../pages/ReportsPage'
import { RequireRole } from '../components/auth/RequireRole'
import type { TenantRole } from '../contexts/AuthContext'
import { ToastProvider } from '../contexts/ToastContext'

const { mockGet, mockUseAuth } = vi.hoisted(() => ({ mockGet: vi.fn(), mockUseAuth: vi.fn() }))

vi.mock('../services/apiClient', () => ({ apiClient: { get: mockGet } }))
vi.mock('../hooks/useTenant', () => ({
  useTenant: () => ({ tenant: { id: 't1', slug: 'acme', name: 'Acme Trading', logoUrl: null, defaultCurrency: 'PHP' } }),
}))
vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div>,
}))
vi.mock('../components/dashboard/RevenueChart', () => ({
  RevenueChart: ({ data }: { data: unknown[] }) => <div data-testid="trend">{data.length} points</div>,
}))
vi.mock('../contexts/AuthContext', () => ({ useAuth: mockUseAuth }))

const total = (amount: number, previousAmount = 0) => ({
  amount, previousAmount, delta: amount - previousAmount,
  deltaPct: previousAmount === 0 ? null : Math.round(((amount - previousAmount) / previousAmount) * 1000) / 10,
})

const PL = {
  currency: 'PHP',
  revenue: [{ accountCode: '4010', accountName: 'Service revenue', accountType: 'Revenue', amount: 10_000_000, previousAmount: 8_000_000, delta: 2_000_000, deltaPct: 25 }],
  cogs: [],
  expenses: [{ accountCode: '6010', accountName: 'Rent', accountType: 'Expense', amount: 4_000_000, previousAmount: 4_000_000, delta: 0, deltaPct: 0 }],
  totalRevenue: total(10_000_000, 8_000_000),
  totalCogs: total(0),
  grossProfit: total(10_000_000, 8_000_000),
  totalExpenses: total(4_000_000, 4_000_000),
  netIncome: total(6_000_000, 4_000_000),
  ratios: { grossMarginPct: 100, netMarginPct: 60, expenseRatioPct: 40 },
  hasData: true,
}

const EMPTY_PL = {
  ...PL, revenue: [], expenses: [],
  totalRevenue: total(0), grossProfit: total(0), totalExpenses: total(0), netIncome: total(0),
  ratios: { grossMarginPct: null, netMarginPct: null, expenseRatioPct: null }, hasData: false,
}

function LocationProbe() {
  const l = useLocation()
  return <div data-testid="loc">{l.search}</div>
}

function mockApi(pl: unknown) {
  mockGet.mockImplementation((url: string) => {
    if (url.includes('profit-and-loss')) return pl instanceof Error ? Promise.reject(pl) : Promise.resolve({ data: pl })
    if (url.includes('revenue-trend')) return Promise.resolve({ data: [{ month: '2026-03', revenueCentavos: 100 }] })
    return Promise.reject(new Error('unexpected ' + url))
  })
}

function renderHub(initial = '/reports') {
  return render(
    <MemoryRouter initialEntries={[initial]}>
      <ToastProvider>
        <Routes><Route path="/reports" element={<><ReportsPage /><LocationProbe /></>} /></Routes>
      </ToastProvider>
    </MemoryRouter>
  )
}

beforeEach(() => { vi.clearAllMocks() })

describe('CRVA-93 Reports hub', () => {
  it('shows live revenue, expenses, net income, business name and the period', async () => {
    mockApi(PL)
    renderHub('/reports?from=2026-03-01&to=2026-03-31&preset=this-month')

    expect((await screen.findAllByText('₱100,000.00')).length).toBeGreaterThan(0) // total revenue
    expect(screen.getAllByText('₱40,000.00').length).toBeGreaterThan(0)     // expenses
    expect(screen.getByText('₱60,000.00')).toBeInTheDocument()              // net income
    expect(screen.getByText(/Acme Trading/)).toBeInTheDocument()
    expect(screen.getAllByText(/March 2026/).length).toBeGreaterThan(0)
    expect(screen.getByTestId('trend')).toHaveTextContent('1 points')
  })

  it('passes the previous calendar month as the comparison period', async () => {
    mockApi(PL)
    renderHub('/reports?from=2026-03-01&to=2026-03-31&preset=this-month')
    await screen.findByText('₱60,000.00')

    const call = mockGet.mock.calls.find(c => String(c[0]).endsWith('/profit-and-loss'))!
    const sent = call[1].params
    expect(new Date(sent.compareFrom).getMonth()).toBe(1) // February
    expect(new Date(sent.compareTo).getDate()).toBe(28)
  })

  it('renders the empty state when the tenant has no transactions', async () => {
    mockApi(EMPTY_PL)
    renderHub()
    expect(await screen.findByText('No transactions in this period')).toBeInTheDocument()
    expect(screen.queryByText('₱298,750')).not.toBeInTheDocument()
  })

  it('shows "—" for every ratio when revenue is zero', async () => {
    mockApi(EMPTY_PL)
    renderHub()
    await screen.findByText('No transactions in this period')
    for (const name of ['Gross margin', 'Net margin', 'Expense ratio']) {
      const row = screen.getByText(name).parentElement!
      expect(within(row).getByText('—')).toBeInTheDocument()
    }
    expect(document.body.textContent).not.toMatch(/NaN|Infinity/)
  })

  it('refetches and updates the URL when a preset is chosen', async () => {
    mockApi(PL)
    const user = userEvent.setup()
    renderHub()
    await screen.findByText('₱60,000.00')
    const before = mockGet.mock.calls.filter(c => String(c[0]).endsWith('/profit-and-loss')).length

    await user.click(screen.getByRole('button', { name: /change period/i }))
    await user.click(screen.getByRole('button', { name: 'This quarter' }))

    await waitFor(() => {
      const after = mockGet.mock.calls.filter(c => String(c[0]).endsWith('/profit-and-loss')).length
      expect(after).toBe(before + 1)
    })
    expect(screen.getByTestId('loc').textContent).toContain('preset=this-quarter')
  })

  it('accepts a custom range', async () => {
    mockApi(PL)
    const user = userEvent.setup()
    renderHub()
    await screen.findByText('₱60,000.00')

    await user.click(screen.getByRole('button', { name: /change period/i }))
    await user.clear(screen.getByLabelText('From'))
    await user.type(screen.getByLabelText('From'), '2026-01-01')
    await user.clear(screen.getByLabelText('To'))
    await user.type(screen.getByLabelText('To'), '2026-02-15')
    await user.click(screen.getByRole('button', { name: 'Apply' }))

    await waitFor(() => expect(screen.getByTestId('loc').textContent).toContain('from=2026-01-01&to=2026-02-15'))
    expect(screen.getByTestId('loc').textContent).not.toContain('preset=')
  })

  it('shows an error with Retry and no stale numbers when the API fails', async () => {
    mockApi(new Error('boom'))
    const user = userEvent.setup()
    renderHub()

    expect(await screen.findByRole('alert')).toHaveTextContent('Failed to load the report')
    expect(screen.queryByText('₱60,000.00')).not.toBeInTheDocument()

    mockApi(PL)
    await user.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText('₱60,000.00')).toBeInTheDocument()
  })

  it('Export PDF requests the pdf export for the selected period', async () => {
    mockApi(PL)
    URL.createObjectURL = vi.fn(() => 'blob:x')
    URL.revokeObjectURL = vi.fn()
    const user = userEvent.setup()
    renderHub('/reports?from=2026-03-01&to=2026-03-31&preset=this-month')
    await screen.findByText('₱60,000.00')

    mockGet.mockResolvedValueOnce({ data: new Blob(['%PDF']) })
    await user.click(screen.getByRole('button', { name: 'Export PDF' }))

    await waitFor(() => {
      const call = mockGet.mock.calls.find(c => String(c[0]).endsWith('/export'))!
      expect(call[1].params.format).toBe('pdf')
      expect(call[1].responseType).toBe('blob')
    })
  })

  it('does not render demo strings', async () => {
    mockApi(PL)
    renderHub()
    await screen.findByText('₱60,000.00')
    expect(document.body.textContent).not.toMatch(/June 2026|TechCoeur HQ/)
  })

  it('every report tile links to a live report page', async () => {
    mockApi(PL)
    renderHub()
    await screen.findByText('₱60,000.00')
    expect(screen.queryByText('Coming soon')).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: /Cash Flow/ })).toHaveAttribute('href', '/reports/cash-flow')
    expect(screen.getByRole('link', { name: /BIR Tax Report/ })).toHaveAttribute('href', '/reports/bir')
    expect(screen.getByRole('link', { name: /AR Aging/ })).toHaveAttribute('href', '/reports/ar-aging')
    expect(screen.getByRole('link', { name: /Balance Sheet/ })).toHaveAttribute('href', '/reports/balance-sheet')
  })
})

describe('CRVA-93 role matrix on /reports', () => {
  beforeEach(() => vi.clearAllMocks())

  it.each([
    ['owner', true], ['accountant', true], ['viewer', true], ['staff', false],
  ] as [TenantRole, boolean][])('%s → allowed=%s', async (role, allowed) => {
    mockUseAuth.mockReturnValue({ role, loading: false })
    render(
      <MemoryRouter initialEntries={['/reports']}>
        <ToastProvider>
          <Routes>
            <Route path="/reports" element={
              <RequireRole action="view:reports" message="You don't have permission to access Reports">
                <div data-testid="reports">hub</div>
              </RequireRole>
            } />
            <Route path="/dashboard" element={<div data-testid="dashboard" />} />
          </Routes>
        </ToastProvider>
      </MemoryRouter>
    )
    if (allowed) expect(screen.getByTestId('reports')).toBeInTheDocument()
    else {
      expect(await screen.findByTestId('dashboard')).toBeInTheDocument()
      expect(await screen.findByText("You don't have permission to access Reports")).toBeInTheDocument()
    }
  })
})

describe('CRVA-93 source scan', () => {
  it('ReportsPage.tsx has no June 2026 / TechCoeur HQ / peso literals', () => {
    const src = readFileSync(join(__dirname, '..', 'pages', 'ReportsPage.tsx'), 'utf8')
    expect(src).not.toMatch(/June 2026|TechCoeur HQ|₱[0-9]/)
  })
})
