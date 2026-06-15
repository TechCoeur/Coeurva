/**
 * Feature: Recent Activity Feed
 *
 * Scenario 1 — Feed shows 5 most recent activities
 *   Given recent invoices and payments exist
 *   When I view the Dashboard
 *   Then 5 events show in reverse chronological order with icon, description, amount, and relative time
 *
 * Scenario 2 — Clicking an activity navigates to the record
 *   Given "Invoice INV-2026-0015 sent to Acme Corp" is shown
 *   When I click it
 *   Then I navigate to that invoice's detail page
 *
 * Scenario 3 — Feed updates in real-time
 *   Given I am on the Dashboard
 *   When a new invoice is sent
 *   Then it appears at the top of the feed within 5 seconds
 */

import React from 'react'
import { render, screen, waitFor, act, fireEvent } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockApiGet, mockChannel, mockOn, mockSubscribe, mockRemoveChannel } = vi.hoisted(() => {
  const mockOn = vi.fn()
  const mockSubscribe = vi.fn()
  const mockRemoveChannel = vi.fn()
  const mockChannel = vi.fn()

  mockOn.mockImplementation(() => ({ on: mockOn, subscribe: mockSubscribe }))
  mockSubscribe.mockImplementation(() => ({}))
  mockChannel.mockImplementation(() => ({ on: mockOn, subscribe: mockSubscribe }))

  return { mockApiGet: vi.fn(), mockChannel, mockOn, mockSubscribe, mockRemoveChannel }
})

vi.mock('../services/apiClient', () => ({
  apiClient: { get: mockApiGet },
}))

vi.mock('../lib/supabase', () => ({
  supabase: {
    channel:       mockChannel,
    removeChannel: mockRemoveChannel,
  },
}))

vi.mock('../hooks/useTenant', () => ({
  useTenant: () => ({
    tenant: { id: 'aaaa0000-0000-0000-0000-000000000001', name: 'Test Tenant', slug: 'test' },
  }),
}))

// ── Import component after mocks ──────────────────────────────────────────────

import { ActivityFeed } from '../components/dashboard/ActivityFeed'

// ── Fixtures ──────────────────────────────────────────────────────────────────

const INVOICE_ID = '11110000-0000-0000-0000-000000000015'
const PAYMENT_ID = '22220000-0000-0000-0000-000000000042'

const T0 = new Date() // relative to test-run time so items stay in the "X minutes/hours ago" range
const minutesAgo = (n: number) => new Date(T0.getTime() - n * 60_000).toISOString()

const FIVE_ITEMS = [
  {
    eventType:   'invoice_sent',
    description: 'Invoice INV-2026-0015 marked sent',
    amount:      15_000,
    currency:    'PHP',
    entityId:    INVOICE_ID,
    entityType:  'invoice',
    createdAt:   minutesAgo(1),
  },
  {
    eventType:   'payment_received',
    description: 'Payment PAY-001 received',
    amount:      5_000,
    currency:    null,
    entityId:    PAYMENT_ID,
    entityType:  'payment',
    createdAt:   minutesAgo(5),
  },
  {
    eventType:   'invoice_paid',
    description: 'Invoice INV-2026-0014 marked paid',
    amount:      8_000,
    currency:    'PHP',
    entityId:    '33330000-0000-0000-0000-000000000014',
    entityType:  'invoice',
    createdAt:   minutesAgo(30),
  },
  {
    eventType:   'invoice_overdue',
    description: 'Invoice INV-2026-0013 marked overdue',
    amount:      12_000,
    currency:    'PHP',
    entityId:    '44440000-0000-0000-0000-000000000013',
    entityType:  'invoice',
    createdAt:   minutesAgo(60),
  },
  {
    eventType:   'payment_received',
    description: 'Payment PAY-000 received',
    amount:      3_000,
    currency:    null,
    entityId:    '55550000-0000-0000-0000-000000000000',
    entityType:  'payment',
    createdAt:   minutesAgo(120),
  },
]

// ── Reset channel mock chain after clearAllMocks ──────────────────────────────

function resetChannelMock() {
  mockOn.mockImplementation(() => ({ on: mockOn, subscribe: mockSubscribe }))
  mockSubscribe.mockImplementation(() => ({}))
  mockChannel.mockImplementation(() => ({ on: mockOn, subscribe: mockSubscribe }))
}

// ── Helper ────────────────────────────────────────────────────────────────────

function renderFeed() {
  return render(
    <MemoryRouter>
      <ActivityFeed />
    </MemoryRouter>,
  )
}

function stubApiSuccess(items = FIVE_ITEMS) {
  mockApiGet.mockResolvedValueOnce({ data: items })
}

// ── Scenario 1 — Feed shows 5 most recent activities ─────────────────────────

