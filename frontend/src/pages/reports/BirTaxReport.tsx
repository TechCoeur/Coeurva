import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { PeriodPicker } from '../../components/reports/PeriodPicker'
import { apiClient } from '../../services/apiClient'
import { useSubAccountStore } from '../../stores/subAccountStore'
import { formatSignedCurrency } from '../../utils/currency'
import { downloadBlob } from '../../utils/download'
import { periodFromParams, periodLabel, periodToParams, toDateParam, type Period } from '../../utils/reportPeriod'

interface Vat {
  vatableSales: number; zeroRatedSales: number; exemptSales: number; unclassifiedSales: number
  outputVat: number; inputVat: number; vatPayable: number; isCreditable: boolean
}
interface Quality { code: string; severity: string; message: string; invoiceId: string | null; reference: string | null }
interface Summary {
  report: {
    profile: { vatRegistered: boolean; vatRate: number; percentageTaxRate: number }
    vat: Vat | null
    percentageTax: { grossReceipts: number; rate: number; tax: number } | null
    incomeTaxBase: { grossIncome: number; allowableExpenses: number; taxableIncomeEstimate: number; method: string }
    dataQuality: Quality[]
    disclaimer: string
  }
  tin: string
  snapshotAt: string
}
interface DrillRow { kind: string; id: string; reference: string; date: string | null; description: string; amountCentavos: number }

