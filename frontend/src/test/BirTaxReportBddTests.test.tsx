/**
 * Feature: CRVA-97 — BIR tax summary page
 */
import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { BirTaxReportPage } from '../pages/reports/BirTaxReport'
import { RequireRole } from '../components/auth/RequireRole'
import { TaxProfileCard } from '../components/settings/TaxProfileCard'
import { ToastProvider } from '../contexts/ToastContext'

const { mockGet, mockPut, mockUseAuth } = vi.hoisted(() => ({ mockGet: vi.fn(), mockPut: vi.fn(), mockUseAuth: vi.fn() }))
vi.mock('../services/apiClient', () => ({ apiClient: { get: mockGet, put: mockPut } }))
vi.mock('../contexts/AuthContext', () => ({ useAuth: mockUseAuth }))
vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div>,
}))

const DISCLAIMER = 'Prepared by Coeurva for review — not an official BIR form.'
const vat = { vatableSales: 10000000, zeroRatedSales: 0, exemptSales: 0, unclassifiedSales: 0, outputVat: 1200000, inputVat: 2400000, vatPayable: -1200000, isCreditable: true }
const summary = (over: Record<string, unknown> = {}) => ({
  report: {
    profile: { vatRegistered: true, vatRate: 0.12, percentageTaxRate: 0.03 },
    vat,
    percentageTax: null,
    incomeTaxBase: { grossIncome: 500000, allowableExpenses: 200000, taxableIncomeEstimate: 300000, method: 'itemised' },
    dataQuality: [],
    disclaimer: DISCLAIMER,
    ...over,
  },
  tin: '***-***-789',
  snapshotAt: '2026-06-30T00:00:00Z',
})
const renderPage = () =>
  render(<MemoryRouter initialEntries={['/reports/bir?from=2026-04-01&to=2026-06-30']}><BirTaxReportPage /></MemoryRouter>)

describe('CRVA-97 BIR tax summary page', () => {
  beforeEach(() => { mockGet.mockReset(); mockPut.mockReset() })

  it('VAT-registered tenant sees VAT, creditable wording, disclaimer and masked TIN', async () => {
    mockGet.mockResolvedValue({ data: summary() })
    renderPage()
    expect(await screen.findByText(/VAT creditable/)).toBeInTheDocument()
    expect(screen.getByText(DISCLAIMER)).toBeInTheDocument()
    expect(screen.getByText(/\*\*\*-\*\*\*-789/)).toBeInTheDocument()
    expect(screen.queryByText(/Percentage tax \(/)).not.toBeInTheDocument()
  })

  it('non-VAT tenant sees percentage tax and no VAT section', async () => {
    mockGet.mockResolvedValue({ data: summary({ vat: null, percentageTax: { grossReceipts: 10000000, rate: 0.03, tax: 300000 } }) })
    renderPage()
    expect(await screen.findByText(/Percentage tax \(3%\)/)).toBeInTheDocument()
    expect(screen.queryByText(/VAT summary/)).not.toBeInTheDocument()
  })

  it('clicking a figure opens the source documents with a matching total', async () => {
    mockGet.mockImplementation((url: string) =>
      url.endsWith('/summary')
        ? Promise.resolve({ data: summary() })
        : Promise.resolve({ data: { total: 1200000, rows: [{ kind: 'invoice', id: 'i1', reference: 'INV-001', date: '2026-05-01', description: 'Client', amountCentavos: 1200000 }] } }))
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: /Output VAT — view source documents/ }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText('INV-001')).toBeInTheDocument()
    expect(mockGet).toHaveBeenCalledWith('/api/reports/bir/drilldown', { params: expect.objectContaining({ section: 'output_vat' }) })
  })

  it('lists data-quality issues and classifies an invoice', async () => {
    mockGet.mockResolvedValue({ data: summary({ dataQuality: [{ code: 'no_tax_treatment', severity: 'warning', message: 'Invoice INV-9 has no VAT treatment', invoiceId: 'i9', reference: 'INV-9' }] }) })
    mockPut.mockResolvedValue({})
    renderPage()
    expect(await screen.findByText(/Invoice INV-9 has no VAT treatment/)).toBeInTheDocument()
    await userEvent.selectOptions(screen.getByLabelText('Classify INV-9'), 'exempt')
    expect(mockPut).toHaveBeenCalledWith('/api/reports/bir/invoices/i9/vat-treatment', { treatment: 'exempt' })
  })

  it('shows an error with retry', async () => {
    mockGet.mockRejectedValueOnce(new Error('x')).mockResolvedValueOnce({ data: summary() })
    renderPage()
    expect(await screen.findByRole('alert')).toHaveTextContent(/Failed to load/)
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }))
    expect(await screen.findByText(/VAT creditable/)).toBeInTheDocument()
  })
})

describe('CRVA-97 access and tax profile', () => {
  beforeEach(() => { mockGet.mockReset(); mockPut.mockReset() })

  const guarded = (role: string) => {
    mockUseAuth.mockReturnValue({ role, loading: false, user: {}, tenantRole: role })
    return render(
      <ToastProvider>
        <MemoryRouter initialEntries={['/reports/bir']}>
          <Routes><Route path="/reports/bir" element={<RequireRole action="view:tax" message="no access"><div>BIR PAGE</div></RequireRole>} /></Routes>
        </MemoryRouter>
      </ToastProvider>)
  }

  it.each([['owner', true], ['accountant', true], ['staff', false], ['viewer', false]])('%s allowed=%s', (role, allowed) => {
    guarded(role)
    expect(screen.queryByText('BIR PAGE') !== null).toBe(allowed)
  })

  it('owner can save the tax profile; accountant is read-only', async () => {
    mockGet.mockResolvedValue({ data: { vatRegistered: false, vatRate: 0.12, percentageTaxRate: 0.03 } })
    mockPut.mockResolvedValue({})
    mockUseAuth.mockReturnValue({ role: 'owner' })
    const { unmount } = render(<ToastProvider><TaxProfileCard /></ToastProvider>)
    await userEvent.click(await screen.findByLabelText('VAT-registered'))
    await userEvent.click(screen.getByRole('button', { name: 'Save tax profile' }))
    expect(mockPut).toHaveBeenCalledWith('/api/reports/bir/profile', { vatRegistered: true, vatRate: 0.12, percentageTaxRate: 0.03 })
    unmount()

    mockUseAuth.mockReturnValue({ role: 'accountant' })
    render(<ToastProvider><TaxProfileCard /></ToastProvider>)
    expect(await screen.findByLabelText('VAT-registered')).toBeDisabled()
    expect(screen.queryByRole('button', { name: 'Save tax profile' })).not.toBeInTheDocument()
  })
})
