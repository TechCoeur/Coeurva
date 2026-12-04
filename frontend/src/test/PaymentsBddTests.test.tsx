/**
 * Features: PayMongo Payment Acceptance (CRVA-77), Payment Links (CRVA-78),
 * Manual Payment Recording (CRVA-80) — UI scenarios.
 * Backend scenarios (webhook, journals, balances) live in tests/PaymentsBddTests.cs.
 */

import React from 'react'
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { PayInvoice } from '../pages/pay/PayInvoice'
import { PaymentSuccess } from '../pages/pay/PaymentSuccess'
import { InvoiceDetail } from '../pages/invoices/InvoiceDetail'
import { RecordPaymentSlideOver } from '../components/invoices/RecordPaymentSlideOver'

const { mockAxiosGet, mockAxiosPost, mockAxiosPatch, mockApiGet, mockApiPost, mockCreateMethod, mockCan } = vi.hoisted(() => ({
  mockAxiosGet: vi.fn(),
  mockAxiosPost: vi.fn(),
  mockAxiosPatch: vi.fn(),
  mockApiGet: vi.fn(),
  mockApiPost: vi.fn(),
  mockCreateMethod: vi.fn(),
  mockCan: vi.fn(),
}))

vi.mock('axios', () => ({ default: { get: mockAxiosGet, post: mockAxiosPost, patch: mockAxiosPatch } }))
vi.mock('../services/apiClient', () => ({ apiClient: { get: mockApiGet, post: mockApiPost, patch: vi.fn() } }))
vi.mock('../services/payMongoClient', () => ({ createPaymentMethod: mockCreateMethod }))
vi.mock('../hooks/usePermissions', () => ({ usePermissions: () => ({ can: mockCan }) }))
vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => React.createElement('div', null, children),
}))

const INVOICE_ID = '11111111-1111-1111-1111-111111111111'

const summary = (over: Record<string, unknown> = {}) => ({
  id: INVOICE_ID,
  invoiceNumber: 'INV-2026-0001',
  status: 'sent',
  currency: 'PHP',
  amount: 5000,
  outstandingBalance: 5000,
  dueDate: '2026-08-01T00:00:00Z',
  businessName: 'Acme Corp',
  logoUrl: null,
  clientName: 'Juan Dela Cruz',
  businessEmail: 'billing@acme.ph',
  fxRateUsed: null,
  fxRateSource: null,
  phpEquivalentTotal: null,
  daysPastDue: null,
  ...over,
})

function renderPay(path = `/pay/${INVOICE_ID}`) {
  return render(
    <MemoryRouter initialEntries={[path]}>
      <Routes>
        <Route path="/pay/:invoiceId" element={<PayInvoice />} />
        <Route path="/pay/:invoiceId/success" element={<PaymentSuccess />} />
        <Route path="/404" element={<div>not-found-page</div>} />
      </Routes>
    </MemoryRouter>,
  )
}

function withQuery(ui: React.ReactElement, path = '/') {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter initialEntries={[path]}>{ui}</MemoryRouter>
    </QueryClientProvider>,
  )
}

beforeEach(() => {
  vi.resetAllMocks()
  mockAxiosPatch.mockResolvedValue({ data: {} })
  mockCan.mockReturnValue(true)
  Object.assign(navigator, { clipboard: { writeText: vi.fn().mockResolvedValue(undefined) } })
})

// ─── CRVA-77 ─────────────────────────────────────────────────────────────────

