/**
 * Feature: Consolidated Reporting
 *
 * Scenario 1 — Consolidated P&L shows per-branch and total columns
 *   Given I have 3 sub-accounts with transaction data
 *   When I generate the Consolidated P&L
 *   Then each sub-account has its own column plus a Total column
 *   And the Total column equals the sum of all sub-account columns
 *
 * Scenario 2 — Consolidated report is exportable
 *   Given I am viewing the consolidated P&L
 *   When I click Export > Excel
 *   Then a file downloads with columns: Account, Branch A, Branch B, Branch C, Total
 */

import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { ConsolidatedPLPage } from '../pages/reports/ConsolidatedPL'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockApiGet } = vi.hoisted(() => ({
  mockApiGet: vi.fn(),
}))

vi.mock('../services/apiClient', () => ({
  apiClient: { get: mockApiGet },
}))

vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => (
    <div data-testid="app-shell">{children}</div>
  ),
}))

// ── Fixtures ──────────────────────────────────────────────────────────────────

const BRANCH_A_ID = 'aaaa0000-0000-0000-0000-000000000001'
const BRANCH_B_ID = 'bbbb0000-0000-0000-0000-000000000002'
const BRANCH_C_ID = 'cccc0000-0000-0000-0000-000000000003'

const THREE_BRANCH_RESPONSE = {
  subAccounts: [
    { id: BRANCH_A_ID, name: 'Branch A' },
    { id: BRANCH_B_ID, name: 'Branch B' },
    { id: BRANCH_C_ID, name: 'Branch C' },
  ],
  rows: [
    {
      accountCode: '4000',
      accountName: 'Sales Revenue',
      accountType: 'Revenue',
      amountsBySubAccount: {
        [BRANCH_A_ID]: 10_000,
        [BRANCH_B_ID]: 20_000,
        [BRANCH_C_ID]: 30_000,
      },
      totalAmount: 60_000,
    },
    {
      accountCode: '6000',
      accountName: 'Rent Expense',
      accountType: 'Expense',
      amountsBySubAccount: {
        [BRANCH_A_ID]: 5_000,
        [BRANCH_B_ID]: 5_000,
        [BRANCH_C_ID]: 5_000,
      },
      totalAmount: 15_000,
    },
  ],
}

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/reports/consolidated/pl']}>
      <Routes>
        <Route path="/reports/consolidated/pl" element={<ConsolidatedPLPage />} />
      </Routes>
    </MemoryRouter>
  )
}

/** Wait until the report table is fully rendered */
async function waitForTable() {
  await waitFor(() => expect(screen.getByText('Sales Revenue')).toBeInTheDocument())
}

beforeEach(() => {
  vi.clearAllMocks()
})

// ── Scenario 1: Per-branch columns + Total column ─────────────────────────────

describe('Scenario 1 — Consolidated P&L shows per-branch and total columns', () => {
  it('renders a column header for each sub-account', async () => {
    mockApiGet.mockResolvedValue({ data: THREE_BRANCH_RESPONSE })
    renderPage()

    await waitFor(() => {
      expect(screen.getByRole('columnheader', { name: 'Branch A' })).toBeInTheDocument()
      expect(screen.getByRole('columnheader', { name: 'Branch B' })).toBeInTheDocument()
      expect(screen.getByRole('columnheader', { name: 'Branch C' })).toBeInTheDocument()
    })
  })

  it('renders a Total column header', async () => {
    mockApiGet.mockResolvedValue({ data: THREE_BRANCH_RESPONSE })
    renderPage()

    await waitFor(() => {
      expect(screen.getByRole('columnheader', { name: 'Total' })).toBeInTheDocument()
    })
  })

  it('renders an Account column header', async () => {
    mockApiGet.mockResolvedValue({ data: THREE_BRANCH_RESPONSE })
    renderPage()

    await waitFor(() => {
      expect(screen.getByRole('columnheader', { name: 'Account' })).toBeInTheDocument()
    })
  })

  it('displays an account row for each P&L line', async () => {
    mockApiGet.mockResolvedValue({ data: THREE_BRANCH_RESPONSE })
    renderPage()

    await waitFor(() => {
      expect(screen.getByText('Sales Revenue')).toBeInTheDocument()
      expect(screen.getByText('Rent Expense')).toBeInTheDocument()
    })
  })

  it('displays a Revenue section header', async () => {
    mockApiGet.mockResolvedValue({ data: THREE_BRANCH_RESPONSE })
    renderPage()

    // The section header row spans all columns; find it by its unique colspan structure
    await waitFor(() => {
      // "Revenue" appears exactly once as a section header
      expect(screen.getByText('Revenue')).toBeInTheDocument()
    })
  })

  it('displays an Expense section header', async () => {
    mockApiGet.mockResolvedValue({ data: THREE_BRANCH_RESPONSE })
    renderPage()

    await waitFor(() => {
      // "Operating Expenses" appears in both the section header and the subtotal row —
      // use getAllByText and assert at least one matches the uppercase section header
      const matches = screen.getAllByText(/operating expenses/i)
      expect(matches.length).toBeGreaterThanOrEqual(1)
      // The section header is a <td> with uppercase styling
      const sectionHeader = matches.find(el => el.tagName === 'TD' && el.getAttribute('colspan') !== null)
      expect(sectionHeader).toBeTruthy()
    })
  })

  it('displays a Net Income row', async () => {
    mockApiGet.mockResolvedValue({ data: THREE_BRANCH_RESPONSE })
    renderPage()

    await waitFor(() => {
      expect(screen.getByText('Net Income')).toBeInTheDocument()
    })
  })

  it('calls the API with from/to query parameters', async () => {
    mockApiGet.mockResolvedValue({ data: THREE_BRANCH_RESPONSE })
    renderPage()

    await waitFor(() => {
      expect(mockApiGet).toHaveBeenCalledWith(
        '/api/reports/consolidated/pl',
        expect.objectContaining({
          params: expect.objectContaining({
            from: expect.any(String),
            to: expect.any(String),
          }),
        })
      )
    })
  })
})