export function BirTaxReportPage() {
  const subAccountId = useSubAccountStore(s => s.activeSubAccountId)
  const [params, setParams] = useSearchParams()
  const period = useMemo(() => periodFromParams(params), [params])
  const label = periodLabel(period)

  const [data, setData] = useState<Summary | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)
  const [retryKey, setRetryKey] = useState(0)
  const [drill, setDrill] = useState<{ title: string; rows: DrillRow[]; total: number } | null>(null)

  const query = useMemo(
    () => ({ from: toDateParam(period.from), to: toDateParam(period.to), ...(subAccountId ? { subAccountId } : {}) }),
    [period, subAccountId],
  )

  useEffect(() => {
    let cancelled = false
    setLoading(true); setError(null); setData(null); setDrill(null)
    apiClient
      .get<Summary>('/api/reports/bir/summary', { params: query })
      .then(res => { if (!cancelled) setData(res.data) })
      .catch(() => { if (!cancelled) setError('Failed to load the tax summary. Please try again.') })
      .finally(() => { if (!cancelled) setLoading(false) })
    return () => { cancelled = true }
  }, [query, retryKey])

  const applyPeriod = useCallback((p: Period) => setParams(periodToParams(p)), [setParams])
  const money = (c: number) => formatSignedCurrency(c, 'PHP')

  async function openDrill(section: string, title: string) {
    try {
      const res = await apiClient.get<{ rows: DrillRow[]; total: number }>('/api/reports/bir/drilldown', { params: { ...query, section } })
      setDrill({ title, rows: res.data.rows, total: res.data.total })
    } catch {
      setError('Could not load the supporting documents.')
    }
  }

  async function classify(invoiceId: string, treatment: string) {
    try {
      await apiClient.put(`/api/reports/bir/invoices/${invoiceId}/vat-treatment`, { treatment })
      setRetryKey(k => k + 1)
    } catch {
      setError('Could not save the classification.')
    }
  }

  async function handleExport() {
    setExporting(true)
    try {
      const res = await apiClient.get('/api/reports/bir/export', { params: query, responseType: 'blob' })
      downloadBlob(res.data as Blob, `bir-summary-${query.from}-to-${query.to}.xlsx`)
    } catch {
      setError('Export failed. Please try again.')
    } finally {
      setExporting(false)
    }
  }

  const r = data?.report

  return (
    <AppShell title="BIR Tax Report" subtitle={`${label} · Summary for review`}>
      <div className="page-header">
        <div>
          <div className="page-title">BIR Tax Summary</div>
          <div className="page-subtitle">{label}{data?.tin ? ` · TIN ${data.tin}` : ''}</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn btn-ghost btn-sm" onClick={handleExport} disabled={exporting || loading || !data}>
            {exporting ? 'Exporting…' : 'Export Excel'}
          </button>
          <PeriodPicker period={period} onChange={applyPeriod} />
        </div>
      </div>
      <div style={{ marginBottom: 12 }}><Link to="/reports" className="card-action">← All reports</Link></div>

      <div className="alert alert-info" role="note" style={{ marginBottom: 12 }}>
        {r?.disclaimer ??
          'Prepared by Coeurva for review — a decision-support summary, not an official BIR form or filing. Verify with a qualified tax professional before filing.'}
      </div>

      {error && (
        <div className="alert alert-danger" role="alert" style={{ marginBottom: 12, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>{error}</span>
          <button className="btn btn-ghost btn-sm" onClick={() => setRetryKey(k => k + 1)}>Retry</button>
        </div>
      )}

      {loading && (
        <div className="card" aria-busy="true" aria-label="Loading tax summary" style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
          {[80, 60, 70, 55].map((w, i) => <div key={i} style={{ height: 14, width: `${w}%`, borderRadius: 4, background: '#e5e7eb' }} />)}
        </div>
      )}

      {r && (
        <>
          {r.vat && (
            <div className="card" style={{ marginBottom: 12 }}>
              <div className="card-header"><span className="card-title">VAT summary ({(r.profile.vatRate * 100).toFixed(0)}%)</span></div>
              <table className="data-table"><tbody>
                <Figure money={money} onOpen={openDrill} section="vatable_sales" title="VATable sales" value={r.vat.vatableSales} />
                <Figure money={money} onOpen={openDrill} section="zero_rated_sales" title="Zero-rated sales" value={r.vat.zeroRatedSales} />
                <Figure money={money} onOpen={openDrill} section="exempt_sales" title="Exempt sales" value={r.vat.exemptSales} />
                {r.vat.unclassifiedSales !== 0 && <Figure money={money} onOpen={openDrill} section="unclassified_sales" title="Unclassified sales" value={r.vat.unclassifiedSales} />}
                <Figure money={money} onOpen={openDrill} section="output_vat" title="Output VAT" value={r.vat.outputVat} bold />
                <Figure money={money} onOpen={openDrill} section="input_vat" title="Input VAT" value={r.vat.inputVat} bold />
                <tr>
                  <th scope="row" style={{ textAlign: 'left' }}>{r.vat.isCreditable ? 'VAT creditable (excess input)' : 'VAT payable'}</th>
                  <td className="col-right amount-primary">{money(Math.abs(r.vat.vatPayable))}</td>
                </tr>
              </tbody></table>
            </div>
          )}

          {r.percentageTax && (
            <div className="card" style={{ marginBottom: 12 }}>
              <div className="card-header"><span className="card-title">Percentage tax ({(r.percentageTax.rate * 100).toFixed(2).replace(/\.00$/, '')}%)</span></div>
              <table className="data-table"><tbody>
                <Figure money={money} onOpen={openDrill} section="gross_receipts" title="Gross receipts" value={r.percentageTax.grossReceipts} />
                <tr><th scope="row" style={{ textAlign: 'left' }}>Percentage tax</th><td className="col-right amount-primary">{money(r.percentageTax.tax)}</td></tr>
              </tbody></table>
            </div>
          )}

          <div className="card" style={{ marginBottom: 12 }}>
            <div className="card-header"><span className="card-title">Income-tax base (itemised estimate)</span></div>
            <table className="data-table"><tbody>
              <Figure money={money} onOpen={openDrill} section="gross_income" title="Gross income" value={r.incomeTaxBase.grossIncome} />
              <Figure money={money} onOpen={openDrill} section="allowable_expenses" title="Allowable expenses" value={r.incomeTaxBase.allowableExpenses} />
              <tr><th scope="row" style={{ textAlign: 'left' }}>Taxable income estimate</th><td className="col-right amount-primary">{money(r.incomeTaxBase.taxableIncomeEstimate)}</td></tr>
            </tbody></table>
          </div>

          <div className="card" style={{ marginBottom: 12 }} aria-label="Data quality">
            <div className="card-header"><span className="card-title">Data quality</span></div>
            {r.dataQuality.length === 0 && <div style={{ color: 'var(--muted)', fontSize: 13 }}>No issues found.</div>}
            <ul style={{ listStyle: 'none', padding: 0, margin: 0 }}>
              {r.dataQuality.map((q, i) => (
                <li key={i} style={{ display: 'flex', justifyContent: 'space-between', gap: 8, padding: '6px 0', fontSize: 13 }}>
                  <span>{q.message}</span>
                  {q.invoiceId && q.code === 'no_tax_treatment' && (
                    <select
                      aria-label={`Classify ${q.reference}`}
                      className="form-input"
                      defaultValue=""
                      onChange={e => e.target.value && classify(q.invoiceId!, e.target.value)}
                      style={{ maxWidth: 160 }}
                    >
                      <option value="">Classify…</option>
                      <option value="vatable">VATable</option>
                      <option value="zero_rated">Zero-rated</option>
                      <option value="exempt">Exempt</option>
                    </select>
                  )}
                </li>
              ))}
            </ul>
          </div>

          <div style={{ color: 'var(--muted)', fontSize: 11 }}>Snapshot: {new Date(data!.snapshotAt).toLocaleString()}</div>
        </>
      )}

      {drill && (
        <aside role="dialog" aria-label={`${drill.title} — source documents`} className="card" style={{ marginTop: 12 }}>
          <div className="card-header">
            <span className="card-title">{drill.title} — source documents</span>
            <button className="btn btn-ghost btn-sm" onClick={() => setDrill(null)}>Close</button>
          </div>
          {drill.rows.length === 0 ? <div style={{ color: 'var(--muted)' }}>No documents.</div> : (
            <table className="data-table">
              <thead><tr><th scope="col">Reference</th><th scope="col">Date</th><th scope="col">Description</th><th scope="col" className="col-right">Amount</th></tr></thead>
              <tbody>
                {drill.rows.map(row => (
                  <tr key={row.id}>
                    <td>{row.reference}</td><td>{row.date ?? '—'}</td><td>{row.description}</td>
                    <td className="col-right">{money(row.amountCentavos)}</td>
                  </tr>
                ))}
                <tr><th scope="row" colSpan={3} style={{ textAlign: 'left' }}>Total</th><td className="col-right amount-primary">{money(drill.total)}</td></tr>
              </tbody>
            </table>
          )}
        </aside>
      )}
    </AppShell>
  )
}

function Figure({ section, title, value, bold, money, onOpen }: {
  section: string; title: string; value: number; bold?: boolean
  money: (c: number) => string; onOpen: (section: string, title: string) => void
}) {
  return (
    <tr>
      <td style={{ fontWeight: bold ? 600 : 400 }}>{title}</td>
      <td className="col-right">
        <button className="card-action" style={{ fontWeight: bold ? 700 : 400 }} onClick={() => onOpen(section, title)} aria-label={`${title} — view source documents`}>
          {money(value)}
        </button>
      </td>
    </tr>
  )
}