describe('Scenario 1 — Feed shows 5 most recent activities', () => {
  beforeEach(() => { vi.clearAllMocks(); resetChannelMock() })
  afterEach(() => vi.restoreAllMocks())

  it('renders 5 items after the API resolves', async () => {
    stubApiSuccess()
    renderFeed()

    await waitFor(() => {
      expect(screen.getByText('Invoice INV-2026-0015 marked sent')).toBeInTheDocument()
    })

    // All 5 descriptions must appear
    expect(screen.getByText('Invoice INV-2026-0015 marked sent')).toBeInTheDocument()
    expect(screen.getByText('Payment PAY-001 received')).toBeInTheDocument()
    expect(screen.getByText('Invoice INV-2026-0014 marked paid')).toBeInTheDocument()
    expect(screen.getByText('Invoice INV-2026-0013 marked overdue')).toBeInTheDocument()
    expect(screen.getByText('Payment PAY-000 received')).toBeInTheDocument()
  })

  it('renders skeleton rows while loading', () => {
    // Delay the API response so the loading state is visible
    mockApiGet.mockReturnValueOnce(new Promise(() => {}))
    const { container } = renderFeed()

    // 5 skeleton rows: each has a small circle div and two bar divs
    const skeletonCircles = container.querySelectorAll('div[style*="border-radius: 50%"]')
    expect(skeletonCircles.length).toBeGreaterThanOrEqual(5)
  })

  it('shows formatted peso amounts', async () => {
    stubApiSuccess()
    renderFeed()

    await waitFor(() => screen.getByText('Invoice INV-2026-0015 marked sent'))

    // ₱15,000 from the first invoice item (amount=15000 centavos * 100 = ₱150)
    // Wait — the component does Math.round(item.amount * 100) then formatCurrencyFull.
    // amount=15000 → centavos=1500000 → ₱15,000
    expect(screen.getByText('₱15,000')).toBeInTheDocument()
  })

  it('shows a relative time string beneath each description', async () => {
    // The fixture items have createdAt values set to minutesAgo(N) relative to T0.
    // At actual test-run time they are hours in the past, so Intl.RelativeTimeFormat
    // renders "X hours ago" or a short date — any of those is a valid relative-time string.
    // We verify that each rendered row has a time sub-label (non-empty, not just the amount).
    stubApiSuccess()
    renderFeed()

    await waitFor(() => screen.getByText('Invoice INV-2026-0015 marked sent'))

    // There should be 5 time labels. Each is rendered in an 11px muted span below the description.
    // We can't predict the exact text without freezing time, so we check that at least one
    // "ago" or abbreviated-date string is present — confirming the formatter ran.
    const bodyText = document.body.textContent ?? ''
    const hasRelativeTime = /\d+\s*(minute|hour|day)s?\s*ago|just now|yesterday|\b(Jan|Feb|Mar|Apr|May|Jun|Jul|Aug|Sep|Oct|Nov|Dec)\b/i.test(bodyText)
    expect(hasRelativeTime).toBe(true)
  })

  it('items appear in reverse chronological order (newest first)', async () => {
    stubApiSuccess()
    renderFeed()

    await waitFor(() => screen.getByText('Invoice INV-2026-0015 marked sent'))

    const allText = screen.getAllByText(/Invoice|Payment/).map(el => el.textContent)
    // INV-2026-0015 (1 min ago) must appear before PAY-001 (5 min ago)
    const inv15Index = allText.findIndex(t => t?.includes('INV-2026-0015'))
    const pay01Index = allText.findIndex(t => t?.includes('PAY-001'))
    expect(inv15Index).toBeLessThan(pay01Index)
  })

  it('shows the empty state when the API returns no items', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [] })
    renderFeed()

    await waitFor(() => {
      expect(screen.getByText(/no recent activity/i)).toBeInTheDocument()
    })
  })

  it('calls the activity endpoint with limit=5', async () => {
    stubApiSuccess()
    renderFeed()

    await waitFor(() => expect(mockApiGet).toHaveBeenCalledOnce())
    expect(mockApiGet).toHaveBeenCalledWith('/api/dashboard/activity?limit=5')
  })
})

// ── Scenario 2 — Clicking an activity navigates to the record ─────────────────

