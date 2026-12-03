import { useEffect, useMemo, useState } from 'react'
import {
  BarChart,
  Bar,
  XAxis,
  YAxis,
  CartesianGrid,
  Tooltip,
  Legend,
  ResponsiveContainer,
} from 'recharts'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { ReportTable, type ReportTableSection } from '../../components/reports/ReportTable'

// ── Types ────────────────────────────────────────────────────────────────────

interface ArAgingBucketSummary {
  currentCentavos: number
  days31_60Centavos: number
  days61_90Centavos: number
  days90PlusCentavos: number
}

interface ArAgingItem {
  invoiceId: string
  invoiceNumber: string
  clientName: string | null
  issuedDate: string
  dueDate: string | null
  currency: string
  amount: number
  phpEquivalentCentavos: number
  daysOverdue: number
  bucket: string
  fxRateUsed?: number | null
  unrealizedGainCentavos?: number
  unrealizedLossCentavos?: number
}

interface ArAgingResponse {
  summary: ArAgingBucketSummary
  items: ArAgingItem[]
  totalUnrealizedGainCentavos?: number
  totalUnrealizedLossCentavos?: number
}

// ── Helpers ──────────────────────────────────────────────────────────────────

const BUCKETS = ['current', '31-60', '61-90', '90+'] as const

const BUCKET_LABELS: Record<string, string> = {
  current: 'Current (0–30d)',
  '31-60': '31–60 Days',
  '61-90': '61–90 Days',
  '90+': '90+ Days',
}

const BUCKET_COLORS: Record<string, string> = {
  current: '#1A7A48',
  '31-60': '#F59E0B',
  '61-90': '#EF6820',
  '90+': '#DC2626',
}

function fmt(centavos: number) {
  return new Intl.NumberFormat('en-PH', {
    style: 'currency',
    currency: 'PHP',
    minimumFractionDigits: 2,
  }).format(centavos / 100)
}

function fmtRaw(amount: number, currency: string) {
  return new Intl.NumberFormat('en-PH', {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  }).format(amount) + ' ' + currency
}

function toInputDate(d: Date) {
  return d.toISOString().slice(0, 10)
}


function bucketCentavos(s: ArAgingBucketSummary, bucket: string): number {
  switch (bucket) {
    case 'current': return s.currentCentavos
    case '31-60':   return s.days31_60Centavos
    case '61-90':   return s.days61_90Centavos
    case '90+':     return s.days90PlusCentavos
    default:        return 0
  }
}

function summaryTotal(s: ArAgingBucketSummary): number {
  return s.currentCentavos + s.days31_60Centavos + s.days61_90Centavos + s.days90PlusCentavos
}

// ── Component ────────────────────────────────────────────────────────────────

