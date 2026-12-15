/**
 * Feature: CRVA-94 — Payments page shows the tenant's real payments
 *
 * Scenario 1 — metrics, method mix, FX table and transactions come from the API
 * Scenario 2 — empty tenant sees "No payments in this period" with a Record payment CTA
 * Scenario 3 — filters call the API with the right params and reset to page 1
 * Scenario 4 — Record payment: invoice picker (payable only) → submit → list refetches
 * Scenario 5 — Viewer sees no record/void controls; Accountant can void with confirmation
 * Scenario 6 — API failure → error + retry, no stale data
 * Scenario 7 — no demo strings in the source
 */
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { PaymentsPage } from '../pages/PaymentsPage'
import { ToastProvider } from '../contexts/ToastContext'

const { mockGet, mockPost, mockDelete, mockCan } = vi.hoisted(() => ({
  mockGet: vi.fn(), mockPost: vi.fn(), mockDelete: vi.fn(), mockCan: vi.fn(),
}))

vi.mock('../services/apiClient', () => ({ apiClient: { get: mockGet, post: mockPost, delete: mockDelete } }))
vi.mock('../hooks/usePermissions', () => ({ usePermissions: () => ({ can: mockCan }) }))
vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div>,
}))

const ROW = {
  id: 'p1', paidAt: '2026-03-10T00:00:00Z', amount: 10_000, currency: 'PHP', phpAmount: 10_000,
  method: 'bank_transfer', methodLabel: 'Bank transfer', paymentType: 'offline', referenceNumber: 'REF-1',
  invoiceId: 'inv1', invoiceNumber: 'INV-2026-0007', clientName: 'Santos Trading', recordedByName: 'Ana',
}
const USD_ROW = { ...ROW, id: 'p2', amount: 100, currency: 'USD', phpAmount: 5_600, method: 'gcash', methodLabel: 'GCash', referenceNumber: 'REF-2', invoiceNumber: 'INV-2026-0008', clientName: 'Acme Inc' }

const SUMMARY = {
  total: 15_600, previousTotal: 13_000, deltaPct: 20, count: 2,
  byMethod: [{ method: 'Bank transfer', amount: 10_000, count: 1, sharePct: 64.1 }, { method: 'GCash', amount: 5_600, count: 1, sharePct: 35.9 }],
  byCurrency: [{ currency: 'USD', foreignAmount: 100, phpAmount: 5_600, rate: 56, rateDate: '2026-03-01T00:00:00Z' }],
  fxReceivedPhp: 5_600, awaitingPayment: 42_500,
}
const EMPTY_SUMMARY = { total: 0, previousTotal: 0, deltaPct: null, count: 0, byMethod: [], byCurrency: [], fxReceivedPhp: 0, awaitingPayment: 0 }

function LocationProbe() { return <div data-testid="loc">{useLocation().search}</div> }

function mockApi(opts: { summary?: unknown; items?: unknown[]; total?: number; fail?: boolean } = {}) {
  const items = opts.items ?? [ROW, USD_ROW]
  mockGet.mockImplementation((url: string) => {
    if (opts.fail) return Promise.reject(new Error('boom'))
    if (url === '/payments/summary') return Promise.resolve({ data: opts.summary ?? SUMMARY })
    if (url === '/payments') return Promise.resolve({ data: { items, total: opts.total ?? items.length, page: 1, pageSize: 25 } })
    if (url === '/invoices') return Promise.resolve({ data: [
      { id: 'inv1', invoiceNumber: 'INV-2026-0007', status: 'sent', currency: 'PHP', amount: 9000, outstandingBalance: 9000 },
      { id: 'inv2', invoiceNumber: 'INV-2026-0002', status: 'paid', currency: 'PHP', amount: 500, outstandingBalance: 0 },
      { id: 'inv3', invoiceNumber: 'INV-2026-0003', status: 'draft', currency: 'PHP', amount: 700, outstandingBalance: 700 },
    ] })
    return Promise.reject(new Error('unexpected ' + url))
  })
}

