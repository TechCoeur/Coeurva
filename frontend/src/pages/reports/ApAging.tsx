import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { downloadBlob } from '../../utils/download'
import { centavos, money } from '../../utils/money'
import { useToast } from '../../contexts/ToastContext'

interface Bill { billId: string; billNumber: string; dueDate: string; currency: string; outstanding: number; outstandingPhpCentavos: number; daysOverdue: number; bucket: string }
interface Vendor { vendorId: string; vendorName: string; currentCentavos: number; days31_60Centavos: number; days61_90Centavos: number; days90PlusCentavos: number; totalCentavos: number; bills: Bill[] }
interface Report {
  asOf: string
  totals: { currentCentavos: number; days31_60Centavos: number; days61_90Centavos: number; days90PlusCentavos: number; totalCentavos: number }
  vendors: Vendor[]; apControlBalanceCentavos: number | null; reconciliationDifferenceCentavos: number | null
}

export function ApAgingPage() {
  const toast = useToast()
  const [asOf, setAsOf] = useState(new Date().toISOString().slice(0, 10))
  const [report, setReport] = useState<Report | null>(null)
  const [error, setError] = useState(false)
  const [open, setOpen] = useState<string | null>(null)

  const load = useCallback(() => {
    setError(false); setReport(null)
    apiClient.get<Report>('/api/reports/ap-aging', { params: { asOf } }).then(r => setReport(r.data)).catch(() => setError(true))
  }, [asOf])
  useEffect(() => { load() }, [load])

  async function exportXlsx() {
    try {
      const res = await apiClient.get('/api/reports/ap-aging/export', { params: { asOf }, responseType: 'blob' })
      downloadBlob(res.data, `ap-aging-${asOf}.xlsx`)
    } catch { toast.error('Export failed. Please try again.') }
  }

  return (
    <AppShell title="AP Aging" subtitle="Accounts payable aging report">
      <div className="page-header">
        <div><div className="page-title">AP Aging</div><div className="page-subtitle">What you owe vendors, by age</div></div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <input className="form-input" type="date" aria-label="As of date" value={asOf} onChange={e => setAsOf(e.target.value)} />
          <button className="btn btn-ghost" onClick={exportXlsx}>Export Excel</button>
        </div>
      </div>

      {error && <div className="alert alert-danger" role="alert">Could not load AP aging. <button className="btn btn-ghost btn-sm" onClick={load}>Retry</button></div>}
      {!error && !report && <div aria-busy="true">Loading…</div>}

      {report && report.vendors.length === 0 && (
        <div className="card" style={{ textAlign: 'center', padding: 32 }}>
          <div className="card-title">Nothing owed</div>
          <p style={{ color: 'var(--muted)', fontSize: 13 }}>There are no open vendor bills. <Link to="/bills">Go to bills</Link></p>
        </div>
      )}

      {report && report.vendors.length > 0 && (
        <>
          <div className="card" style={{ marginBottom: 12, display: 'flex', gap: 24, flexWrap: 'wrap' }}>
            {([['Current', report.totals.currentCentavos], ['31–60 days', report.totals.days31_60Centavos], ['61–90 days', report.totals.days61_90Centavos], ['90+ days', report.totals.days90PlusCentavos], ['Total owed', report.totals.totalCentavos]] as const).map(([label, c]) => (
              <div key={label}><div style={{ fontSize: 12, color: 'var(--muted)' }}>{label}</div><div style={{ fontWeight: 600 }} data-testid={`ap-${label}`}>{centavos(c)}</div></div>
            ))}
          </div>
          {report.reconciliationDifferenceCentavos !== null && report.reconciliationDifferenceCentavos !== 0 && (
            <div className="alert alert-warning" role="alert" style={{ marginBottom: 12 }}>
              Aging total differs from the Accounts Payable ledger balance by {centavos(Math.abs(report.reconciliationDifferenceCentavos))}. Check manual journal entries to account 2010.
            </div>
          )}
          <div className="card">
            <table className="data-table">
              <thead><tr><th>Vendor</th><th style={{ textAlign: 'right' }}>Current</th><th style={{ textAlign: 'right' }}>31–60</th><th style={{ textAlign: 'right' }}>61–90</th><th style={{ textAlign: 'right' }}>90+</th><th style={{ textAlign: 'right' }}>Total</th></tr></thead>
              <tbody>
                {report.vendors.flatMap(v => [
                  <tr key={v.vendorId}>
                    <td><button className="btn btn-ghost btn-sm" aria-expanded={open === v.vendorId} onClick={() => setOpen(open === v.vendorId ? null : v.vendorId)}>{v.vendorName}</button></td>
                    <td style={{ textAlign: 'right' }}>{centavos(v.currentCentavos)}</td><td style={{ textAlign: 'right' }}>{centavos(v.days31_60Centavos)}</td>
                    <td style={{ textAlign: 'right' }}>{centavos(v.days61_90Centavos)}</td><td style={{ textAlign: 'right' }}>{centavos(v.days90PlusCentavos)}</td>
                    <td style={{ textAlign: 'right' }}><strong>{centavos(v.totalCentavos)}</strong></td>
                  </tr>,
                  ...(open === v.vendorId ? v.bills.map(b => (
                    <tr key={b.billId} style={{ background: 'var(--surface-2, #f7f7f9)' }}>
                      <td colSpan={5}><Link to={`/bills/${b.billId}`}>{b.billNumber}</Link> · due {b.dueDate.slice(0, 10)} · {b.daysOverdue} days overdue · {b.bucket}</td>
                      <td style={{ textAlign: 'right' }}>{b.currency === 'PHP' ? centavos(b.outstandingPhpCentavos) : `${money(b.outstanding, b.currency)} (${centavos(b.outstandingPhpCentavos)})`}</td>
                    </tr>
                  )) : []),
                ])}
              </tbody>
            </table>
          </div>
        </>
      )}
    </AppShell>
  )
}