export function ArAgingPage() {
  const [asOf, setAsOf] = useState(toInputDate(new Date()))
  const [data, setData] = useState<ArAgingResponse | null>(null)
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)
  const [activeBucket, setActiveBucket] = useState<string | null>(null)
  const [selected, setSelected] = useState<Set<string>>(new Set())
  const [sending, setSending] = useState(false)
  const [sendResult, setSendResult] = useState<string | null>(null)
  const [sortKey, setSortKey] = useState<'daysOverdue' | 'phpEquivalentCentavos'>('daysOverdue')
  const [sortDir, setSortDir] = useState<'asc' | 'desc'>('desc')

  useEffect(() => {
    let cancelled = false
    setLoading(true)
    setError(null)
    setSelected(new Set())
    setSendResult(null)

    apiClient
      .get<ArAgingResponse>('/api/reports/ar-aging', { params: { asOf } })
      .then(res => { if (!cancelled) setData(res.data) })
      .catch(() => { if (!cancelled) setError('Failed to load AR aging report.') })
      .finally(() => { if (!cancelled) setLoading(false) })

    return () => { cancelled = true }
  }, [asOf])

  const chartData = useMemo(() => {
    if (!data) return []
    return [
      {
        name: 'AR Aging',
        'Current (0–30d)': data.summary.currentCentavos / 100,
        '31–60 Days':      data.summary.days31_60Centavos / 100,
        '61–90 Days':      data.summary.days61_90Centavos / 100,
        '90+ Days':        data.summary.days90PlusCentavos / 100,
      },
    ]
  }, [data])

  const filteredItems = useMemo(() => {
    if (!data) return []
    const items = activeBucket ? data.items.filter(i => i.bucket === activeBucket) : data.items
    return [...items].sort((a, b) => {
      const av = a[sortKey]
      const bv = b[sortKey]
      return sortDir === 'asc' ? av - bv : bv - av
    })
  }, [data, activeBucket, sortKey, sortDir])

  // Dual-currency view of foreign receivables: original amount, PHP equivalent @ rate, totals in PHP
  const fxSections = useMemo<ReportTableSection[]>(() => {
    if (!data) return []
    return BUCKETS.map(bucket => ({
      key: bucket,
      title: BUCKET_LABELS[bucket],
      rows: data.items
        .filter(i => i.bucket === bucket && i.currency !== 'PHP' && i.fxRateUsed != null)
        .map(i => ({
          key: i.invoiceId,
          label: `${i.invoiceNumber}${i.clientName ? ` — ${i.clientName}` : ''}`,
          currency: i.currency,
          originalAmountCentavos: Math.round(i.amount * 100),
          fxRateUsed: i.fxRateUsed,
          phpEquivalentCentavos: i.phpEquivalentCentavos,
        })),
    })).filter(s => s.rows.length > 0)
  }, [data])

  function toggleSort(key: typeof sortKey) {
    if (sortKey === key) {
      setSortDir(d => (d === 'asc' ? 'desc' : 'asc'))
    } else {
      setSortKey(key)
      setSortDir('desc')
    }
  }

  function toggleSelect(id: string) {
    setSelected(prev => {
      const next = new Set(prev)
      if (next.has(id)) { next.delete(id) } else { next.add(id) }
      return next
    })
  }

  function toggleSelectAll() {
    const overdueIds = filteredItems
      .filter(i => i.bucket !== 'current')
      .map(i => i.invoiceId)
    if (overdueIds.every(id => selected.has(id))) {
      setSelected(new Set())
    } else {
      setSelected(new Set(overdueIds))
    }
  }

  async function handleExport() {
    setExporting(true)
    try {
      const res = await apiClient.get('/api/reports/ar-aging/export', {
        params: { asOf, format: 'excel' },
        responseType: 'blob',
      })
      const url = URL.createObjectURL(new Blob([res.data]))
      const a = document.createElement('a')
      a.href = url
      a.download = `ar-aging-${asOf}.xlsx`
      a.click()
      URL.revokeObjectURL(url)
    } finally {
      setExporting(false)
    }
  }

  async function handleSendReminders() {
    if (selected.size === 0) return
    setSending(true)
    setSendResult(null)
    try {
      const res = await apiClient.post<{ sent: number }>('/api/reports/ar-aging/remind', {
        invoiceIds: Array.from(selected),
      })
      setSendResult(`Sent ${res.data.sent} reminder${res.data.sent !== 1 ? 's' : ''}.`)
      setSelected(new Set())
    } catch {
      setSendResult('Failed to send reminders. Please try again.')
    } finally {
      setSending(false)
    }
  }

  const summaryCards = data
    ? BUCKETS.map(b => ({
        bucket: b,
        label: BUCKET_LABELS[b],
        centavos: bucketCentavos(data.summary, b),
        color: BUCKET_COLORS[b],
      }))
    : []

  const overdueInView = filteredItems.filter(i => i.bucket !== 'current')

  return (
    <AppShell title="AR Aging" subtitle="Accounts receivable aging report">
      <div className="page-header">
        <div>
          <div className="page-title">AR Aging</div>
          <div className="page-subtitle">Outstanding receivables by age</div>
        </div>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <label style={{ fontSize: 12, color: 'var(--muted)', fontWeight: 500 }}>As of</label>
          <input
            type="date"
            className="input input-sm"
            value={asOf}
            onChange={e => setAsOf(e.target.value)}
            style={{ width: 140 }}
          />
          <button
            className="btn btn-ghost btn-sm"
            onClick={handleExport}
            disabled={exporting || !data}
          >
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round">
              <path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/>
              <polyline points="7 10 12 15 17 10"/>
              <line x1="12" y1="15" x2="12" y2="3"/>
            </svg>
            {exporting ? 'Exporting…' : 'Export Excel'}
          </button>
        </div>
      </div>

      {/* Summary cards */}
      <div className="grid-4" style={{ marginBottom: 16, gridTemplateColumns: 'repeat(4, 1fr)' }}>
        {loading
          ? BUCKETS.map(b => (
              <div key={b} className="card" style={{ padding: '16px 20px' }}>
                <div style={{ height: 36, background: 'var(--surface-alt)', borderRadius: 4, marginBottom: 8 }} />
                <div style={{ height: 24, background: 'var(--surface-alt)', borderRadius: 4, width: '60%' }} />
              </div>
            ))
          : summaryCards.map(({ bucket, label, centavos, color }) => (
              <button
                key={bucket}
                className={`card${activeBucket === bucket ? ' active' : ''}`}
                style={{
                  padding: '16px 20px',
                  textAlign: 'left',
                  cursor: 'pointer',
                  border: activeBucket === bucket ? `2px solid ${color}` : '1px solid var(--border)',
                  background: activeBucket === bucket ? 'var(--info-bg)' : undefined,
                }}
                onClick={() => setActiveBucket(activeBucket === bucket ? null : bucket)}
              >
                <div style={{ fontSize: 11, color: 'var(--muted)', fontWeight: 600, textTransform: 'uppercase', letterSpacing: '0.05em', marginBottom: 6 }}>
                  {label}
                </div>
                <div style={{ fontSize: 18, fontWeight: 700, color }}>
                  {fmt(centavos)}
                </div>
              </button>
            ))}
      </div>

      {/* Chart + total */}
      {data && (
        <div className="grid-2" style={{ marginBottom: 16 }}>
          <div className="card">
            <div className="card-header">
              <span className="card-title">Aging Distribution</span>
            </div>
            <ResponsiveContainer width="100%" height={180}>
              <BarChart data={chartData} layout="vertical" margin={{ left: 8, right: 24, top: 8, bottom: 8 }}>
                <CartesianGrid strokeDasharray="3 3" horizontal={false} />
                <XAxis
                  type="number"
                  tickFormatter={v => `₱${(v / 1000).toFixed(0)}k`}
                  tick={{ fontSize: 11 }}
                />
                <YAxis type="category" dataKey="name" hide />
                <Tooltip
                  formatter={(value) => [
                    new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' }).format(Number(value)),
                    '',
                  ]}
                />
                <Legend iconType="square" iconSize={10} wrapperStyle={{ fontSize: 11 }} />
                <Bar dataKey="Current (0–30d)" stackId="a" fill={BUCKET_COLORS['current']} />
                <Bar dataKey="31–60 Days"     stackId="a" fill={BUCKET_COLORS['31-60']} />
                <Bar dataKey="61–90 Days"     stackId="a" fill={BUCKET_COLORS['61-90']} />
                <Bar dataKey="90+ Days"       stackId="a" fill={BUCKET_COLORS['90+']} radius={[0, 4, 4, 0]} />
              </BarChart>
            </ResponsiveContainer>
          </div>

          <div className="card">
            <div className="card-header">
              <span className="card-title">Summary</span>
            </div>
            {summaryCards.map(({ bucket, label, centavos, color }) => (
              <div
                key={bucket}
                style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 10, fontSize: 13 }}
              >
                <span style={{ color: 'var(--muted)' }}>{label}</span>
                <span style={{ fontWeight: 600, color }}>{fmt(centavos)}</span>
              </div>
            ))}
            <div style={{ borderTop: '1px solid var(--border)', paddingTop: 10, marginTop: 4, display: 'flex', justifyContent: 'space-between', fontSize: 14 }}>
              <span style={{ fontWeight: 700 }}>Total Outstanding</span>
              <span style={{ fontWeight: 700, color: 'var(--navy)' }}>{fmt(summaryTotal(data.summary))}</span>
            </div>
          </div>
        </div>
      )}

      {/* Bulk action bar */}
      {selected.size > 0 && (
        <div
          style={{
            display: 'flex',
            alignItems: 'center',
            gap: 12,
            padding: '10px 16px',
            background: 'var(--info-bg)',
            border: '1px solid var(--navy)',
            borderRadius: 8,
            marginBottom: 12,
            fontSize: 13,
          }}
        >
          <span style={{ fontWeight: 600, color: 'var(--navy)' }}>{selected.size} invoice{selected.size !== 1 ? 's' : ''} selected</span>
          <button
            className="btn btn-secondary btn-sm"
            onClick={handleSendReminders}
            disabled={sending}
          >
            {sending ? 'Sending…' : 'Send Payment Reminders'}
          </button>
          <button className="btn btn-ghost btn-sm" onClick={() => setSelected(new Set())}>
            Clear
          </button>
          {sendResult && (
            <span style={{ color: sendResult.startsWith('Sent') ? 'var(--green)' : 'var(--danger-fg)', fontSize: 12 }}>
              {sendResult}
            </span>
          )}
        </div>
      )}

      {/* Detail table */}
      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        <div className="card-header" style={{ padding: '12px 16px' }}>
          <span className="card-title">
            {activeBucket ? BUCKET_LABELS[activeBucket] : 'All Invoices'}
            {data && <span style={{ color: 'var(--muted)', fontWeight: 400, marginLeft: 6 }}>({filteredItems.length})</span>}
          </span>
          {activeBucket && (
            <button className="card-action" onClick={() => setActiveBucket(null)}>
              Show all
            </button>
          )}
        </div>

        {loading && (
          <div style={{ padding: 32, textAlign: 'center', color: 'var(--muted)', fontSize: 13 }}>
            Loading…
          </div>
        )}

        {error && !loading && (
          <div style={{ padding: 32, textAlign: 'center', color: 'var(--danger-fg)', fontSize: 13 }}>
            {error}
          </div>
        )}

        {!loading && !error && data && (
          <div style={{ overflowX: 'auto' }}>
            <table className="data-table">
              <thead>
                <tr>
                  <th style={{ width: 36 }}>
                    <input
                      type="checkbox"
                      checked={overdueInView.length > 0 && overdueInView.every(i => selected.has(i.invoiceId))}
                      onChange={toggleSelectAll}
                      title="Select all overdue"
                    />
                  </th>
                  <th>Client</th>
                  <th>Invoice #</th>
                  <th>Issued</th>
                  <th>Due</th>
                  <th>Currency</th>
                  <th className="col-right">Amount</th>
                  <th
                    className="col-right"
                    style={{ cursor: 'pointer', userSelect: 'none' }}
                    onClick={() => toggleSort('phpEquivalentCentavos')}
                  >
                    PHP Equiv {sortKey === 'phpEquivalentCentavos' ? (sortDir === 'desc' ? '↓' : '↑') : ''}
                  </th>
                  <th
                    className="col-right"
                    style={{ cursor: 'pointer', userSelect: 'none' }}
                    onClick={() => toggleSort('daysOverdue')}
                  >
                    Days Overdue {sortKey === 'daysOverdue' ? (sortDir === 'desc' ? '↓' : '↑') : ''}
                  </th>
                  <th className="col-right">Unrealized FX</th>
                  <th>Bucket</th>
                </tr>
              </thead>
              <tbody>
                {filteredItems.length === 0 && (
                  <tr>
                    <td colSpan={11} style={{ textAlign: 'center', color: 'var(--muted)', padding: 32 }}>
                      No outstanding invoices found.
                    </td>
                  </tr>
                )}
                {filteredItems.map(item => {
                  const isOverdue = item.bucket !== 'current'
                  const bucketColor = BUCKET_COLORS[item.bucket] ?? 'var(--muted)'
                  return (
                    <tr
                      key={item.invoiceId}
                      style={{ background: selected.has(item.invoiceId) ? 'var(--info-bg)' : undefined }}
                    >
                      <td>
                        {isOverdue && (
                          <input
                            type="checkbox"
                            checked={selected.has(item.invoiceId)}
                            onChange={() => toggleSelect(item.invoiceId)}
                          />
                        )}
                      </td>
                      <td style={{ fontWeight: 500 }}>{item.clientName ?? '—'}</td>
                      <td style={{ color: 'var(--muted)', fontSize: 12 }}>{item.invoiceNumber}</td>
                      <td style={{ fontSize: 12 }}>{item.issuedDate.slice(0, 10)}</td>
                      <td style={{ fontSize: 12 }}>{item.dueDate ? item.dueDate.slice(0, 10) : '—'}</td>
                      <td style={{ fontSize: 12 }}>{item.currency}</td>
                      <td className="col-right" style={{ fontSize: 13 }}>{fmtRaw(item.amount, item.currency)}</td>
                      <td className="col-right" style={{ fontSize: 13, fontWeight: 500 }}>
                        {fmt(item.phpEquivalentCentavos)}
                        {item.fxRateUsed != null && item.currency !== 'PHP' && (
                          <div style={{ fontSize: 11, fontWeight: 400, color: 'var(--muted)' }}>
                            @ ₱{item.fxRateUsed.toFixed(2)}/{item.currency}
                          </div>
                        )}
                      </td>
                      <td className="col-right" style={{ fontSize: 13, color: isOverdue ? bucketColor : 'var(--muted)' }}>
                        {item.daysOverdue > 0 ? item.daysOverdue : '—'}
                      </td>
                      <td className="col-right" style={{ fontSize: 12 }}>
                        {(() => {
                          const gain = item.unrealizedGainCentavos ?? 0
                          const loss = item.unrealizedLossCentavos ?? 0
                          if (gain === 0 && loss === 0) return <span style={{ color: 'var(--muted)' }}>—</span>
                          return (
                            <>
                              <div style={{ color: gain > 0 ? 'var(--green, #1A7A48)' : 'var(--danger-fg, #DC2626)', fontWeight: 500 }}>
                                {gain > 0 ? `+${fmt(gain)}` : `(${fmt(loss)})`}
                              </div>
                              <div style={{ fontSize: 10, color: 'var(--muted)' }}>
                                Unrealized {gain > 0 ? 'gain' : 'loss'}
                              </div>
                            </>
                          )
                        })()}
                      </td>
                      <td>
                        <span
                          style={{
                            display: 'inline-block',
                            padding: '2px 8px',
                            borderRadius: 12,
                            fontSize: 11,
                            fontWeight: 600,
                            background: bucketColor + '22',
                            color: bucketColor,
                          }}
                        >
                          {BUCKET_LABELS[item.bucket]}
                        </span>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>
        )}

        {data && fxSections.length > 0 && (
          <div style={{ padding: 16, borderTop: '1px solid var(--border)' }}>
            <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 8 }}>Foreign-currency receivables</div>
            <ReportTable sections={fxSections} grandTotalLabel="Total Foreign Receivables" amountHeader="Outstanding" />
          </div>
        )}
      </div>
    </AppShell>
  )
}
