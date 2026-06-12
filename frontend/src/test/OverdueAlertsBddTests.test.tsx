/**
 * Feature: Overdue Alerts
 *
 * Scenario 1 — Overdue invoices listed on dashboard
 *   Given I have 3 overdue invoices
 *   When I view the Dashboard
 *   Then all 3 appear sorted by most overdue first with client, invoice number, amount, and days overdue
 *
 * Scenario 2 — One-click send reminder from dashboard
 *   Given "Acme Corp" shows in overdue alerts
 *   When I click "Send Reminder"
 *   Then a reminder email is sent and the button changes to "Reminder Sent ✓"
 *
 * Scenario 3 — No overdue shows positive state
 *   Given all invoices are paid or current
 *   Then the section shows "All invoices are up to date"
 */

import React from 'react'
import { render, screen, waitFor, act } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockApiGet, mockApiPost } = vi.hoisted(() => ({
  mockApiGet:  vi.fn(),
  mockApiPost: vi.fn(),
}))

vi.mock('../services/apiClient', () => ({
  apiClient: {
    get:  mockApiGet,
    post: mockApiPost,
  },
}))

// ── Import component after mocks ──────────────────────────────────────────────

import { OverdueAlerts } from '../components/dashboard/OverdueAlerts'

// ── Fixtures ──────────────────────────────────────────────────────────────────

const ID_ACME   = 'aaaa0001-0000-0000-0000-000000000001'
const ID_GLOBE  = 'aaaa0002-0000-0000-0000-000000000002'
const ID_SANTOS = 'aaaa0003-0000-0000-0000-000000000003'

// Sorted oldest-due first (most overdue = most days overdue)
const THREE_OVERDUE = [
  {
    invoiceId:    ID_ACME,
    invoiceNumber: 'INV-2026-0010',
    clientName:   'Acme Corp',
    amount:       50_000,
    currency:     'PHP',
    dueDate:      '2026-04-01T00:00:00Z',
    daysOverdue:  72,
  },
  {
    invoiceId:    ID_GLOBE,
    invoiceNumber: 'INV-2026-0018',
    clientName:   'Globe Digital',
    amount:       12_500,
    currency:     'PHP',
    dueDate:      '2026-05-15T00:00:00Z',
    daysOverdue:  28,
  },
  {
    invoiceId:    ID_SANTOS,
    invoiceNumber: 'INV-2026-0021',
    clientName:   null,
    amount:       8_000,
    currency:     'PHP',
    dueDate:      '2026-06-01T00:00:00Z',
    daysOverdue:  11,
  },
]

// ── Helper ────────────────────────────────────────────────────────────────────

function renderAlerts(onCountChange?: (n: number) => void) {
  return render(
    <MemoryRouter>
      <OverdueAlerts onCountChange={onCountChange} />
    </MemoryRouter>,
  )
}

// ── Scenario 1 — Overdue invoices listed on dashboard ────────────────────────