describe('Feature: PayMongo Payment Acceptance', () => {
  it('Scenario: payment page shows all supported methods', async () => {
    mockAxiosGet.mockResolvedValue({ data: summary() })
    renderPay()

    await screen.findByText('Pay now')
    for (const label of ['GCash', 'Maya', 'Credit/Debit Card', 'Bank Transfer']) {
      expect(screen.getByRole('tab', { name: label })).toBeInTheDocument()
    }
    expect(screen.getByText('Juan Dela Cruz', { exact: false })).toBeInTheDocument()
  })

  it('Scenario: client pays via GCash — redirected to the GCash authorization page', async () => {
    mockAxiosGet.mockResolvedValue({ data: summary() })
    mockAxiosPost
      .mockResolvedValueOnce({ data: { clientKey: 'ck', intentId: 'pi_1' } })
      .mockResolvedValueOnce({ data: { status: 'awaiting_next_action', nextAction: 'https://gcash.test/auth' } })
    mockCreateMethod.mockResolvedValue('pm_1')
    const original = window.location
    Object.defineProperty(window, 'location', { value: { ...original, href: '', origin: 'http://localhost' }, writable: true })

    renderPay()
    fireEvent.click(await screen.findByText('Pay now'))

    await waitFor(() => expect(window.location.href).toBe('https://gcash.test/auth'))
    expect(mockCreateMethod).toHaveBeenCalledWith('gcash')
    expect(mockAxiosPost.mock.calls[0][0]).toContain(`/api/pay/${INVOICE_ID}/intent`)
    Object.defineProperty(window, 'location', { value: original, writable: true })
  })

  it('Scenario: failed payment shows an error and leaves the invoice payable', async () => {
    mockAxiosGet.mockResolvedValue({ data: summary() })
    mockAxiosPost.mockRejectedValue(new Error('declined'))

    renderPay()
    fireEvent.click(await screen.findByText('Pay now'))

    expect(await screen.findByText('Payment was not completed. Please try again.')).toBeInTheDocument()
    expect(screen.getByText('Pay now')).toBeInTheDocument()
  })

  it('Scenario: a successful return from the provider redirects to the thank-you page', async () => {
    mockAxiosGet
      .mockResolvedValueOnce({ data: summary() })
      .mockResolvedValueOnce({ data: { status: 'succeeded' } })

    renderPay(`/pay/${INVOICE_ID}?payment_intent_id=pi_1`)

    expect(await screen.findByText('Payment received! Thank you.')).toBeInTheDocument()
  })

  it('Scenario: a failed return from the provider shows the failure message', async () => {
    mockAxiosGet
      .mockResolvedValueOnce({ data: summary() })
      .mockResolvedValueOnce({ data: { status: 'awaiting_payment_method' } })

    renderPay(`/pay/${INVOICE_ID}?payment_intent_id=pi_1`)

    expect(await screen.findByText('Payment was not completed. Please try again.')).toBeInTheDocument()
  })
})

// ─── CRVA-78 ─────────────────────────────────────────────────────────────────

describe('Feature: Payment Links', () => {
  it('Scenario: paid invoice link shows "Already Paid" with no payment form', async () => {
    mockAxiosGet.mockResolvedValue({ data: summary({ status: 'paid' }) })
    renderPay()

    expect(await screen.findByText('This invoice has already been paid. Thank you!')).toBeInTheDocument()
    expect(screen.queryByText('Pay now')).not.toBeInTheDocument()
    expect(screen.queryByRole('tab')).not.toBeInTheDocument()
  })

  it('Guard: cancelled invoice is no longer active', async () => {
    mockAxiosGet.mockResolvedValue({ data: summary({ status: 'cancelled' }) })
    renderPay()
    expect(await screen.findByText('This invoice is no longer active.')).toBeInTheDocument()
    expect(screen.queryByText('Pay now')).not.toBeInTheDocument()
  })

  it('Guard: overdue invoice keeps the payment form and shows a red banner', async () => {
    mockAxiosGet.mockResolvedValue({ data: summary({ status: 'overdue', daysPastDue: 12 }) })
    renderPay()
    expect(await screen.findByText('OVERDUE — 12 days past due')).toBeInTheDocument()
    expect(screen.getByText('Pay now')).toBeInTheDocument()
  })

  it('Guard: unknown invoice redirects to /404', async () => {
    mockAxiosGet.mockRejectedValue({ response: { status: 404 } })
    renderPay()
    expect(await screen.findByText('not-found-page')).toBeInTheDocument()
  })

  const detail = (status: string) => ({
    id: INVOICE_ID, invoiceNumber: 'INV-2026-0001', clientId: 'c', clientName: 'Juan', status, currency: 'PHP',
    subtotal: 5000, taxRate: 0, taxAmount: 0, discountAmount: 0, amount: 5000, issuedDate: '2026-07-01T00:00:00Z',
    dueDate: null, notes: null, lines: [], createdAt: '', updatedAt: '', amountPaid: 0, outstandingBalance: 5000,
  })

  function renderDetail(status: string) {
    mockApiGet.mockImplementation((url: string) =>
      Promise.resolve({ data: url.endsWith('/payments') ? [] : detail(status) }))
    return withQuery(
      <Routes><Route path="/invoices/:id" element={<InvoiceDetail />} /></Routes>,
      `/invoices/${INVOICE_ID}`,
    )
  }

  it('Scenario: payment link shown on a sent invoice, with a Copy Link button that copies it', async () => {
    renderDetail('sent')

    const link = `${window.location.origin}/pay/${INVOICE_ID}`
    expect(await screen.findByText(link)).toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Copy Link' }))
    await waitFor(() => expect(navigator.clipboard.writeText).toHaveBeenCalledWith(link))
    expect(await screen.findByRole('button', { name: 'Copied!' })).toBeInTheDocument()
  })

  it('Guard: draft invoices have no payment link', async () => {
    renderDetail('draft')
    await screen.findByText('Payment history')
    expect(screen.queryByText('Payment link')).not.toBeInTheDocument()
  })
})

