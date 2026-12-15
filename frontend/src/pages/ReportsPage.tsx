import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { AppShell } from '../components/layout/AppShell'
import { RevenueChart } from '../components/dashboard/RevenueChart'
import { apiClient } from '../services/apiClient'
import { useTenant } from '../hooks/useTenant'
import { useSubAccountStore } from '../stores/subAccountStore'
import { formatSignedCurrency } from '../utils/currency'
import { downloadBlob } from '../utils/download'
import {
  PRESET_LABELS,
  periodFromParams,
  periodLabel,
  periodToParams,
  presetPeriod,
  previousPeriod,
  toDateParam,
  parseDateParam,
  startOfDay,
  endOfDay,
  type Period,
  type PresetKey,
} from '../utils/reportPeriod'

// ── API types (centavos) ─────────────────────────────────────────────────────

interface PlAccountRow {
  accountCode: string
  accountName: string
  accountType: string
  amount: number
  previousAmount: number
  delta: number
  deltaPct: number | null
}
interface PlTotal { amount: number; previousAmount: number; delta: number; deltaPct: number | null }
interface ProfitAndLoss {
  currency: string
  revenue: PlAccountRow[]
  cogs: PlAccountRow[]
  expenses: PlAccountRow[]
  totalRevenue: PlTotal
  totalCogs: PlTotal
  grossProfit: PlTotal
  totalExpenses: PlTotal
  netIncome: PlTotal
  ratios: { grossMarginPct: number | null; netMarginPct: number | null; expenseRatioPct: number | null }
  hasData: boolean
}
interface TrendPoint { month: string; revenueCentavos: number }

// ── Report cards ─────────────────────────────────────────────────────────────

interface ReportCard {
  title: string
  sub: string
  iconBg: string
  stroke: string
  /** Route that exists. Cards without one render as a disabled "Coming soon" tile (no dead UI). */
  to?: string
  active?: boolean
}

const REPORT_CARDS: ReportCard[] = [
  { title: 'Profit & Loss', sub: 'Income, expenses, net income', iconBg: 'var(--info-bg)', stroke: '#0C447C', active: true },
  { title: 'Balance Sheet', sub: 'Assets, liabilities, equity', iconBg: 'var(--success-bg)', stroke: '#0F5C33' },
  { title: 'Cash Flow', sub: 'Operating, investing, financing', iconBg: 'var(--warning-bg)', stroke: '#7A4A08' },
  { title: 'BIR Tax Report', sub: 'VAT, income tax summaries', iconBg: 'var(--premium-bg)', stroke: '#3C3489' },
  { title: 'AR Aging', sub: 'Who owes you, by age', iconBg: 'var(--info-bg)', stroke: '#0C447C', to: '/reports/ar-aging' },
  { title: 'Consolidated P&L', sub: 'Per branch and total', iconBg: 'var(--success-bg)', stroke: '#0F5C33', to: '/reports/consolidated/pl' },
]

function CardIcon({ stroke }: { stroke: string }) {
  return (
    <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke={stroke} strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
      <line x1="18" y1="20" x2="18" y2="10" /><line x1="12" y1="20" x2="12" y2="4" /><line x1="6" y1="20" x2="6" y2="14" />
    </svg>
  )
}

// ── Helpers ──────────────────────────────────────────────────────────────────

const pct = (v: number | null | undefined) => (v === null || v === undefined ? '—' : `${v.toFixed(1)}%`)

function Delta({ row }: { row: { delta: number; deltaPct: number | null } }) {
  if (row.deltaPct === null) return <span style={{ color: 'var(--muted)' }}>—</span>
  const up = row.delta > 0
  return (
    <span style={{ color: row.delta === 0 ? 'var(--muted)' : up ? 'var(--green)' : 'var(--danger-fg)', fontSize: 11 }}>
      {up ? '↑' : row.delta < 0 ? '↓' : ''} {Math.abs(row.deltaPct).toFixed(1)}%
    </span>
  )
}