describe('Scenario 1 — Overdue invoices listed on dashboard', () => {
  beforeEach(() => vi.clearAllMocks())
  afterEach(() => vi.restoreAllMocks())

  it('shows all 3 overdue clients after the API resolves', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => expect(screen.getByText('Acme Corp')).toBeInTheDocument())
    expect(screen.getByText('Globe Digital')).toBeInTheDocument()
    expect(screen.getByText('Unknown client')).toBeInTheDocument()
  })

  it('displays each invoice number', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => screen.getByText('INV-2026-0010'))
    expect(screen.getByText('INV-2026-0018')).toBeInTheDocument()
    expect(screen.getByText('INV-2026-0021')).toBeInTheDocument()
  })

  it('displays the outstanding amount for each invoice', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => screen.getByText('Acme Corp'))
    expect(screen.getByText('PHP 50,000.00')).toBeInTheDocument()
    expect(screen.getByText('PHP 12,500.00')).toBeInTheDocument()
    expect(screen.getByText('PHP 8,000.00')).toBeInTheDocument()
  })

  it('shows days-overdue pill badges', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => screen.getByText('72d overdue'))
    expect(screen.getByText('28d overdue')).toBeInTheDocument()
    expect(screen.getByText('11d overdue')).toBeInTheDocument()
  })

  it('items appear sorted by most overdue first (72d before 28d before 11d)', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => screen.getByText('72d overdue'))

    const badges = screen.getAllByText(/\d+d overdue/)
    expect(badges[0].textContent).toBe('72d overdue')
    expect(badges[1].textContent).toBe('28d overdue')
    expect(badges[2].textContent).toBe('11d overdue')
  })

  it('client name links to the invoice detail page', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => screen.getByText('Acme Corp'))

    const link = screen.getByText('Acme Corp').closest('a')
    expect(link).not.toBeNull()
    expect(link!.getAttribute('href')).toBe(`/invoices/${ID_ACME}`)
  })

  it('invoice number links to the invoice detail page', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => screen.getByText('INV-2026-0018'))

    const link = screen.getByText('INV-2026-0018').closest('a')
    expect(link).not.toBeNull()
    expect(link!.getAttribute('href')).toBe(`/invoices/${ID_GLOBE}`)
  })

  it('calls GET /api/dashboard/overdue on mount', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => expect(mockApiGet).toHaveBeenCalledOnce())
    expect(mockApiGet).toHaveBeenCalledWith('/api/dashboard/overdue')
  })

  it('shows skeleton rows while loading', () => {
    mockApiGet.mockReturnValueOnce(new Promise(() => {})) // never resolves
    const { container } = renderAlerts()

    // jsdom normalises #e5e7eb to rgb(229,231,235) — match on the rgb value
    const skeletonBars = container.querySelectorAll('div[style*="rgb(229, 231, 235)"]')
    expect(skeletonBars.length).toBeGreaterThanOrEqual(3)
  })

  it('fires onCountChange with 3 once the data arrives', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    const onCountChange = vi.fn()
    renderAlerts(onCountChange)

    await waitFor(() => expect(onCountChange).toHaveBeenCalledWith(3))
  })

  it('shows a summary badge "3 overdue" in the card header', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => screen.getByText('3 overdue'))
    expect(screen.getByText('3 overdue')).toBeInTheDocument()
  })
})

// ── Scenario 2 — One-click send reminder from dashboard ──────────────────────