// ─── CRVA-80 ─────────────────────────────────────────────────────────────────

describe('Feature: Manual Payment Recording', () => {
  const open = (outstanding = 10000) =>
    withQuery(
      <RecordPaymentSlideOver invoiceId={INVOICE_ID} invoiceNumber="INV-2026-0001" currency="PHP"
        outstandingBalance={outstanding} onClose={vi.fn()} />,
    )

  it('Scenario: amount is pre-filled with the outstanding balance and date defaults to today', () => {
    open(5000)
    expect((screen.getByLabelText(/Amount/) as HTMLInputElement).value).toBe('5000')
    expect((screen.getByLabelText('Payment date') as HTMLInputElement).value).toBe(new Date().toISOString().slice(0, 10))
  })

  it('Scenario: user records a partial payment', async () => {
    mockApiPost.mockResolvedValue({ data: {} })
    open(10000)

    fireEvent.change(screen.getByLabelText(/Amount/), { target: { value: '5000' } })
    fireEvent.click(screen.getByRole('button', { name: 'Record payment' }))

    await waitFor(() => expect(mockApiPost).toHaveBeenCalled())
    expect(mockApiPost.mock.calls[0][0]).toBe(`/invoices/${INVOICE_ID}/payments`)
    expect(mockApiPost.mock.calls[0][1]).toMatchObject({ amount: 5000, method: 'cash' })
  })

  it('Scenario: cheque payment requires and sends the reference number', async () => {
    mockApiPost.mockResolvedValue({ data: {} })
    open(5000)

    fireEvent.change(screen.getByLabelText('Method'), { target: { value: 'cheque' } })
    fireEvent.click(screen.getByRole('button', { name: 'Record payment' }))
    expect(await screen.findByText('Reference number is required for cheque payments')).toBeInTheDocument()
    expect(mockApiPost).not.toHaveBeenCalled()

    fireEvent.change(screen.getByLabelText('Cheque reference number'), { target: { value: 'CHK-20260601' } })
    fireEvent.click(screen.getByRole('button', { name: 'Record payment' }))

    await waitFor(() => expect(mockApiPost).toHaveBeenCalled())
    expect(mockApiPost.mock.calls[0][1]).toMatchObject({ method: 'cheque', referenceNumber: 'CHK-20260601' })
  })

  it('Validation: an amount above the outstanding balance is rejected client-side', async () => {
    open(1000)
    fireEvent.change(screen.getByLabelText(/Amount/), { target: { value: '1500' } })
    fireEvent.click(screen.getByRole('button', { name: 'Record payment' }))

    expect(await screen.findByText(/cannot exceed the outstanding balance/i)).toBeInTheDocument()
    expect(mockApiPost).not.toHaveBeenCalled()
  })
})
