import { useEffect, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { useTenant } from '../../hooks/useTenant'
import { useSubAccountStore } from '../../stores/subAccountStore'
import { formatSignedCurrency } from '../../utils/currency'
import { downloadBlob } from '../../utils/download'

interface BsAccount { accountId: string | null; code: string; name: string; balance: number; compareBalance: number | null }
interface BsSection { key: string; title: string; group: string; accounts: BsAccount[]; subtotal: number; compareSubtotal: number | null }
interface BsTotals { assets: number; liabilities: number; equity: number; liabilitiesAndEquity: number; difference: number }
interface BalanceSheet {
  asOf: string
  compareAsOf: string | null
  currency: string
  sections: BsSection[]
  totals: BsTotals
  compareTotals: BsTotals | null
  isBalanced: boolean
  hasData: boolean
}

const isoDate = (d: Date) =>
  `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`
const validDate = (v: string | null) => (v && /^\d{4}-\d{2}-\d{2}$/.test(v) ? v : null)

const GROUPS: { key: string; title: string }[] = [
  { key: 'assets', title: 'Assets' },
  { key: 'liabilities', title: 'Liabilities' },
  { key: 'equity', title: 'Equity' },
]

export function BalanceSheetPage() {
  const { tenant } = useTenant()
  const subAccountId = useSubAccountStore(s => s.activeSubAccountId)
  const [params, setParams] = useSearchParams()
  const asOf = validDate(params.get('asOf')) ?? isoDate(new Date())
  const compareTo = validDate(params.get('compareTo'))

  const [report, setReport] = useState<BalanceSheet | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)
  const [retryKey, setRetryKey] = useState(0)

  const query = useMemo(
    () => ({ asOf, ...(compareTo ? { compareTo } : {}), ...(subAccountId ? { subAccountId } : {}) }),
    [asOf, compareTo, subAccountId],
  )

  useEffect(() => {
    let cancelled = false
    setLoading(true)
    setError(null)
    setReport(null)
    apiClient
      .get<BalanceSheet>('/api/reports/balance-sheet', { params: query })
      .then(res => { if (!cancelled) setReport(res.data) })
      .catch(() => { if (!cancelled) setError('Failed to load the balance sheet. Please try again.') })
      .finally(() => { if (!cancelled) setLoading(false) })
    return () => { cancelled = true }
  }, [query, retryKey])

  const setParam = (key: string, value: string) => {
    const next = new URLSearchParams(params)
    if (value) next.set(key, value); else next.delete(key)
    setParams(next)
  }

  async function handleExport(format: 'pdf' | 'excel') {
    setExporting(true)
    try {
      const res = await apiClient.get('/api/reports/balance-sheet/export', {
        params: { ...query, format },
        responseType: 'blob',
      })
      downloadBlob(res.data as Blob, `balance-sheet-${asOf}.${format === 'pdf' ? 'pdf' : 'xlsx'}`)
    } catch {
      setError('Export failed. Please try again.')
    } finally {
      setExporting(false)
    }
  }

  const currency = report?.currency ?? tenant?.defaultCurrency ?? 'PHP'
  const money = (c: number) => formatSignedCurrency(c, currency)
  const hasCompare = !!report?.compareTotals

  return (
    <AppShell title="Balance Sheet" subtitle={`As of ${asOf} · All figures in ${currency}`}>
      <div className="page-header">
        <div>
          <div className="page-title">Balance Sheet</div>
          <div className="page-subtitle">As of {asOf}{tenant?.name ? ` · ${tenant.name}` : ''}</div>
        </div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'flex-end', flexWrap: 'wrap' }}>
          <label style={{ fontSize: 12 }}>
            As of
            <input type="date" className="form-input" value={asOf} onChange={e => setParam('asOf', e.target.value)} />
          </label>
          <label style={{ fontSize: 12 }}>
            Compare to
            <input type="date" className="form-input" value={compareTo ?? ''} onChange={e => setParam('compareTo', e.target.value)} />
          </label>
          <button className="btn btn-ghost btn-sm" onClick={() => handleExport('pdf')} disabled={exporting || loading || !report}>Export PDF</button>
          <button className="btn btn-ghost btn-sm" onClick={() => handleExport('excel')} disabled={exporting || loading || !report}>Export Excel</button>
        </div>
      </div>

      <div style={{ marginBottom: 12 }}><Link to="/reports" className="card-action">← All reports</Link></div>

      {error && (
        <div className="alert alert-danger" role="alert" style={{ marginBottom: 12, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>{error}</span>
          <button className="btn btn-ghost btn-sm" onClick={() => setRetryKey(k => k + 1)}>Retry</button>
        </div>
      )}

      {report && report.hasData && !report.isBalanced && (
        <div className="alert alert-danger" role="alert" style={{ marginBottom: 12 }}>
          Out of balance by {money(Math.abs(report.totals.difference))}. Assets do not equal liabilities plus equity —{' '}
          <Link to="/accounting/ledger">review the General Ledger</Link>.
        </div>
      )}

      <div className="card">
        {loading && (
          <div aria-busy="true" aria-label="Loading balance sheet" style={{ display: 'flex', flexDirection: 'column', gap: 10, padding: '8px 0' }}>
            {[80, 60, 70, 55, 65].map((w, i) => (
              <div key={i} style={{ height: 14, width: `${w}%`, borderRadius: 4, background: '#e5e7eb' }} />
            ))}
          </div>
        )}

        {!loading && report && !report.hasData && (
          <div style={{ padding: '24px 0', textAlign: 'center', color: 'var(--muted)', fontSize: 13 }}>
            No postings yet — record invoices, payments or journal entries to see your balance sheet.
          </div>
        )}

        {!loading && report && report.hasData && (
          <div className="table-scroll">
            <table className="data-table">
              <caption style={{ position: 'absolute', left: -9999 }}>Balance sheet as of {report.asOf}</caption>
              <thead>
                <tr>
                  <th scope="col" style={{ textAlign: 'left' }}>Account</th>
                  <th scope="col" className="col-right">{report.asOf}</th>
                  {hasCompare && <th scope="col" className="col-right">{report.compareAsOf}</th>}
                </tr>
              </thead>
              <tbody>
                {GROUPS.map(g => {
                  const sections = report.sections.filter(s => s.group === g.key)
                  const total = g.key === 'assets' ? report.totals.assets : g.key === 'liabilities' ? report.totals.liabilities : report.totals.equity
                  const cmpTotal = report.compareTotals
                    ? g.key === 'assets' ? report.compareTotals.assets : g.key === 'liabilities' ? report.compareTotals.liabilities : report.compareTotals.equity
                    : null
                  return (
                    <GroupRows key={g.key} title={g.title} sections={sections} total={total} cmpTotal={cmpTotal} money={money} hasCompare={hasCompare} />
                  )
                })}
                <tr>
                  <th scope="row" style={{ textAlign: 'left' }}>Total liabilities &amp; equity</th>
                  <td className="col-right amount-primary">{money(report.totals.liabilitiesAndEquity)}</td>
                  {hasCompare && <td className="col-right">{money(report.compareTotals!.liabilitiesAndEquity)}</td>}
                </tr>
              </tbody>
            </table>
          </div>
        )}
      </div>
    </AppShell>
  )
}