describe('Scenario 2 — One-click send reminder from dashboard', () => {
  beforeEach(() => vi.clearAllMocks())
  afterEach(() => vi.restoreAllMocks())

  it('each overdue item has a "Send Reminder" button', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    renderAlerts()

    await waitFor(() => screen.getAllByRole('button', { name: /send reminder/i }))
    const buttons = screen.getAllByRole('button', { name: /send reminder/i })
    expect(buttons).toHaveLength(3)
  })

  it('calls POST /api/invoices/{id}/send-reminder when "Send Reminder" is clicked', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    mockApiPost.mockResolvedValueOnce({ data: { sent: true } })

    const user = userEvent.setup()
    renderAlerts()

    const buttons = await screen.findAllByRole('button', { name: /send reminder/i })
    await user.click(buttons[0])

    expect(mockApiPost).toHaveBeenCalledWith(`/invoices/${ID_ACME}/send-reminder`)
  })

  it('button shows a loading spinner while the POST is in-flight', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [THREE_OVERDUE[0]] })
    let resolvePost!: () => void
    mockApiPost.mockReturnValueOnce(
      new Promise<{ data: { sent: boolean } }>((res) => {
        resolvePost = () => res({ data: { sent: true } })
      })
    )

    const user = userEvent.setup()
    renderAlerts()

    const button = await screen.findByRole('button', { name: /send reminder/i })
    await user.click(button)

    // Button is now disabled and shows "Sending…"
    expect(button).toBeDisabled()
    expect(button).toHaveTextContent(/sending/i)

    // Clean up — resolve promise so no pending state warning
    await act(async () => { resolvePost() })
  })

  it('button changes to "Sent ✓" after a successful POST', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [THREE_OVERDUE[0]] })
    mockApiPost.mockResolvedValueOnce({ data: { sent: true } })

    const user = userEvent.setup()
    renderAlerts()

    const button = await screen.findByRole('button', { name: /send reminder/i })
    await user.click(button)

    await waitFor(() => expect(button).toHaveTextContent(/sent/i))
    expect(button).toBeDisabled()
  })

  it('"Sent ✓" button is green-tinted (background contains f0fdf4)', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [THREE_OVERDUE[0]] })
    mockApiPost.mockResolvedValueOnce({ data: { sent: true } })

    const user = userEvent.setup()
    renderAlerts()

    const button = await screen.findByRole('button', { name: /send reminder/i })
    await user.click(button)

    await waitFor(() => expect(button).toHaveTextContent(/sent/i))
    // jsdom normalises #f0fdf4 → rgb(240, 253, 244)
    expect(button.style.background).toBe('rgb(240, 253, 244)')
  })

  it('"Sent ✓" state is session-local — reloading the component resets it', async () => {
    mockApiGet.mockResolvedValue({ data: [THREE_OVERDUE[0]] })
    mockApiPost.mockResolvedValue({ data: { sent: true } })

    const user = userEvent.setup()
    const { unmount } = renderAlerts()

    const button = await screen.findByRole('button', { name: /send reminder/i })
    await user.click(button)
    await waitFor(() => expect(button).toHaveTextContent(/sent/i))

    // Remount the component (simulates a page refresh)
    unmount()
    renderAlerts()

    // Fresh render: button should say "Send Reminder" again
    await waitFor(() =>
      expect(screen.getByRole('button', { name: /send reminder/i })).toBeInTheDocument()
    )
  })

  it('only the clicked row transitions to "Sent ✓" — others stay enabled', async () => {
    mockApiGet.mockResolvedValueOnce({ data: THREE_OVERDUE })
    mockApiPost.mockResolvedValueOnce({ data: { sent: true } })

    const user = userEvent.setup()
    renderAlerts()

    const buttons = await screen.findAllByRole('button', { name: /send reminder/i })
    await user.click(buttons[0])

    await waitFor(() => expect(buttons[0]).toHaveTextContent(/sent/i))

    // The other two buttons must still say "Send Reminder" and be enabled
    expect(buttons[1]).toHaveTextContent(/send reminder/i)
    expect(buttons[1]).not.toBeDisabled()
    expect(buttons[2]).toHaveTextContent(/send reminder/i)
    expect(buttons[2]).not.toBeDisabled()
  })
})

// ── Scenario 3 — No overdue shows positive state ─────────────────────────────

describe('Scenario 3 — No overdue shows positive state', () => {
  beforeEach(() => vi.clearAllMocks())
  afterEach(() => vi.restoreAllMocks())

  it('shows the "All invoices are up to date" message when the list is empty', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [] })
    renderAlerts()

    await waitFor(() =>
      expect(screen.getByText('All invoices are up to date')).toBeInTheDocument()
    )
  })

  it('does not render any "Send Reminder" buttons in the empty state', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [] })
    renderAlerts()

    await waitFor(() => screen.getByText('All invoices are up to date'))
    expect(screen.queryByRole('button', { name: /send reminder/i })).not.toBeInTheDocument()
  })

  it('does not show a days-overdue badge in the empty state', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [] })
    renderAlerts()

    await waitFor(() => screen.getByText('All invoices are up to date'))
    expect(screen.queryByText(/\d+d overdue/)).not.toBeInTheDocument()
  })

  it('fires onCountChange with 0 in the empty state', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [] })
    const onCountChange = vi.fn()
    renderAlerts(onCountChange)

    await waitFor(() => expect(onCountChange).toHaveBeenCalledWith(0))
  })

  it('renders a green CheckCircle icon next to the positive message', async () => {
    mockApiGet.mockResolvedValueOnce({ data: [] })
    const { container } = renderAlerts()

    await waitFor(() => screen.getByText('All invoices are up to date'))

    // The positive state wraps a green SVG and text in the same flex container.
    // Verify the SVG is present and carries the green stroke colour.
    const svg = container.querySelector('svg[stroke="#16a34a"]')
    expect(svg).not.toBeNull()
  })
})
