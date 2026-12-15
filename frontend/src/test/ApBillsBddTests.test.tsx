/**
 * Feature: CRVA-99 — Vendor bills, vendors and AP Aging
 */
import { render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ToastProvider } from '../contexts/ToastContext'
import { ApAgingPage } from '../pages/reports/ApAging'
import { BillDetailPage } from '../pages/bills/BillDetailPage'
import { BillFormPage } from '../pages/bills/BillFormPage'
import { BillsPage } from '../pages/bills/BillsPage'
import { VendorsPage } from '../pages/vendors/VendorsPage'

const { mockGet, mockPost, mockPut, mockUseAuth, mockDownload } = vi.hoisted(() => ({
  mockGet: vi.fn(), mockPost: vi.fn(), mockPut: vi.fn(), mockUseAuth: vi.fn(), mockDownload: vi.fn(),
}))
vi.mock('../services/apiClient', () => ({ apiClient: { get: mockGet, post: mockPost, put: mockPut, delete: vi.fn() } }))
vi.mock('../contexts/AuthContext', () => ({ useAuth: mockUseAuth }))
vi.mock('../utils/download', () => ({ downloadBlob: mockDownload }))
vi.mock('../components/layout/AppShell', () => ({ AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div> }))

const wrap = (ui: React.ReactNode, path = '/', route = '/') => render(
  <ToastProvider><MemoryRouter initialEntries={[path]}><Routes><Route path={route} element={ui} /></Routes></MemoryRouter></ToastProvider>)

const bill = (over = {}) => ({
  bill: { id: 'b1', vendorId: 'v1', vendorName: 'Acme Supplies', billNumber: 'INV-77', billDate: '2026-06-01', dueDate: '2026-07-01', currency: 'PHP', totalAmount: 10000, amountPaid: 0, outstanding: 10000, status: 'open', isOverdue: false, ...over },
  fxRate: 1, notes: null, approvedAt: null, voidedAt: null, voidReason: null,
  lines: [{ description: 'Office rent', accountCode: '5030', amount: 10000 }], payments: [],
})

beforeEach(() => { mockGet.mockReset(); mockPost.mockReset(); mockPut.mockReset(); mockDownload.mockReset(); mockUseAuth.mockReturnValue({ role: 'accountant' }) })

describe('AP Aging page', () => {
  const report = (over = {}) => ({
    asOf: '2026-07-01',
    totals: { currentCentavos: 1_000_000, days31_60Centavos: 500_000, days61_90Centavos: 0, days90PlusCentavos: 0, totalCentavos: 1_500_000 },
    vendors: [{ vendorId: 'v1', vendorName: 'Acme Supplies', currentCentavos: 1_000_000, days31_60Centavos: 500_000, days61_90Centavos: 0, days90PlusCentavos: 0, totalCentavos: 1_500_000,
      bills: [{ billId: 'b1', billNumber: 'INV-77', dueDate: '2026-05-01', currency: 'PHP', outstanding: 5000, outstandingPhpCentavos: 500_000, daysOverdue: 60, bucket: '31-60' }] }],
    apControlBalanceCentavos: 1_500_000, reconciliationDifferenceCentavos: 0, ...over,
  })

  it('shows bucket totals and drills into a vendor’s bills', async () => {
    mockGet.mockResolvedValue({ data: report() })
    wrap(<ApAgingPage />)
    expect(await screen.findByTestId('ap-Total owed')).toHaveTextContent('15,000.00')
    expect(screen.queryByText(/INV-77/)).not.toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Acme Supplies' }))
    expect(screen.getByText(/INV-77/)).toBeInTheDocument()
    expect(screen.getByText(/60 days overdue/)).toBeInTheDocument()
    expect(screen.queryByText(/differs from the Accounts Payable/)).not.toBeInTheDocument()
  })

  it('warns when the aging total does not match the AP ledger', async () => {
    mockGet.mockResolvedValue({ data: report({ reconciliationDifferenceCentavos: 12_345 }) })
    wrap(<ApAgingPage />)
    expect(await screen.findByText(/differs from the Accounts Payable ledger balance by/)).toBeInTheDocument()
  })

  it('exports to Excel for the chosen date', async () => {
    mockGet.mockResolvedValueOnce({ data: report() }).mockResolvedValueOnce({ data: new Blob(['x']) })
    wrap(<ApAgingPage />)
    await screen.findByTestId('ap-Total owed')
    await userEvent.click(screen.getByRole('button', { name: 'Export Excel' }))
    await waitFor(() => expect(mockDownload).toHaveBeenCalled())
    expect(mockGet).toHaveBeenLastCalledWith('/api/reports/ap-aging/export', expect.objectContaining({ responseType: 'blob' }))
  })

  it('has empty and error states', async () => {
    mockGet.mockResolvedValueOnce({ data: report({ vendors: [], totals: { currentCentavos: 0, days31_60Centavos: 0, days61_90Centavos: 0, days90PlusCentavos: 0, totalCentavos: 0 } }) })
    const { unmount } = wrap(<ApAgingPage />)
    expect(await screen.findByText('Nothing owed')).toBeInTheDocument()
    unmount()
    mockGet.mockRejectedValueOnce(new Error('x')).mockResolvedValueOnce({ data: report() })
    wrap(<ApAgingPage />)
    await userEvent.click(await screen.findByRole('button', { name: 'Retry' }))
    expect(await screen.findByTestId('ap-Total owed')).toBeInTheDocument()
  })
})