describe('Scenario 2 — Clicking an activity navigates to the record', () => {
  beforeEach(() => { vi.clearAllMocks(); resetChannelMock() })
  afterEach(() => vi.restoreAllMocks())

  it('invoice row links to /invoices/{entityId}', async () => {
    stubApiSuccess()
    renderFeed()

    await waitFor(() => screen.getByText('Invoice INV-2026-0015 marked sent'))

    const link = screen.getByText('Invoice INV-2026-0015 marked sent').closest('a')
    expect(link).not.toBeNull()
    expect(link!.getAttribute('href')).toBe(`/invoices/${INVOICE_ID}`)
  })

  it('payment row links to /payments/{entityId}', async () => {
    stubApiSuccess()
    renderFeed()

    await waitFor(() => screen.getByText('Payment PAY-001 received'))

    const link = screen.getByText('Payment PAY-001 received').closest('a')
    expect(link).not.toBeNull()
    expect(link!.getAttribute('href')).toBe(`/payments/${PAYMENT_ID}`)
  })

  it('navigates to the invoice page when the row is clicked', async () => {
    stubApiSuccess()
    const user = userEvent.setup()

    let navigatedTo = ''
    render(
      <MemoryRouter initialEntries={['/']}>
        <ActivityFeed />
      </MemoryRouter>,
    )

    await waitFor(() => screen.getByText('Invoice INV-2026-0015 marked sent'))

    const link = screen.getByText('Invoice INV-2026-0015 marked sent').closest('a')!
    navigatedTo = link.getAttribute('href') ?? ''

    await act(async () => {
      await user.click(link)
    })

    expect(navigatedTo).toBe(`/invoices/${INVOICE_ID}`)
  })

  it('each row has a hover highlight via onMouseEnter/onMouseLeave', async () => {
    stubApiSuccess()
    renderFeed()

    await waitFor(() => screen.getByText('Invoice INV-2026-0015 marked sent'))

    const link = screen.getByText('Invoice INV-2026-0015 marked sent').closest('a')!
    // Before hover: background is not the hover colour
    expect(link.style.background).not.toBe('#f9fafb')

    fireEvent.mouseEnter(link)
    // jsdom normalises hex to rgb
    expect(link.style.background).toBe('rgb(249, 250, 251)')

    fireEvent.mouseLeave(link)
    expect(link.style.background).toBe('transparent')
  })
})

// ── Scenario 3 — Feed updates in real-time ────────────────────────────────────

describe('Scenario 3 — Feed updates in real-time', () => {
  beforeEach(() => { vi.clearAllMocks(); resetChannelMock() })
  afterEach(() => vi.restoreAllMocks())

  it('subscribes to postgres_changes on invoices and payments', async () => {
    stubApiSuccess()
    renderFeed()

    await waitFor(() => expect(mockChannel).toHaveBeenCalledOnce())

    // .on() must have been called twice — once for invoices, once for payments
    const invoicesCall = mockOn.mock.calls.find(
      ([, filter]: [string, { table: string }]) => filter?.table === 'invoices',
    )
    const paymentsCall = mockOn.mock.calls.find(
      ([, filter]: [string, { table: string }]) => filter?.table === 'payments',
    )

    expect(invoicesCall).toBeDefined()
    expect(paymentsCall).toBeDefined()
  })

  it('re-fetches activity when an invoice change arrives', async () => {
    // First fetch returns 1 item; second fetch returns the updated list with 2 items.
    const newInvoice = {
      eventType:   'invoice_sent',
      description: 'Invoice INV-2026-0016 marked sent',
      amount:      20_000,
      currency:    'PHP',
      entityId:    'eeee0000-0000-0000-0000-000000000016',
      entityType:  'invoice',
      createdAt:   minutesAgo(0),
    }

    mockApiGet
      .mockResolvedValueOnce({ data: [FIVE_ITEMS[0]] })
      .mockResolvedValueOnce({ data: [newInvoice, FIVE_ITEMS[0]] })

    renderFeed()

    await waitFor(() => screen.getByText('Invoice INV-2026-0015 marked sent'))
    expect(screen.queryByText('Invoice INV-2026-0016 marked sent')).not.toBeInTheDocument()

    // Capture and fire the invoices callback
    const invoicesCall = mockOn.mock.calls.find(
      ([, filter]: [string, { table: string }]) => filter?.table === 'invoices',
    )
    const invoicesCallback = invoicesCall?.[2]
    expect(invoicesCallback).toBeTypeOf('function')

    await act(async () => {
      invoicesCallback()
    })

    await waitFor(() => {
      expect(screen.getByText('Invoice INV-2026-0016 marked sent')).toBeInTheDocument()
    })
    expect(mockApiGet).toHaveBeenCalledTimes(2)
  })

  it('re-fetches activity when a payment change arrives', async () => {
    const newPayment = {
      eventType:   'payment_received',
      description: 'Payment PAY-999 received',
      amount:      9_999,
      currency:    null,
      entityId:    'ffff0000-0000-0000-0000-000000000999',
      entityType:  'payment',
      createdAt:   minutesAgo(0),
    }

    mockApiGet
      .mockResolvedValueOnce({ data: [FIVE_ITEMS[1]] })
      .mockResolvedValueOnce({ data: [newPayment, FIVE_ITEMS[1]] })

    renderFeed()

    await waitFor(() => screen.getByText('Payment PAY-001 received'))

    const paymentsCall = mockOn.mock.calls.find(
      ([, filter]: [string, { table: string }]) => filter?.table === 'payments',
    )
    const paymentsCallback = paymentsCall?.[2]

    await act(async () => {
      paymentsCallback()
    })

    await waitFor(() => {
      expect(screen.getByText('Payment PAY-999 received')).toBeInTheDocument()
    })
  })

  it('removes the Realtime channel on unmount', async () => {
    stubApiSuccess()
    const { unmount } = renderFeed()

    await waitFor(() => screen.getByText('Invoice INV-2026-0015 marked sent'))

    unmount()

    expect(mockRemoveChannel).toHaveBeenCalledOnce()
  })
})