function GroupRows({ title, sections, total, cmpTotal, money, hasCompare }: {
  title: string
  sections: BsSection[]
  total: number
  cmpTotal: number | null
  money: (c: number) => string
  hasCompare: boolean
}) {
  return (
    <>
      <tr>
        <th scope="row" style={{ textAlign: 'left', fontWeight: 700, color: 'var(--navy)' }}>Total {title.toLowerCase()}</th>
        <td className="col-right amount-primary">{money(total)}</td>
        {hasCompare && <td className="col-right">{cmpTotal === null ? '—' : money(cmpTotal)}</td>}
      </tr>
      {sections.map(s => (
        <SectionRows key={s.key} section={s} money={money} hasCompare={hasCompare} />
      ))}
    </>
  )
}

function SectionRows({ section, money, hasCompare }: { section: BsSection; money: (c: number) => string; hasCompare: boolean }) {
  return (
    <>
      <tr>
        <th scope="row" style={{ textAlign: 'left', fontWeight: 600, paddingLeft: 12 }}>{section.title}</th>
        <td className="col-right">{money(section.subtotal)}</td>
        {hasCompare && <td className="col-right">{section.compareSubtotal === null ? '—' : money(section.compareSubtotal)}</td>}
      </tr>
      {section.accounts.map(a => (
        <tr key={`${a.accountId ?? a.name}`}>
          <td style={{ paddingLeft: 28, color: 'var(--muted)' }}>{a.code ? `${a.code} · ` : ''}{a.name}</td>
          <td className="col-right">{money(a.balance)}</td>
          {hasCompare && <td className="col-right">{a.compareBalance === null ? '—' : money(a.compareBalance)}</td>}
        </tr>
      ))}
    </>
  )
}
