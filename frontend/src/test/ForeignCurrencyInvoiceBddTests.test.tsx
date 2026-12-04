/**
 * Feature: Foreign Currency Invoices
 *
 * Scenario: User creates a USD invoice
 *   Given I select "USD" on the New Invoice page
 *   When line items and totals are entered
 *   Then all amounts show in USD ($)
 *   And a PHP equivalent is shown below the total at the current exchange rate
 *
 * Scenario: Payment link accepts the invoice currency
 *   Given a USD invoice has a payment link
 *   When the client opens it
 *   Then the amount displays in USD
 *
 * The "PDF shows both currencies" scenario is covered on the backend — see
 * tests/ForeignCurrencyInvoiceBddTests.cs — since PDF rendering has no
 * frontend surface to exercise here.
 */

import React from 'react'
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { NewInvoice } from '../pages/invoices/NewInvoice'
import { PayInvoicePage } from '../pages/PayInvoicePage'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockApiGet, mockApiPost, mockUseCurrency, mockAxiosGet, mockAxiosPatch } = vi.hoisted(() => ({
  mockApiGet: vi.fn(),
  mockApiPost: vi.fn(),
  mockUseCurrency: vi.fn(),
  mockAxiosGet: vi.fn(),
  mockAxiosPatch: vi.fn(),
}))

vi.mock('../services/apiClient', () => ({
  apiClient: {
    get: mockApiGet,
    post: mockApiPost,
    patch: vi.fn(),
  },
}))

vi.mock('../contexts/CurrencyContext', () => ({
  useCurrency: mockUseCurrency,
}))

vi.mock('../components/invoices/ClientSelector', () => ({
  ClientSelector: () => React.createElement('div', { 'data-testid': 'client-selector' }),
}))

vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) =>
    React.createElement('div', { 'data-testid': 'app-shell' }, children),
}))

vi.mock('axios', () => ({
  default: {
    get: mockAxiosGet,
    patch: mockAxiosPatch,
  },
}))

// ── Helpers ───────────────────────────────────────────────────────────────────

function renderNewInvoice() {
  return render(
    React.createElement(
      MemoryRouter,
      null,
      React.createElement(NewInvoice),
    ),
  )
}

function renderPayInvoicePage(invoiceId: string) {
  return render(
    React.createElement(
      MemoryRouter,
      { initialEntries: [`/pay/${invoiceId}`] },
      React.createElement(
        Routes,
        null,
        React.createElement(Route, { path: '/pay/:id', element: React.createElement(PayInvoicePage) }),
      ),
    ),
  )
}

beforeEach(() => {
  mockApiGet.mockReset()
  mockApiPost.mockReset()
  mockUseCurrency.mockReset()
  mockAxiosGet.mockReset()
  mockAxiosPatch.mockReset()

  mockAxiosPatch.mockResolvedValue({ data: {} })

  // 1 USD = ₱58.50 — matches the live rate the backend would return from
  // GET /api/currency/rates (see CurrencyService.GetLatestRatesAsync)
  mockUseCurrency.mockReturnValue({
    rates: { PHP: 1, USD: 58.5 },
    loading: false,
    formatCurrency: (centavos: number, currency: string) => {
      const amount = centavos / 100
      const symbol = currency === 'USD' ? '$' : currency === 'PHP' ? '₱' : `${currency} `
      return `${symbol}${amount.toFixed(2)}`
    },
    convertToPhp: (centavos: number, currency: string) => Math.round(centavos * (currency === 'USD' ? 58.5 : 1)),
  })
})

// ═════════════════════════════════════════════════════════════════════════
// Scenario: User creates a USD invoice
// ═════════════════════════════════════════════════════════════════════════

