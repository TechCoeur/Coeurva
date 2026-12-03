import { useState } from 'react'

/**
 * Dual-currency report table (CRVA-85).
 *
 * Foreign-currency rows show the amount in the original currency with a muted sub-line
 * "₱X,XXX.XX @ ₱Y.YY/USD". Section totals and the grand total are always PHP.
 * "Hide FX Details" collapses the sub-lines.
 */
export interface ReportTableRow {
  key: string
  label: string
  /** ISO code of the original currency. PHP (or undefined) = no FX detail. */
  currency?: string
  /** Amount in the original currency, centavos. */
  originalAmountCentavos: number
  /** Rate used (PHP per 1 unit of `currency`). */
  fxRateUsed?: number | null
  /** PHP equivalent, centavos. For PHP rows this equals the original amount. */
  phpEquivalentCentavos: number
  note?: string
}

export interface ReportTableSection {
  key: string
  title: string
  rows: ReportTableRow[]
}

interface Props {
  sections: ReportTableSection[]
  /** Label of the grand-total line, e.g. "Total Revenue". Omit to hide it. */
  grandTotalLabel?: string
  amountHeader?: string
  maxHeight?: number | string
}

const CURRENCY_SYMBOLS: Record<string, string> = { PHP: '₱', USD: '$', EUR: '€', GBP: '£', SGD: 'S$', AUD: 'A$' }

function money(centavos: number, currency: string) {
  const symbol = CURRENCY_SYMBOLS[currency] ?? `${currency} `
  return `${symbol}${(centavos / 100).toLocaleString('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`
}

export const isForeignRow = (r: ReportTableRow) =>
  !!r.currency && r.currency !== 'PHP' && r.fxRateUsed != null && r.fxRateUsed > 0

export function ReportTable({ sections, grandTotalLabel, amountHeader = 'Amount', maxHeight = 520 }: Props) {
  const [showFx, setShowFx] = useState(true)

  const hasForeign = sections.some(s => s.rows.some(isForeignRow))
  const sectionTotal = (s: ReportTableSection) => s.rows.reduce((sum, r) => sum + r.phpEquivalentCentavos, 0)
  const grandTotal = sections.reduce((sum, s) => sum + sectionTotal(s), 0)

  return (
    <div>
      {hasForeign && (
        <div style={{ display: 'flex', justifyContent: 'flex-end', marginBottom: 8 }}>
          <button type="button" className="btn btn-secondary btn-sm" onClick={() => setShowFx(v => !v)}>
            {showFx ? 'Hide FX Details' : 'Show FX Details'}
          </button>
        </div>
      )}

      <div className="table-scroll" style={{ maxHeight, overflowY: 'auto' }}>
        <table className="data-table">
          <thead>
            <tr>
              <th style={{ position: 'sticky', top: 0, zIndex: 2, background: 'var(--card-bg, #fff)' }}>Account</th>
              <th
                className="col-right"
                style={{ position: 'sticky', top: 0, zIndex: 2, background: 'var(--card-bg, #fff)' }}
              >
                {amountHeader}
              </th>
            </tr>
          </thead>
          <tbody>
            {sections.map(section => (
              <SectionRows key={section.key} section={section} showFx={showFx} total={sectionTotal(section)} />
            ))}

            {grandTotalLabel && (
              <tr style={{ background: 'var(--info-bg)', borderTop: '2px solid var(--navy)' }}>
                <td style={{ fontWeight: 700 }}>{grandTotalLabel} (PHP)</td>
                <td className="col-right mono" style={{ fontWeight: 700 }}>{money(grandTotal, 'PHP')}</td>
              </tr>
            )}
          </tbody>
        </table>
      </div>
    </div>
  )
}

function SectionRows({ section, showFx, total }: { section: ReportTableSection; showFx: boolean; total: number }) {
  return (
    <>
      <tr style={{ background: 'var(--info-bg)' }}>
        <td
          colSpan={2}
          style={{ fontWeight: 700, fontSize: 11, textTransform: 'uppercase', letterSpacing: '0.06em', color: 'var(--navy)' }}
        >
          {section.title}
        </td>
      </tr>

      {section.rows.map(row => {
        const foreign = isForeignRow(row)
        return (
          <tr key={row.key}>
            <td style={{ paddingLeft: 24 }}>
              {row.label}
              {row.note && <span style={{ color: 'var(--muted)', fontSize: 11, marginLeft: 6 }}>{row.note}</span>}
            </td>
            <td className="col-right" style={{ fontSize: 13 }}>
              {foreign ? money(row.originalAmountCentavos, row.currency!) : money(row.phpEquivalentCentavos, 'PHP')}
              {foreign && showFx && (
                <div data-testid="fx-detail" style={{ fontSize: 11, color: 'var(--muted)' }}>
                  {money(row.phpEquivalentCentavos, 'PHP')} @ ₱{row.fxRateUsed!.toFixed(2)}/{row.currency}
                </div>
              )}
            </td>
          </tr>
        )
      })}

      <tr style={{ background: 'var(--surface-alt, #f9fafc)', borderTop: '1px solid var(--border)' }}>
        <td style={{ fontWeight: 600, fontSize: 12, paddingLeft: 12 }}>Total {section.title} (PHP)</td>
        <td className="col-right" style={{ fontWeight: 600, fontSize: 13 }}>{money(total, 'PHP')}</td>
      </tr>
    </>
  )
}
