/**
 * Feature: Dual-Currency Reporting (CRVA-85)
 *
 * Scenario: P&L shows foreign-currency rows with PHP equivalent
 *   Then each foreign row shows: USD Amount, PHP Equivalent, Rate Used
 *   And all totals are in PHP
 *
 * Scenario: All report totals are in PHP
 *   Then Total Revenue shows the PHP equivalent sum of all transactions
 */

import { fireEvent, render, screen } from '@testing-library/react'
import { describe, it, expect } from 'vitest'
import { ReportTable, type ReportTableSection } from '../components/reports/ReportTable'

const sections: ReportTableSection[] = [
  {
    key: 'rev',
    title: 'Revenue',
    rows: [
      { key: 'a', label: '4010 Service Revenue (PHP)', currency: 'PHP', originalAmountCentavos: 10_000_00, phpEquivalentCentavos: 10_000_00 },
      { key: 'b', label: '4010 Service Revenue (USD)', currency: 'USD', originalAmountCentavos: 1_000_00, fxRateUsed: 56, phpEquivalentCentavos: 56_000_00 },
    ],
  },
]

describe('Scenario: P&L shows foreign-currency rows with PHP equivalent', () => {
  it('renders the original USD amount with a muted "₱X @ ₱Y/USD" sub-line', () => {
    render(<ReportTable sections={sections} grandTotalLabel="Total Revenue" />)

    expect(screen.getByText('$1,000.00')).toBeInTheDocument()
    expect(screen.getByTestId('fx-detail')).toHaveTextContent('₱56,000.00 @ ₱56.00/USD')
  })

  it('does not add an FX sub-line to PHP rows', () => {
    render(<ReportTable sections={sections} />)
    expect(screen.getAllByTestId('fx-detail')).toHaveLength(1)
  })
})

describe('Scenario: All report totals are in PHP', () => {
  it('sums PHP equivalents for section and grand totals, labelled (PHP)', () => {
    render(<ReportTable sections={sections} grandTotalLabel="Total Revenue" />)

    // Section total and grand total both read "Total Revenue (PHP)" here
    const totals = screen.getAllByText('Total Revenue (PHP)')
    expect(totals).toHaveLength(2)
    for (const t of totals) expect(t.closest('tr')).toHaveTextContent('₱66,000.00') // 10,000 + 56,000
  })
})

describe('FX details toggle', () => {
  it('"Hide FX Details" collapses the secondary currency lines and "Show FX Details" restores them', () => {
    render(<ReportTable sections={sections} />)

    fireEvent.click(screen.getByRole('button', { name: 'Hide FX Details' }))
    expect(screen.queryByTestId('fx-detail')).not.toBeInTheDocument()

    fireEvent.click(screen.getByRole('button', { name: 'Show FX Details' }))
    expect(screen.getByTestId('fx-detail')).toBeInTheDocument()
  })

  it('has no toggle when there are no foreign rows', () => {
    render(<ReportTable sections={[{ key: 's', title: 'Revenue', rows: [sections[0].rows[0]] }]} />)
    expect(screen.queryByRole('button', { name: /FX Details/ })).not.toBeInTheDocument()
  })
})