function Section({ title, rows, total, money }: { title: string; rows: PlAccountRow[]; total: PlTotal; money: (c: number) => string }) {
  return (
    <>
      <tr>
        <th scope="row" style={{ textAlign: 'left', fontWeight: 600, color: 'var(--navy)' }}>{title}</th>
        <td className="col-right amount-primary">{money(total.amount)}</td>
        <td className="col-right"><Delta row={total} /></td>
      </tr>
      {rows.map(r => (
        <tr key={r.accountCode}>
          <td style={{ paddingLeft: 24, color: 'var(--muted)' }}>{r.accountCode} · {r.accountName}</td>
          <td className="col-right">{money(r.amount)}</td>
          <td className="col-right"><Delta row={r} /></td>
        </tr>
      ))}
    </>
  )
}

// ── Page ─────────────────────────────────────────────────────────────────────

export function ReportsPage() {
  const { tenant } = useTenant()
  const subAccountId = useSubAccountStore(s => s.activeSubAccountId)
  const [params, setParams] = useSearchParams()
  const period = useMemo(() => periodFromParams(params), [params])
  const [pickerOpen, setPickerOpen] = useState(false)
  const [customFrom, setCustomFrom] = useState(toDateParam(period.from))
  const [customTo, setCustomTo] = useState(toDateParam(period.to))

  const [report, setReport] = useState<ProfitAndLoss | null>(null)
  const [trend, setTrend] = useState<TrendPoint[]>([])
  const [loading, setLoading] = useState(true)
  const [trendLoading, setTrendLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)
  const [retryKey, setRetryKey] = useState(0)

  const businessName = tenant?.name ?? ''
  const label = periodLabel(period)

  const query = useMemo(() => {
    const prev = previousPeriod(period)
    return {
      from: period.from.toISOString(),
      to: period.to.toISOString(),
      ...(prev ? { compareFrom: prev.from.toISOString(), compareTo: prev.to.toISOString() } : {}),
      ...(subAccountId ? { subAccountId } : {}),
    }
  }, [period, subAccountId])

  useEffect(() => {
    let cancelled = false
    setLoading(true)
    setError(null)
    setReport(null) // never show the previous period's numbers while (or after failing) to load the new one
    apiClient
      .get<ProfitAndLoss>('/api/reports/profit-and-loss', { params: query })
      .then(res => { if (!cancelled) setReport(res.data) })
      .catch(() => { if (!cancelled) setError('Failed to load the report. Please try again.') })
      .finally(() => { if (!cancelled) setLoading(false) })
    return () => { cancelled = true }
  }, [query, retryKey])

  useEffect(() => {
    let cancelled = false
    setTrendLoading(true)
    apiClient
      .get<TrendPoint[]>('/api/dashboard/revenue-trend', { params: { months: 12 } })
      .then(res => { if (!cancelled) setTrend(res.data) })
      .catch(() => { if (!cancelled) setTrend([]) })
      .finally(() => { if (!cancelled) setTrendLoading(false) })
    return () => { cancelled = true }
  }, [retryKey])

  const applyPeriod = useCallback((p: Period) => {
    setParams(periodToParams(p), { replace: false })
    setCustomFrom(toDateParam(p.from))
    setCustomTo(toDateParam(p.to))
    setPickerOpen(false)
  }, [setParams])

  const applyCustom = () => {
    const f = parseDateParam(customFrom)
    const t = parseDateParam(customTo)
    if (!f || !t || f > t) return
    applyPeriod({ from: startOfDay(f), to: endOfDay(t), preset: 'custom' as PresetKey })
  }

  async function handleExport(format: 'pdf' | 'excel') {
    setExporting(true)
    try {
      const res = await apiClient.get('/api/reports/profit-and-loss/export', {
        params: { ...query, format },
        responseType: 'blob',
      })
      const stem = `profit-and-loss-${toDateParam(period.from)}-to-${toDateParam(period.to)}`
      downloadBlob(res.data as Blob, `${stem}.${format === 'pdf' ? 'pdf' : 'xlsx'}`)
    } catch {
      setError('Export failed. Please try again.')
    } finally {
      setExporting(false)
    }
  }

  const currency = report?.currency ?? tenant?.defaultCurrency ?? 'PHP'
  const money = (c: number) => formatSignedCurrency(c, currency)
  const showEmpty = !!report && !report.hasData

  return (
    <AppShell title="Financial Reports" subtitle={`${label} · All figures in ${currency}`}>

      <div className="page-header">
        <div>
          <div className="page-title">Financial Reports</div>
          <div className="page-subtitle">Period: {label}{businessName ? ` · ${businessName}` : ''}</div>
        </div>
        <div style={{ display: 'flex', gap: 8, position: 'relative' }}>
          <button className="btn btn-ghost btn-sm" onClick={() => handleExport('pdf')} disabled={exporting || loading || !report}>
            {exporting ? 'Exporting…' : 'Export PDF'}
          </button>
          <button
            className="btn btn-secondary btn-sm"
            aria-haspopup="dialog"
            aria-expanded={pickerOpen}
            onClick={() => setPickerOpen(o => !o)}
          >
            Change period
          </button>
          {pickerOpen && (
            <div
              role="dialog"
              aria-label="Choose report period"
              className="card"
              style={{ position: 'absolute', right: 0, top: '100%', marginTop: 6, zIndex: 20, minWidth: 260, boxShadow: '0 4px 14px rgba(0,0,0,0.12)' }}
            >
              <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginBottom: 12 }}>
                {(Object.keys(PRESET_LABELS) as Array<keyof typeof PRESET_LABELS>).map(key => (
                  <button
                    key={key}
                    className={`btn btn-sm ${period.preset === key ? 'btn-primary' : 'btn-ghost'}`}
                    style={{ justifyContent: 'flex-start' }}
                    onClick={() => applyPeriod(presetPeriod(key))}
                  >
                    {PRESET_LABELS[key]}
                  </button>
                ))}
              </div>
              <div style={{ display: 'flex', gap: 8, alignItems: 'end' }}>
                <label style={{ fontSize: 11 }}>
                  From
                  <input type="date" value={customFrom} onChange={e => setCustomFrom(e.target.value)} style={{ display: 'block' }} />
                </label>
                <label style={{ fontSize: 11 }}>
                  To
                  <input type="date" value={customTo} onChange={e => setCustomTo(e.target.value)} style={{ display: 'block' }} />
                </label>
              </div>
              <button className="btn btn-primary btn-sm" style={{ marginTop: 10 }} onClick={applyCustom}>Apply</button>
            </div>
          )}
        </div>
      </div>

      <div className="grid-4" style={{ marginBottom: 16 }}>
        {REPORT_CARDS.map(r => {
          const body = (
            <>
              <div className="report-icon" style={{ background: r.iconBg }}><CardIcon stroke={r.stroke} /></div>
              <div>
                <div className="report-title">{r.title}</div>
                <div className="report-sub">{r.sub}</div>
              </div>
              {!r.to && !r.active && <span className="tag" style={{ marginLeft: 'auto' }}>Coming soon</span>}
            </>
          )
          if (r.to) return <Link key={r.title} to={r.to} className="report-card">{body}</Link>
          return (
            <div
              key={r.title}
              className={`report-card${r.active ? ' active' : ''}`}
              aria-disabled={!r.active}
              style={r.active ? undefined : { opacity: 0.6, cursor: 'default' }}
            >
              {body}
            </div>
          )
        })}
      </div>

      {error && (
        <div className="alert alert-danger" role="alert" style={{ marginBottom: 12, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>{error}</span>
          <button className="btn btn-ghost btn-sm" onClick={() => setRetryKey(k => k + 1)}>Retry</button>
        </div>
      )}

      <div className="grid-2" style={{ marginBottom: 12 }}>
        <div className="card">
          <div className="card-header">
            <span className="card-title">Profit &amp; Loss — {label}</span>
            <button className="card-action" onClick={() => handleExport('excel')} disabled={exporting || !report}>Export →</button>
          </div>

          {loading && (
            <div aria-busy="true" aria-label="Loading profit and loss" style={{ display: 'flex', flexDirection: 'column', gap: 10, padding: '8px 0' }}>
              {[80, 60, 70, 55, 65].map((w, i) => (
                <div key={i} style={{ height: 14, width: `${w}%`, borderRadius: 4, background: '#e5e7eb' }} />
              ))}
            </div>
          )}

          {!loading && showEmpty && (
            <div style={{ padding: '24px 0', textAlign: 'center', color: 'var(--muted)', fontSize: 13 }}>
              No transactions in this period
            </div>
          )}

          {!loading && report && (
            <div className="table-scroll">
              <table className="data-table">
                <caption style={{ position: 'absolute', left: -9999 }}>Profit and loss for {label}</caption>
                <thead>
                  <tr><th scope="col">Category</th><th scope="col" className="col-right">Amount</th><th scope="col" className="col-right">vs previous period</th></tr>
                </thead>
                <tbody>
                  <Section title="Total Revenue" rows={report.revenue} total={report.totalRevenue} money={money} />
                  {report.cogs.length > 0 && <Section title="Cost of goods sold" rows={report.cogs} total={report.totalCogs} money={money} />}
                  <tr>
                    <th scope="row" style={{ textAlign: 'left', fontWeight: 600 }}>Gross profit</th>
                    <td className="col-right amount-primary">{money(report.grossProfit.amount)}</td>
                    <td className="col-right"><Delta row={report.grossProfit} /></td>
                  </tr>
                  <Section title="Total Expenses" rows={report.expenses} total={report.totalExpenses} money={money} />
                  <tr style={{ background: 'var(--info-bg)' }}>
                    <th scope="row" style={{ textAlign: 'left', fontWeight: 600, color: 'var(--navy)' }}>Net Income</th>
                    <td className="col-right amount-primary" style={{ color: report.netIncome.amount < 0 ? 'var(--danger-fg)' : 'var(--navy)' }}>
                      {money(report.netIncome.amount)}
                    </td>
                    <td className="col-right"><Delta row={report.netIncome} /></td>
                  </tr>
                </tbody>
              </table>
            </div>
          )}
        </div>

        <div className="card">
          <div className="card-header">
            <span className="card-title">Revenue trend — last 12 months</span>
          </div>
          <RevenueChart data={trend} loading={trendLoading} />

          <div style={{ marginTop: 16, borderTop: '0.5px solid var(--border)', paddingTop: 14 }}>
            <div className="card-title" style={{ marginBottom: 10 }}>Key ratios</div>
            {[
              { label: 'Gross margin', value: report?.ratios.grossMarginPct },
              { label: 'Net margin', value: report?.ratios.netMarginPct },
              { label: 'Expense ratio', value: report?.ratios.expenseRatioPct },
            ].map(r => (
              <div key={r.label} style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 8, fontSize: 12 }}>
                <span style={{ color: 'var(--muted)' }}>{r.label}</span>
                <span style={{ fontWeight: 600 }}>{loading ? '…' : pct(r.value)}</span>
              </div>
            ))}
          </div>
        </div>
      </div>

      <div className="ai-panel">
        <div className="ai-panel-header">
          <div>
            <div className="ai-panel-title">AI Analysis</div>
            <div className="ai-panel-sub">Ask questions about your financials · Powered by Claude</div>
          </div>
          <Link to="/reports/ai" className="tag tag-pro">Pro</Link>
        </div>
      </div>

    </AppShell>
  )
}
