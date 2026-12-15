/**
 * Feature: CRVA-95 — Balance Sheet page
 * Scenarios: balanced report renders sections/totals; out-of-balance banner; empty state; error+retry; comparison column; export.
 */
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { BalanceSheetPage } from '../pages/reports/BalanceSheet'

const { mockGet } = vi.hoisted(() => ({ mockGet: vi.fn() }))
vi.mock('../services/apiClient', () => ({ apiClient: { get: mockGet } }))
vi.mock('../hooks/useTenant', () => ({
  useTenant: () => ({ tenant: { id: 't1', slug: 'acme', name: 'Acme Trading', logoUrl: null, defaultCurrency: 'PHP' } }),
}))
vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div>,
}))

const totals = (a: number, l: number, e: number) => ({ assets: a, liabilities: l, equity: e, liabilitiesAndEquity: l + e, difference: a - l - e })
const sections = (cmp: boolean) => [
  { key: 'current_assets', title: 'Current assets', group: 'assets', subtotal: 100000, compareSubtotal: cmp ? 50000 : null,
    accounts: [{ accountId: 'a1', code: '1000', name: 'Cash', balance: 100000, compareBalance: cmp ? 50000 : null }] },
  { key: 'current_liabilities', title: 'Current liabilities', group: 'liabilities', subtotal: 30000, compareSubtotal: cmp ? 0 : null, accounts: [] },
  { key: 'equity', title: 'Equity', group: 'equity', subtotal: 70000, compareSubtotal: cmp ? 50000 : null, accounts: [] },
]
const report = (over = {}) => ({
  asOf: '2026-06-30', compareAsOf: null, currency: 'PHP', sections: sections(false),
  totals: totals(100000, 30000, 70000), compareTotals: null, isBalanced: true, hasData: true, ...over,
})

const renderPage = (url = '/reports/balance-sheet?asOf=2026-06-30') =>
  render(<MemoryRouter initialEntries={[url]}><BalanceSheetPage /></MemoryRouter>)

describe('CRVA-95 Balance Sheet page', () => {
  beforeEach(() => { mockGet.mockReset() })

  it('renders sections and totals for the requested as-of date', async () => {
    mockGet.mockResolvedValue({ data: report() })
    renderPage()
    expect(await screen.findByText(/1000 · Cash/)).toBeInTheDocument()
    expect(screen.getByText('Current assets')).toBeInTheDocument()
    expect(screen.getByText('Total liabilities & equity')).toBeInTheDocument()
    expect(mockGet).toHaveBeenCalledWith('/api/reports/balance-sheet', { params: { asOf: '2026-06-30' } })
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('shows an out-of-balance banner linking to the ledger', async () => {
    mockGet.mockResolvedValue({ data: report({ isBalanced: false, totals: totals(100000, 30000, 60000) }) })
    renderPage()
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent(/out of balance/i)
    expect(screen.getByRole('link', { name: /general ledger/i })).toHaveAttribute('href', '/accounting/ledger')
  })

  it('shows the empty state when nothing is posted', async () => {
    mockGet.mockResolvedValue({ data: report({ hasData: false }) })
    renderPage()
    expect(await screen.findByText(/No postings yet/)).toBeInTheDocument()
  })

  it('shows an error with retry and no stale numbers', async () => {
    mockGet.mockRejectedValueOnce(new Error('x')).mockResolvedValueOnce({ data: report() })
    renderPage()
    expect(await screen.findByRole('alert')).toHaveTextContent(/Failed to load/)
    expect(screen.queryByText(/1000 · Cash/)).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText(/1000 · Cash/)).toBeInTheDocument()
  })

  it('adds a comparison column when compareTo is set', async () => {
    mockGet.mockResolvedValue({ data: report({ compareAsOf: '2025-12-31', sections: sections(true), compareTotals: totals(50000, 0, 50000) }) })
    renderPage('/reports/balance-sheet?asOf=2026-06-30&compareTo=2025-12-31')
    await waitFor(() => expect(screen.getByRole('columnheader', { name: '2025-12-31' })).toBeInTheDocument())
    expect(mockGet).toHaveBeenCalledWith('/api/reports/balance-sheet', { params: { asOf: '2026-06-30', compareTo: '2025-12-31' } })
  })
})