describe('Bill detail', () => {
  const open = (role: string, status = 'open', over = {}) => {
    mockUseAuth.mockReturnValue({ role })
    mockGet.mockResolvedValue({ data: bill({ status, ...over }) })
    wrap(<BillDetailPage />, '/bills/b1', '/bills/:id')
  }

  it('lets an accountant approve a draft', async () => {
    open('accountant', 'draft')
    mockPost.mockResolvedValue({})
    await userEvent.click(await screen.findByRole('button', { name: 'Approve' }))
    expect(mockPost).toHaveBeenCalledWith('/api/bills/b1/approve')
  })

  it('hides approve / pay / void from staff and viewers', async () => {
    for (const role of ['staff', 'viewer']) {
      const { unmount } = (() => { open(role, 'draft'); return { unmount: () => {} } })()
      await screen.findByText(/This is a draft/)
      expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument()
      expect(screen.queryByRole('button', { name: 'Void' })).not.toBeInTheDocument()
      unmount()
      document.body.innerHTML = ''
    }
  })

  it('records a partial payment with an idempotency key and rejects overpayment', async () => {
    open('accountant')
    mockPost.mockResolvedValue({})
    await userEvent.click(await screen.findByRole('button', { name: 'Record payment' }))
    const dialog = screen.getByRole('dialog', { name: 'Record payment' })
    const amount = within(dialog).getByLabelText('Payment amount')

    await userEvent.clear(amount); await userEvent.type(amount, '20000')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Pay' }))
    expect(within(dialog).getByRole('alert')).toHaveTextContent(/exceeds the outstanding/)
    expect(mockPost).not.toHaveBeenCalled()

    await userEvent.clear(amount); await userEvent.type(amount, '4000')
    await userEvent.click(within(dialog).getByRole('button', { name: 'Pay' }))
    await waitFor(() => expect(mockPost).toHaveBeenCalled())
    const [url, body, cfg] = mockPost.mock.calls[0]
    expect(url).toBe('/api/bills/b1/payments')
    expect(body.amount).toBe(4000)
    expect(cfg.headers['Idempotency-Key']).toMatch(/[0-9a-f-]{36}/)
  })

  it('shows the void banner and no actions on a void bill', async () => {
    open('owner', 'void')
    await screen.findByText(/Its postings were reversed/)
    expect(screen.queryByRole('button', { name: 'Record payment' })).not.toBeInTheDocument()
  })
})