describe('Scenario: User creates a USD invoice', () => {
  it('shows all amounts in USD and a PHP equivalent below the total at the current rate', async () => {
    // Given: I am on the New Invoice page
    renderNewInvoice()

    // And: I select "USD" (the currency <select> isn't explicitly associated
    // with its <label> in markup, so target it by role instead of label text —
    // it's the only native <select> the page renders)
    const currencySelect = screen.getAllByRole('combobox')[0] as HTMLSelectElement
    fireEvent.change(currencySelect, { target: { value: 'USD' } })

    // When: a line item is entered
    const descriptionInput = screen.getAllByPlaceholderText('Item description')[0]
    fireEvent.change(descriptionInput, { target: { value: 'Consulting' } })

    const quantityInputs = screen.getAllByDisplayValue('1')
    const unitPriceInput = document.querySelector('input[name="lines.0.unitPrice"]') as HTMLInputElement
    fireEvent.change(unitPriceInput, { target: { value: '1000' } })
    void quantityInputs

    // Then: the row amount and totals all show in USD ($)
    await waitFor(() => {
      const amounts = screen.getAllByText(/^\$/)
      expect(amounts.length).toBeGreaterThan(0)
    })

    // And: a PHP equivalent is shown below the total at the current exchange rate
    await waitFor(() => {
      expect(screen.getByText(/1 USD = ₱58\.50/)).toBeInTheDocument()
      expect(screen.getByText(/PHP equivalent/i)).toBeInTheDocument()
    })
  })

  it('does not show a PHP equivalent line for a PHP invoice', () => {
    // Given: the default currency (PHP) is selected — the New Invoice page
    // defaults to PHP, so no foreign-currency conversion applies
    renderNewInvoice()

    expect(screen.queryByText(/PHP equivalent/i)).not.toBeInTheDocument()
  })
})

// ═════════════════════════════════════════════════════════════════════════
// Scenario: Payment link accepts the invoice currency
// ═════════════════════════════════════════════════════════════════════════

describe('Scenario: Payment link accepts the invoice currency', () => {
  const INVOICE_ID = 'inv-usd-001'

  it('displays the amount in USD when a USD invoice is opened via its payment link', async () => {
    // Given: a USD invoice has a payment link
    mockAxiosGet.mockResolvedValue({
      data: {
        id: INVOICE_ID,
        invoiceNumber: 'INV-2026-0042',
        status: 'sent',
        currency: 'USD',
        amount: 1000,
        dueDate: '2026-08-01T00:00:00Z',
        businessName: 'Acme Corp',
        businessEmail: 'billing@acmecorp.ph',
        fxRateUsed: 58.5,
        fxRateSource: 'live',
        phpEquivalentTotal: 58_500_00,
        gateways: [], // no connected gateway supports USD
      },
    })

    // When: the client opens it
    renderPayInvoicePage(INVOICE_ID)

    // Then: the amount displays in USD
    await waitFor(() => {
      expect(screen.getByText('$1,000.00')).toBeInTheDocument()
    })

    // And: since PayMongo doesn't support USD natively, manual payment instructions show
    expect(screen.getByText(/arrange payment manually/i)).toBeInTheDocument()
    expect(screen.getByText('billing@acmecorp.ph')).toBeInTheDocument()
  })

  it('shows a "Pay now" button (no manual-payment message) for a PHP invoice', async () => {
    mockAxiosGet.mockResolvedValue({
      data: {
        id: INVOICE_ID,
        invoiceNumber: 'INV-2026-0043',
        status: 'sent',
        currency: 'PHP',
        amount: 5000,
        dueDate: null,
        businessName: 'Acme Corp',
        businessEmail: 'billing@acmecorp.ph',
        fxRateUsed: null,
        fxRateSource: null,
        phpEquivalentTotal: null,
        gateways: [{ key: 'hitpay', displayName: 'HitPay' }],
      },
    })

    renderPayInvoicePage(INVOICE_ID)

    await waitFor(() => {
      expect(screen.getByText('Pay now')).toBeInTheDocument()
    })
    expect(screen.queryByText(/arrange payment manually/i)).not.toBeInTheDocument()
  })
})