function renderPage(initial = '/payments?from=2026-03-01&to=2026-03-31&preset=this-month') {
  return render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MemoryRouter initialEntries={[initial]}>
        <ToastProvider>
          <Routes><Route path="/payments" element={<><PaymentsPage /><LocationProbe /></>} /></Routes>
        </ToastProvider>
      </MemoryRouter>
    </QueryClientProvider>
  )
}

const as = (...allowed: string[]) => mockCan.mockImplementation((a: string) => allowed.includes(a))
const listCalls = () => mockGet.mock.calls.filter(c => c[0] === '/payments')

beforeEach(() => { vi.clearAllMocks(); as('record:payment', 'void:payment') })

describe('CRVA-94 Payments page', () => {
  it('renders metrics, method mix, FX summary and transactions from the API', async () => {
    mockApi()
    renderPage()

    expect(await screen.findByText('Santos Trading')).toBeInTheDocument()
    expect(screen.getAllByText('₱15,600.00').length).toBeGreaterThan(0)        // received
    expect(screen.getByText('₱42,500.00')).toBeInTheDocument()                 // awaiting payment
    expect(screen.getByText(/↑ 20\.0% vs previous period/)).toBeInTheDocument()
    expect(screen.getByText(/₱10,000\.00 · 64%/)).toBeInTheDocument()          // method tile
    const fx = screen.getByText('FX payments summary').closest('.card') as HTMLElement
    expect(within(fx).getByText('$100.00')).toBeInTheDocument()                // foreign amount
    expect(within(fx).getByText('₱5,600.00')).toBeInTheDocument()              // PHP equivalent
    expect(screen.getByRole('link', { name: 'INV-2026-0007' })).toHaveAttribute('href', '/invoices/inv1')
    expect(screen.getByText(/≈ ₱5,600\.00 · USD/)).toBeInTheDocument()
  })

  it('shows the empty state with a Record payment CTA for a tenant without payments', async () => {
    mockApi({ summary: EMPTY_SUMMARY, items: [] })
    renderPage()

    expect((await screen.findAllByText(/No payments in this period/)).length).toBeGreaterThan(0)
    expect(screen.queryByText('Santos Trading')).not.toBeInTheDocument()
    expect(screen.getAllByRole('button', { name: 'Record payment' }).length).toBeGreaterThan(1)
  })

  it('filters by method: refetches with the method param, resets the page, updates the URL', async () => {
    mockApi()
    const user = userEvent.setup()
    renderPage('/payments?from=2026-03-01&to=2026-03-31&page=3')
    await screen.findByText('Santos Trading')

    await user.selectOptions(screen.getByLabelText('Filter by method'), 'Bank transfer')

    await waitFor(() => expect(listCalls().at(-1)![1].params.method).toBe('Bank transfer'))
    expect(listCalls().at(-1)![1].params.page).toBe(1)
    expect(screen.getByTestId('loc').textContent).toContain('method=Bank+transfer')
    expect(screen.getByTestId('loc').textContent).not.toContain('page=')
  })

  it('sorts by amount when the header is clicked', async () => {
    mockApi()
    const user = userEvent.setup()
    renderPage()
    await screen.findByText('Santos Trading')

    await user.click(screen.getByRole('button', { name: 'Amount' }))

    await waitFor(() => expect(listCalls().at(-1)![1].params).toMatchObject({ sort: 'amount', dir: 'desc' }))
  })

  it('paginates with Next / Previous', async () => {
    mockApi({ total: 60 })
    const user = userEvent.setup()
    renderPage()
    await screen.findByText('Page 1 of 3')

    await user.click(screen.getByRole('button', { name: 'Next' }))

    await waitFor(() => expect(listCalls().at(-1)![1].params.page).toBe(2))
  })

  it('records a payment: only payable invoices are offered, then the list refetches', async () => {
    mockApi()
    mockPost.mockResolvedValue({ data: {} })
    const user = userEvent.setup()
    renderPage()
    await screen.findByText('Santos Trading')
    const before = listCalls().length

    await user.click(screen.getAllByRole('button', { name: 'Record payment' })[0])
    expect(await screen.findByRole('button', { name: /INV-2026-0007/ })).toBeInTheDocument()
    expect(screen.queryByText('INV-2026-0002')).not.toBeInTheDocument() // paid
    expect(screen.queryByText('INV-2026-0003')).not.toBeInTheDocument() // draft

    await user.click(screen.getByRole('button', { name: /INV-2026-0007/ }))
    const dialog = await screen.findByRole('dialog', { name: /Record payment for INV-2026-0007/ })
    await user.click(within(dialog).getByRole('button', { name: 'Record payment' }))

    await waitFor(() => expect(mockPost).toHaveBeenCalledWith(
      '/invoices/inv1/payments', expect.objectContaining({ amount: 9000, method: 'cash' }), expect.anything()))
    await waitFor(() => expect(listCalls().length).toBeGreaterThan(before))
  })

  it('Viewer: no record or void controls', async () => {
    as() // no permissions
    mockApi()
    renderPage()
    await screen.findByText('Santos Trading')

    expect(screen.queryByRole('button', { name: 'Record payment' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^Void payment/ })).not.toBeInTheDocument()
  })

  it('Accountant: void asks for confirmation, then deletes and refetches', async () => {
    mockApi()
    mockDelete.mockResolvedValue({})
    const user = userEvent.setup()
    renderPage()
    await screen.findByText('Santos Trading')
    const before = listCalls().length

    await user.click(screen.getByRole('button', { name: 'Void payment REF-1' }))
    const confirm = await screen.findByRole('alertdialog')
    expect(mockDelete).not.toHaveBeenCalled()
    await user.click(within(confirm).getByRole('button', { name: 'Void payment' }))

    await waitFor(() => expect(mockDelete).toHaveBeenCalledWith('/payments/p1'))
    await waitFor(() => expect(listCalls().length).toBeGreaterThan(before))
  })

  it('shows an error with Retry and no stale rows when loading fails', async () => {
    mockApi({ fail: true })
    const user = userEvent.setup()
    renderPage()

    expect(await screen.findByRole('alert')).toHaveTextContent('Failed to load payments')
    expect(screen.queryByText('Santos Trading')).not.toBeInTheDocument()

    mockApi()
    await user.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText('Santos Trading')).toBeInTheDocument()
  })

  it('Export CSV requests the file with the active filters', async () => {
    mockApi()
    URL.createObjectURL = vi.fn(() => 'blob:x'); URL.revokeObjectURL = vi.fn()
    const user = userEvent.setup()
    renderPage('/payments?from=2026-03-01&to=2026-03-31&method=Cash')
    await screen.findByText('Santos Trading')

    mockGet.mockResolvedValueOnce({ data: new Blob(['a,b']) })
    await user.click(screen.getByRole('button', { name: 'Export CSV' }))

    await waitFor(() => {
      const call = mockGet.mock.calls.find(c => c[0] === '/payments/export')!
      expect(call[1].params.method).toBe('Cash')
      expect(call[1].responseType).toBe('blob')
    })
  })

  it('does not render demo data', async () => {
    mockApi()
    renderPage()
    await screen.findByText('Santos Trading')
    expect(document.body.textContent).not.toMatch(/Lim Enterprises|Reyes Corp|Morales|June 2026/)
  })
})

describe('CRVA-94 source scan', () => {
  it('PaymentsPage.tsx has no demo names, month or peso literals', () => {
    const src = readFileSync(join(__dirname, '..', 'pages', 'PaymentsPage.tsx'), 'utf8')
    expect(src).not.toMatch(/Lim Enterprises|Reyes Corp|Morales|June 2026|₱[0-9]/)
  })
})
