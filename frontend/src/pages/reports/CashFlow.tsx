import { useCallback, useEffect, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { PeriodPicker } from '../../components/reports/PeriodPicker'
import { apiClient } from '../../services/apiClient'
import { useTenant } from '../../hooks/useTenant'
import { useSubAccountStore } from '../../stores/subAccountStore'
import { formatSignedCurrency } from '../../utils/currency'
import { downloadBlob } from '../../utils/download'
import { periodFromParams, periodLabel, periodToParams, toDateParam, type Period } from '../../utils/reportPeriod'

interface CfLine { accountId: string | null; code: string; name: string; amount: number }
interface CfSection { items: CfLine[]; total: number }
interface CashFlow {
  currency: string
  operating: { netIncome: number; adjustments: CfLine[]; workingCapital: CfLine[]; total: number }
  investing: CfSection
  financing: CfSection
  uncategorised: CfSection
  openingCash: number
  netChange: number
  closingCash: number
  reconciliationDifference: number
  isReconciled: boolean
  hasData: boolean
}

export function CashFlowPage() {
  const { tenant } = useTenant()
  const subAccountId = useSubAccountStore(s => s.activeSubAccountId)
  const [params, setParams] = useSearchParams()
  const period = useMemo(() => periodFromParams(params), [params])
  const label = periodLabel(period)

  const [report, setReport] = useState<CashFlow | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)
  const [retryKey, setRetryKey] = useState(0)

  const query = useMemo(
    () => ({
      from: toDateParam(period.from),
      to: toDateParam(period.to),
      ...(subAccountId ? { subAccountId } : {}),
    }),
    [period, subAccountId],
  )

  useEffect(() => {
    let cancelled = false
    setLoading(true)
    setError(null)
    setReport(null)
    apiClient
      .get<CashFlow>('/api/reports/cash-flow', { params: query })
      .then(res => { if (!cancelled) setReport(res.data) })
      .catch(() => { if (!cancelled) setError('Failed to load the cash flow statement. Please try again.') })
      .finally(() => { if (!cancelled) setLoading(false) })
    return () => { cancelled = true }
  }, [query, retryKey])

  const applyPeriod = useCallback((p: Period) => setParams(periodToParams(p)), [setParams])

  async function handleExport(format: 'pdf' | 'excel') {
    setExporting(true)
    try {
      const res = await apiClient.get('/api/reports/cash-flow/export', { params: { ...query, format }, responseType: 'blob' })
      downloadBlob(res.data as Blob, `cash-flow-${query.from}-to-${query.to}.${format === 'pdf' ? 'pdf' : 'xlsx'}`)
    } catch {
      setError('Export failed. Please try again.')
    } finally {
      setExporting(false)
    }
  }

  const currency = report?.currency ?? tenant?.defaultCurrency ?? 'PHP'
  const money = (c: number) => formatSignedCurrency(c, currency)

  return (
    <AppShell title="Cash Flow" subtitle={`${label} · All figures in ${currency}`}>
      <div className="page-header">
        <div>
          <div className="page-title">Cash Flow Statement</div>
          <div className="page-subtitle">Indirect method · {label}{tenant?.name ? ` · ${tenant.name}` : ''}</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn btn-ghost btn-sm" onClick={() => handleExport('pdf')} disabled={exporting || loading || !report}>Export PDF</button>
          <button className="btn btn-ghost btn-sm" onClick={() => handleExport('excel')} disabled={exporting || loading || !report}>Export Excel</button>
          <PeriodPicker period={period} onChange={applyPeriod} />
        </div>
      </div>
      <div style={{ marginBottom: 12 }}><Link to="/reports" className="card-action">← All reports</Link></div>

      {error && (
        <div className="alert alert-danger" role="alert" style={{ marginBottom: 12, display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
          <span>{error}</span>
          <button className="btn btn-ghost btn-sm" onClick={() => setRetryKey(k => k + 1)}>Retry</button>
        </div>
      )}

      {report && !report.isReconciled && (
        <div className="alert alert-danger" role="alert" style={{ marginBottom: 12 }}>
          Closing cash does not tie to the ledger (difference {money(report.reconciliationDifference)}). Check accounts excluded
          from the statement in the <Link to="/accounting/chart-of-accounts">Chart of Accounts</Link>.
        </div>
      )}

      {report && report.uncategorised.items.length > 0 && (
        <div className="alert alert-warning" role="status" style={{ marginBottom: 12 }}>
          {report.uncategorised.items.length} account(s) have no cash-flow category and are shown under Uncategorised.{' '}
          <Link to="/accounting/chart-of-accounts">Map them in the Chart of Accounts</Link>.
        </div>
      )}

      <div className="card">
        {loading && (
          <div aria-busy="true" aria-label="Loading cash flow" style={{ display: 'flex', flexDirection: 'column', gap: 10, padding: '8px 0' }}>
            {[80, 60, 70, 55, 65].map((w, i) => (
              <div key={i} style={{ height: 14, width: `${w}%`, borderRadius: 4, background: '#e5e7eb' }} />
            ))}
          </div>
        )}

        {!loading && report && !report.hasData && (
          <div style={{ padding: '24px 0', textAlign: 'center', color: 'var(--muted)', fontSize: 13 }}>
            No cash movements in this period
          </div>
        )}

        {!loading && report && report.hasData && (
          <div className="table-scroll">
            <table className="data-table">
              <caption style={{ position: 'absolute', left: -9999 }}>Cash flow statement for {label}</caption>
              <thead>
                <tr><th scope="col" style={{ textAlign: 'left' }}>Activity</th><th scope="col" className="col-right">Amount</th></tr>
              </thead>
              <tbody>
                <Head title="Operating activities" />
                <Row label="Net income" amount={report.operating.netIncome} money={money} />
                {report.operating.adjustments.map(a => <Row key={a.code + a.name} label={`Add back: ${a.code} ${a.name}`} amount={a.amount} money={money} />)}
                {report.operating.workingCapital.map(a => <Row key={a.code + a.name} label={`${a.code} · ${a.name}`} amount={a.amount} money={money} />)}
                <Total label="Net cash from operating activities" amount={report.operating.total} money={money} />

                <Head title="Investing activities" />
                {report.investing.items.map(a => <Row key={a.code + a.name} label={`${a.code} · ${a.name}`} amount={a.amount} money={money} />)}
                <Total label="Net cash from investing activities" amount={report.investing.total} money={money} />

                <Head title="Financing activities" />
                {report.financing.items.map(a => <Row key={a.code + a.name} label={`${a.code} · ${a.name}`} amount={a.amount} money={money} />)}
                <Total label="Net cash from financing activities" amount={report.financing.total} money={money} />

                {report.uncategorised.items.length > 0 && (
                  <>
                    <Head title="Uncategorised" />
                    {report.uncategorised.items.map(a => <Row key={a.code + a.name} label={`${a.code} · ${a.name}`} amount={a.amount} money={money} />)}
                    <Total label="Total uncategorised" amount={report.uncategorised.total} money={money} />
                  </>
                )}

                <Total label="Net change in cash" amount={report.netChange} money={money} />
                <Row label="Opening cash" amount={report.openingCash} money={money} />
                <Total label="Closing cash" amount={report.closingCash} money={money} />
              </tbody>
            </table>
          </div>
        )}
      </div>
    </AppShell>
  )
}

function Head({ title }: { title: string }) {
  return (
    <tr><th scope="row" colSpan={2} style={{ textAlign: 'left', fontWeight: 700, color: 'var(--navy)', paddingTop: 14 }}>{title}</th></tr>
  )
}
function Row({ label, amount, money }: { label: string; amount: number; money: (c: number) => string }) {
  return (
    <tr>
      <td style={{ paddingLeft: 24, color: 'var(--muted)' }}>{label}</td>
      <td className="col-right">{money(amount)}</td>
    </tr>
  )
}
function Total({ label, amount, money }: { label: string; amount: number; money: (c: number) => string }) {
  return (
    <tr>
      <th scope="row" style={{ textAlign: 'left', fontWeight: 600 }}>{label}</th>
      <td className="col-right amount-primary">{money(amount)}</td>
    </tr>
  )
}
