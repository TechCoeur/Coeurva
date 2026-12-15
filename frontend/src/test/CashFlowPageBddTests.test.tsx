/**
 * Feature: CRVA-96 — Cash Flow page + Chart of Accounts category selector
 */
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { CashFlowPage } from '../pages/reports/CashFlow'
import { ChartOfAccounts } from '../pages/accounting/ChartOfAccounts'

const { mockGet, mockPatch, mockUseAuth } = vi.hoisted(() => ({ mockGet: vi.fn(), mockPatch: vi.fn(), mockUseAuth: vi.fn() }))
vi.mock('../services/apiClient', () => ({ apiClient: { get: mockGet, patch: mockPatch } }))
vi.mock('../contexts/AuthContext', () => ({ useAuth: mockUseAuth }))
vi.mock('../hooks/useTenant', () => ({
  useTenant: () => ({ tenant: { id: 't1', slug: 'acme', name: 'Acme Trading', logoUrl: null, defaultCurrency: 'PHP' } }),
}))
vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div>,
}))

const line = (code: string, name: string, amount: number) => ({ accountId: code, code, name, amount })
const sec = (items: ReturnType<typeof line>[]) => ({ items, total: items.reduce((s, i) => s + i.amount, 0) })
const report = (over = {}) => ({
  currency: 'PHP',
  operating: { netIncome: 100000, adjustments: [line('1190', 'Accumulated Depreciation', 10000)], workingCapital: [line('1020', 'Accounts Receivable', -20000)], total: 90000 },
  investing: sec([line('1100', 'Fixed Assets', -30000)]),
  financing: sec([line('3010', "Owner's Capital", 50000)]),
  uncategorised: sec([]),
  openingCash: 10000, netChange: 110000, closingCash: 120000, reconciliationDifference: 0, isReconciled: true, hasData: true,
  ...over,
})
const renderPage = () => render(<MemoryRouter initialEntries={['/reports/cash-flow?from=2026-01-01&to=2026-06-30']}><CashFlowPage /></MemoryRouter>)

describe('CRVA-96 Cash Flow page', () => {
  beforeEach(() => { mockGet.mockReset(); mockPatch.mockReset() })

  it('renders operating, investing, financing and closing cash', async () => {
    mockGet.mockResolvedValue({ data: report() })
    renderPage()
    expect(await screen.findByText('Net cash from operating activities')).toBeInTheDocument()
    expect(screen.getByText(/Add back: 1190/)).toBeInTheDocument()
    expect(screen.getByText('Net cash from investing activities')).toBeInTheDocument()
    expect(screen.getByText('Closing cash')).toBeInTheDocument()
    expect(mockGet).toHaveBeenCalledWith('/api/reports/cash-flow', { params: { from: '2026-01-01', to: '2026-06-30' } })
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('warns when closing cash does not reconcile', async () => {
    mockGet.mockResolvedValue({ data: report({ isReconciled: false, reconciliationDifference: 500 }) })
    renderPage()
    expect(await screen.findByRole('alert')).toHaveTextContent(/does not tie/i)
  })

  it('shows an Uncategorised bucket with a link to map accounts', async () => {
    mockGet.mockResolvedValue({ data: report({ uncategorised: sec([line('1050', 'Mystery', -200)]) }) })
    renderPage()
    expect(await screen.findByText('Total uncategorised')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /map them/i })).toHaveAttribute('href', '/accounting/chart-of-accounts')
  })

  it('shows the empty state and the error with retry', async () => {
    mockGet.mockResolvedValueOnce({ data: report({ hasData: false }) })
    const { unmount } = renderPage()
    expect(await screen.findByText(/No cash movements/)).toBeInTheDocument()
    unmount()
    mockGet.mockRejectedValueOnce(new Error('x')).mockResolvedValueOnce({ data: report() })
    renderPage()
    expect(await screen.findByRole('alert')).toHaveTextContent(/Failed to load/)
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText('Closing cash')).toBeInTheDocument()
  })
})

describe('CRVA-96 Chart of Accounts cash-flow category selector', () => {
  const accounts = [{ id: 'a1', accountCode: '1030', accountName: 'Inventory', accountType: 'asset', parentId: null, isSystem: true, isActive: true, taxTreatment: 'none', cashFlowCategory: null, hasTransactions: true }]
  beforeEach(() => { mockGet.mockReset(); mockPatch.mockReset(); mockGet.mockResolvedValue({ data: accounts }) })

  it('lets an accountant change the category', async () => {
    mockUseAuth.mockReturnValue({ role: 'accountant' })
    mockPatch.mockResolvedValue({})
    render(<MemoryRouter><ChartOfAccounts /></MemoryRouter>)
    const select = await screen.findByLabelText('Cash-flow category for Inventory')
    await userEvent.selectOptions(select, 'investing')
    expect(mockPatch).toHaveBeenCalledWith('/chart-of-accounts/a1', { cashFlowCategory: 'investing' })
  })

  it('is read-only for viewers', async () => {
    mockUseAuth.mockReturnValue({ role: 'viewer' })
    render(<MemoryRouter><ChartOfAccounts /></MemoryRouter>)
    await screen.findByText('Inventory')
    expect(screen.queryByLabelText('Cash-flow category for Inventory')).not.toBeInTheDocument()
  })
})