describe('Bill form', () => {
  const setup = () => {
    mockUseAuth.mockReturnValue({ role: 'staff' })
    mockGet.mockImplementation((url: string) => Promise.resolve({
      data: url.includes('vendors') ? [{ id: 'v1', name: 'Acme Supplies', paymentTermsDays: 15 }]
        : [{ id: 'a1', accountCode: '5030', accountName: 'Rent', accountType: 'expense', isActive: true }, { id: 'a2', accountCode: '4010', accountName: 'Sales', accountType: 'revenue', isActive: true }],
    }))
    wrap(<BillFormPage />, '/bills/new', '/bills/new')
  }

  it('validates required fields and does not call the API', async () => {
    setup()
    await userEvent.click(await screen.findByRole('button', { name: 'Save draft' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Choose a vendor.')
    expect(mockPost).not.toHaveBeenCalled()
  })

  it('only offers expense and asset accounts, sums lines and saves a draft', async () => {
    setup()
    mockPost.mockResolvedValue({ data: { id: 'new' } })
    await screen.findByRole('option', { name: 'Acme Supplies' })
    expect(screen.queryByRole('option', { name: /Sales/ })).not.toBeInTheDocument()

    await userEvent.selectOptions(screen.getByLabelText('Vendor'), 'v1')
    await userEvent.type(screen.getByLabelText('Bill number'), 'INV-9')
    await userEvent.type(screen.getByLabelText('Description 1'), 'Office rent')
    await userEvent.selectOptions(screen.getByLabelText('Account 1'), '5030')
    await userEvent.type(screen.getByLabelText('Amount 1'), '1500.50')
    await userEvent.click(screen.getByRole('button', { name: '+ Add line' }))
    await userEvent.type(screen.getByLabelText('Description 2'), 'Cleaning')
    await userEvent.selectOptions(screen.getByLabelText('Account 2'), '5030')
    await userEvent.type(screen.getByLabelText('Amount 2'), '499.50')
    expect(screen.getByTestId('bill-total')).toHaveTextContent('2,000.00')

    await userEvent.click(screen.getByRole('button', { name: 'Save draft' }))
    await waitFor(() => expect(mockPost).toHaveBeenCalled())
    const body = mockPost.mock.calls[0][1]
    expect(body.vendorId).toBe('v1')
    expect(body.lines).toHaveLength(2)
    expect(body.fxRate).toBe(1)
  })

  it('requires an exchange rate for foreign currency', async () => {
    setup()
    await screen.findByRole('option', { name: 'Acme Supplies' })
    await userEvent.selectOptions(screen.getByLabelText('Vendor'), 'v1')
    await userEvent.type(screen.getByLabelText('Bill number'), 'X')
    await userEvent.clear(screen.getByLabelText('Currency')); await userEvent.type(screen.getByLabelText('Currency'), 'USD')
    await userEvent.click(screen.getByRole('button', { name: 'Save draft' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Enter the exchange rate to PHP.')
  })
})

describe('Bills list and vendors', () => {
  it('shows an empty state with a call to action for staff', async () => {
    mockUseAuth.mockReturnValue({ role: 'staff' })
    mockGet.mockResolvedValue({ data: { items: [], total: 0, page: 1, pageSize: 25 } })
    wrap(<BillsPage />)
    expect(await screen.findByText('No bills yet')).toBeInTheDocument()
    expect(screen.getAllByRole('link', { name: /new bill|record your first bill/i }).length).toBeGreaterThan(0)
  })

  it('viewers see bills but no create button; overdue bills are flagged', async () => {
    mockUseAuth.mockReturnValue({ role: 'viewer' })
    mockGet.mockResolvedValue({ data: { items: [{ id: 'b1', vendorName: 'Acme', billNumber: 'INV-1', dueDate: '2026-05-01', currency: 'PHP', totalAmount: 100, outstanding: 100, status: 'open', isOverdue: true }], total: 1, page: 1, pageSize: 25 } })
    wrap(<BillsPage />)
    expect(await screen.findByText('Overdue')).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: 'New bill' })).not.toBeInTheDocument()
  })

  it('creates a vendor and shows masked TINs from the API', async () => {
    mockUseAuth.mockReturnValue({ role: 'accountant' })
    mockGet.mockResolvedValue({ data: [{ id: 'v1', name: 'Acme', contactName: null, email: null, phone: null, address: null, tin: '••••1234', bankName: null, bankAccountNumber: '••••9999', paymentTermsDays: 30, notes: null, openBalance: 0 }] })
    mockPost.mockResolvedValue({ data: { id: 'v2' } })
    wrap(<VendorsPage />)
    expect(await screen.findByText('••••1234')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'New vendor' }))
    await userEvent.type(screen.getByLabelText('Name'), 'Globe Telecom')
    await userEvent.type(screen.getByLabelText('TIN'), '123-456-789')
    await userEvent.click(screen.getByRole('button', { name: 'Save' }))
    await waitFor(() => expect(mockPost).toHaveBeenCalledWith('/api/vendors', expect.objectContaining({ name: 'Globe Telecom', tin: '123-456-789' })))
  })
})
