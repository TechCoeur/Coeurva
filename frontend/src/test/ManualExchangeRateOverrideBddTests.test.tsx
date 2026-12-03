/**
 * Feature: Manual Exchange Rate Override (CRVA-84)
 *
 * Scenario: User overrides the rate on a USD invoice
 *   Given I am creating a USD invoice
 *   When I click "Override rate" and enter 58.50
 *   Then the PHP equivalent updates using 58.50
 *
 * Scenario: Override applies only to that invoice
 *   Given I set a custom rate on one invoice
 *   When I create a new invoice
 *   Then the new invoice uses the live rate
 *
 * "Manual rate labeled in PDF" and "both rates stored" are covered on the
 * backend — see tests/ForeignCurrencyInvoiceBddTests.cs.
 */

import React from 'react'
import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { NewInvoice } from '../pages/invoices/NewInvoice'

const { mockApiPost, mockUseCurrency } = vi.hoisted(() => ({
  mockApiPost: vi.fn(),
  mockUseCurrency: vi.fn(),
}))

vi.mock('../services/apiClient', () => ({
  apiClient: { get: vi.fn(), post: mockApiPost, patch: vi.fn() },
}))
vi.mock('../contexts/CurrencyContext', () => ({ useCurrency: mockUseCurrency }))
vi.mock('../components/invoices/ClientSelector', () => ({
  ClientSelector: ({ onClientSelect }: { onClientSelect: (c: any) => void }) =>
    React.createElement(
      'button',
      { type: 'button', onClick: () => onClientSelect({ id: 'client-1', name: 'Acme' }) },
      'pick client',
    ),
}))
vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => React.createElement('div', null, children),
}))

function renderPage() {
  return render(React.createElement(MemoryRouter, null, React.createElement(NewInvoice)))
}

function fillUsdInvoice() {
  fireEvent.change(screen.getAllByRole('combobox')[0], { target: { value: 'USD' } })
  fireEvent.change(screen.getAllByPlaceholderText('Item description')[0], { target: { value: 'Consulting' } })
  fireEvent.change(document.querySelector('input[name="lines.0.unitPrice"]') as HTMLInputElement, {
    target: { value: '1000' },
  })
}

beforeEach(() => {
  mockApiPost.mockReset()
  mockApiPost.mockResolvedValue({ data: { id: 'inv-1' } })
  mockUseCurrency.mockReturnValue({
    rates: { PHP: 1, USD: 56 },
    loading: false,
    formatCurrency: (centavos: number, currency: string) =>
      `${currency === 'PHP' ? '₱' : '$'}${(centavos / 100).toFixed(2)}`,
    convertToPhp: (c: number) => c,
  })
})

describe('Scenario: User overrides the rate on a USD invoice', () => {
  it('recalculates the PHP equivalent with the custom rate and sends it on save', async () => {
    renderPage()
    fillUsdInvoice()

    fireEvent.click(await screen.findByRole('button', { name: 'Override rate' }))

    const input = screen.getByLabelText('Custom exchange rate') as HTMLInputElement
    expect(input.value).toBe('56.00') // pre-filled with the live rate
    expect(screen.getByText('Custom Rate')).toBeInTheDocument()

    fireEvent.change(input, { target: { value: '58.50' } })
    // (1,000 + 12% VAT) × 58.50
    await waitFor(() => expect(screen.getByText(/PHP equivalent: ₱/)).toHaveTextContent('₱65,520.00'))

    fireEvent.click(screen.getByText('pick client'))
    fireEvent.click(screen.getByRole('button', { name: 'Save Draft' }))

    await waitFor(() => expect(mockApiPost).toHaveBeenCalled())
    expect(mockApiPost.mock.calls[0][1]).toMatchObject({ currency: 'USD', fxRateOverride: 58.5 })
  })

  it('"Reset to live rate" restores the live rate and stops sending an override', async () => {
    renderPage()
    fillUsdInvoice()

    fireEvent.click(await screen.findByRole('button', { name: 'Override rate' }))
    fireEvent.change(screen.getByLabelText('Custom exchange rate'), { target: { value: '58.50' } })
    fireEvent.click(screen.getByRole('button', { name: 'Reset to live rate' }))

    expect(screen.getByText(/1 USD = ₱56\.00 \(live rate\)/)).toBeInTheDocument()

    fireEvent.click(screen.getByText('pick client'))
    fireEvent.click(screen.getByRole('button', { name: 'Save Draft' }))
    await waitFor(() => expect(mockApiPost).toHaveBeenCalled())
    expect(mockApiPost.mock.calls[0][1]).not.toHaveProperty('fxRateOverride')
  })
})

describe('Scenario: Override applies only to that invoice', () => {
  it('a freshly opened New Invoice page uses the live rate', async () => {
    const first = renderPage()
    fillUsdInvoice()
    fireEvent.click(await screen.findByRole('button', { name: 'Override rate' }))
    fireEvent.change(screen.getByLabelText('Custom exchange rate'), { target: { value: '58.50' } })
    first.unmount()

    renderPage()
    fillUsdInvoice()
    expect(await screen.findByText(/1 USD = ₱56\.00 \(live rate\)/)).toBeInTheDocument()
    expect(screen.queryByLabelText('Custom exchange rate')).not.toBeInTheDocument()
  })
})