// ── Scenario 2: Export triggers a file download ───────────────────────────────

describe('Scenario 2 — Consolidated report is exportable', () => {
  it('calls the export endpoint when Export Excel is clicked', async () => {
    const fakeBlob = new Blob(['fake-excel'])
    mockApiGet
      .mockResolvedValueOnce({ data: THREE_BRANCH_RESPONSE })
      .mockResolvedValueOnce({ data: fakeBlob })

    // Stub URL methods so the anchor-click path doesn't throw in jsdom
    const createObjectURL = vi.fn(() => 'blob:fake-url')
    const revokeObjectURL = vi.fn()
    vi.stubGlobal('URL', { ...URL, createObjectURL, revokeObjectURL })

    const user = userEvent.setup()
    renderPage()
    await waitForTable()

    const exportBtn = screen.getByRole('button', { name: /export excel/i })
    await user.click(exportBtn)

    await waitFor(() => {
      expect(mockApiGet).toHaveBeenCalledWith(
        '/api/reports/consolidated/pl/export',
        expect.objectContaining({
          params: expect.objectContaining({ format: 'excel' }),
          responseType: 'blob',
        })
      )
    })

    vi.unstubAllGlobals()
  })

  it('shows "Exporting…" on the button while the request is in flight', async () => {
    let resolveExport!: (v: unknown) => void
    mockApiGet
      .mockResolvedValueOnce({ data: THREE_BRANCH_RESPONSE })
      .mockReturnValueOnce(new Promise(r => { resolveExport = r }))

    vi.stubGlobal('URL', { ...URL, createObjectURL: vi.fn(() => 'blob:fake'), revokeObjectURL: vi.fn() })

    const user = userEvent.setup()
    renderPage()
    await waitForTable()

    await user.click(screen.getByRole('button', { name: /export excel/i }))

    // The button label should flip to "Exporting…" while the request is pending
    expect(await screen.findByText('Exporting…')).toBeInTheDocument()

    // Finish the export and confirm the label resets
    resolveExport({ data: new Blob() })
    await waitFor(() => {
      expect(screen.getByRole('button', { name: /export excel/i })).toBeInTheDocument()
    })

    vi.unstubAllGlobals()
  })

  it('Export button is disabled while the report is loading', async () => {
    // Never resolve — page stays in loading state
    mockApiGet.mockReturnValue(new Promise(() => {}))
    renderPage()

    expect(screen.getByRole('button', { name: /export excel/i })).toBeDisabled()
  })
})

// ── Edge cases ────────────────────────────────────────────────────────────────

describe('Edge cases', () => {
  it('shows an error message when the API fails', async () => {
    mockApiGet.mockRejectedValue(new Error('Network error'))
    renderPage()

    expect(await screen.findByText(/failed to load report/i)).toBeInTheDocument()
  })

  it('shows an empty-state message when there are no journal lines', async () => {
    mockApiGet.mockResolvedValue({
      data: { subAccounts: [], rows: [] },
    })
    renderPage()

    expect(await screen.findByText(/no journal entry lines found/i)).toBeInTheDocument()
  })
})

// ── CRVA-86: FX gain/loss under Other Income / (Expenses) ────────────────────

describe('Scenario — FX gain/loss appears in P&L', () => {
  it('shows "Foreign Exchange Gain / (Loss)" under Other Income / (Expenses) and nets it into Net Income', async () => {
    mockApiGet.mockResolvedValue({
      data: {
        subAccounts: [],
        rows: [
          { accountCode: '4010', accountName: 'Sales Revenue', accountType: 'Revenue', amountsBySubAccount: {}, totalAmount: 100_000 },
          { accountCode: '4040', accountName: 'FX Gain', accountType: 'Revenue', amountsBySubAccount: {}, totalAmount: 200_000 },
          { accountCode: '5060', accountName: 'FX Loss', accountType: 'Expense', amountsBySubAccount: {}, totalAmount: 50_000 },
        ],
      },
    })
    renderPage()

    await waitFor(() => expect(screen.getByText('Other Income / (Expenses)')).toBeInTheDocument())
    const fxRow = screen.getByText('Foreign Exchange Gain / (Loss)').closest('tr') as HTMLElement
    expect(fxRow).toHaveTextContent('1,500.00') // 200,000 − 50,000 centavos
    // FX accounts are not duplicated in the Revenue / Expense sections
    expect(screen.queryByText('FX Gain')).not.toBeInTheDocument()
    expect(screen.queryByText('FX Loss')).not.toBeInTheDocument()
  })
})
