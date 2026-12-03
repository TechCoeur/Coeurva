import { useEffect, useMemo, useState } from 'react'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { ReportTable, type ReportTableSection } from '../../components/reports/ReportTable'

// ── Types ────────────────────────────────────────────────────────────────────

interface SubAccountSummary {
  id: string
  name: string
}

interface ConsolidatedReportRow {
  accountCode: string
  accountName: string
  accountType: 'Revenue' | 'COGS' | 'Expense'
  amountsBySubAccount: Record<string, number>
  totalAmount: number
}

interface ForeignCurrencyDetail {
  accountCode: string
  accountName: string
  accountType: 'Revenue' | 'COGS' | 'Expense'
  currency: string
  originalAmountCentavos: number
  fxRateUsed: number
  phpEquivalentCentavos: number
}

interface ConsolidatedPLResponse {
  subAccounts: SubAccountSummary[]
  rows: ConsolidatedReportRow[]
  foreignDetails?: ForeignCurrencyDetail[]
}

// FX gain (4040) and FX loss (5060) are reported together under Other Income / (Expenses)
const FX_GAIN_CODE = '4040'
const FX_LOSS_CODE = '5060'
const isFxRow = (r: { accountCode: string }) => r.accountCode === FX_GAIN_CODE || r.accountCode === FX_LOSS_CODE

// ── Date range presets ───────────────────────────────────────────────────────

interface Preset {
  label: string
  from: Date
  to: Date
}

function getPresets(): Preset[] {
  const now = new Date()
  const y = now.getFullYear()
  const m = now.getMonth()

  const startOf = (year: number, month: number) => new Date(year, month, 1)
  const endOf = (year: number, month: number) =>
    new Date(year, month + 1, 0, 23, 59, 59, 999)

  return [
    { label: 'This Month', from: startOf(y, m), to: endOf(y, m) },
    { label: 'Last Month', from: startOf(y, m - 1), to: endOf(y, m - 1) },
    {
      label: 'This Quarter',
      from: startOf(y, Math.floor(m / 3) * 3),
      to: endOf(y, Math.floor(m / 3) * 3 + 2),
    },
    {
      label: 'Last Quarter',
      from: startOf(y, Math.floor(m / 3) * 3 - 3),
      to: endOf(y, Math.floor(m / 3) * 3 - 1),
    },
    { label: 'This Year', from: startOf(y, 0), to: endOf(y, 11) },
    { label: 'Last Year', from: startOf(y - 1, 0), to: endOf(y - 1, 11) },
  ]
}

// ── Helpers ──────────────────────────────────────────────────────────────────

const PARENT_KEY = ''

function fmt(centavos: number | undefined) {
  const n = (centavos ?? 0) / 100
  return new Intl.NumberFormat('en-PH', {
    style: 'currency',
    currency: 'PHP',
    minimumFractionDigits: 2,
  }).format(n)
}

function toIso(d: Date) {
  return d.toISOString()
}

function toInputDate(d: Date) {
  return d.toISOString().slice(0, 10)
}

// ── Component ────────────────────────────────────────────────────────────────

export function ConsolidatedPLPage() {
  const presets = useMemo(() => getPresets(), [])
  const [selectedPreset, setSelectedPreset] = useState(0)
  const [from, setFrom] = useState(presets[0].from)
  const [to, setTo] = useState(presets[0].to)
  const [data, setData] = useState<ConsolidatedPLResponse | null>(null)
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)

  useEffect(() => {
    let cancelled = false
    setLoading(true)
    setError(null)

    apiClient
      .get<ConsolidatedPLResponse>('/api/reports/consolidated/pl', {
        params: { from: toIso(from), to: toIso(to) },
      })
      .then(res => {
        if (!cancelled) setData(res.data)
      })
      .catch(() => {
        if (!cancelled) setError('Failed to load report. Please try again.')
      })
      .finally(() => {
        if (!cancelled) setLoading(false)
      })

    return () => { cancelled = true }
  }, [from, to])

  function applyPreset(idx: number) {
    setSelectedPreset(idx)
    setFrom(presets[idx].from)
    setTo(presets[idx].to)
  }

  async function handleExport() {
    setExporting(true)
    try {
      const res = await apiClient.get('/api/reports/consolidated/pl/export', {
        params: { from: toIso(from), to: toIso(to), format: 'excel' },
        responseType: 'blob',
      })
      const url = URL.createObjectURL(new Blob([res.data]))
      const a = document.createElement('a')
      a.href = url
      a.download = `consolidated-pl-${toInputDate(from)}-to-${toInputDate(to)}.xlsx`
      a.click()
      URL.revokeObjectURL(url)
    } finally {
      setExporting(false)
    }
  }

  // Derive column order: parent first, then sub-accounts
  const columns = useMemo<Array<{ key: string; label: string }>>(() => {
    if (!data) return []
    return [
      { key: PARENT_KEY, label: 'Parent' },
      ...data.subAccounts.map(s => ({ key: s.id, label: s.name })),
    ]
  }, [data])

  // Section subtotals (FX gain/loss rows are reported in their own "Other" section)
  const sectionTotals = useMemo(() => {
    if (!data) return {}
    const totals: Record<string, Record<string, number>> = {
      Revenue: {},
      COGS: {},
      Expense: {},
    }
    for (const row of data.rows) {
      if (isFxRow(row)) continue
      const t = totals[row.accountType]
      if (!t) continue
      for (const [k, v] of Object.entries(row.amountsBySubAccount)) {
        t[k] = (t[k] ?? 0) + v
      }
      t['__total'] = (t['__total'] ?? 0) + row.totalAmount
    }
    return totals
  }, [data])

  // Foreign Exchange Gain / (Loss) per column = FX gain (4040) − FX loss (5060)
  const fxNet = useMemo(() => {
    const result: Record<string, number> = {}
    if (!data) return result
    for (const row of data.rows) {
      if (!isFxRow(row)) continue
      const sign = row.accountCode === FX_GAIN_CODE ? 1 : -1
      for (const [k, v] of Object.entries(row.amountsBySubAccount)) {
        result[k] = (result[k] ?? 0) + sign * v
      }
      result['__total'] = (result['__total'] ?? 0) + sign * row.totalAmount
    }
    return result
  }, [data])
  const hasFxActivity = !!data && data.rows.some(isFxRow)

  // Net income per column = Revenue − COGS − Operating Expenses + Other Income / (Expenses)
  const netIncome = useMemo(() => {
    if (!data) return {}
    const result: Record<string, number> = {}
    for (const row of data.rows) {
      const sign = row.accountType === 'Revenue' ? 1 : -1
      const signed = isFxRow(row) ? (row.accountCode === FX_GAIN_CODE ? 1 : -1) : sign
      for (const [k, v] of Object.entries(row.amountsBySubAccount)) {
        result[k] = (result[k] ?? 0) + signed * v
      }
      result['__total'] = (result['__total'] ?? 0) + signed * row.totalAmount
    }
    return result
  }, [data])

  // Dual-currency detail: foreign-currency amounts with PHP equivalent and rate, totals in PHP
  const fxSections = useMemo<ReportTableSection[]>(() => {
    const details = data?.foreignDetails ?? []
    const titles: Record<string, string> = { Revenue: 'Revenue', COGS: 'Cost of Goods Sold', Expense: 'Operating Expenses' }
    return (['Revenue', 'COGS', 'Expense'] as const)
      .map(type => ({
        key: type,
        title: titles[type],
        rows: details
          .filter(d => d.accountType === type)
          .map(d => ({
            key: `${d.accountCode}-${d.currency}`,
            label: `${d.accountCode} ${d.accountName}`,
            currency: d.currency,
            originalAmountCentavos: d.originalAmountCentavos,
            fxRateUsed: d.fxRateUsed,
            phpEquivalentCentavos: d.phpEquivalentCentavos,
          })),
      }))
      .filter(s => s.rows.length > 0)
  }, [data])

  const sections: Array<{ type: 'Revenue' | 'COGS' | 'Expense'; label: string }> = [
    { type: 'Revenue', label: 'Revenue' },
    { type: 'COGS', label: 'Cost of Goods Sold' },
    { type: 'Expense', label: 'Operating Expenses' },
  ]

  return (
    <AppShell title="Consolidated P&L" subtitle="Sub-account financial reporting">
      <div className="page-header">
        <div>
          <div className="page-title">Consolidated Profit & Loss</div>
          <div className="page-subtitle">All sub-accounts · All figures in PHP</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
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

      {/* Date range controls */}
      <div className="card" style={{ marginBottom: 16, padding: '12px 16px' }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
          <span style={{ fontSize: 12, color: 'var(--muted)', fontWeight: 500 }}>Period:</span>
          {presets.map((p, i) => (
            <button
              key={p.label}
              className={`btn btn-sm ${selectedPreset === i ? 'btn-secondary' : 'btn-ghost'}`}
              onClick={() => applyPreset(i)}
            >
              {p.label}
            </button>
          ))}
          <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginLeft: 8 }}>
            <input
              type="date"
              className="input input-sm"
              value={toInputDate(from)}
              onChange={e => {
                setSelectedPreset(-1)
                setFrom(new Date(e.target.value))
              }}
              style={{ width: 130 }}
            />
            <span style={{ color: 'var(--muted)', fontSize: 12 }}>to</span>
            <input
              type="date"
              className="input input-sm"
              value={toInputDate(to)}
              onChange={e => {
                setSelectedPreset(-1)
                setTo(new Date(e.target.value + 'T23:59:59'))
              }}
              style={{ width: 130 }}
            />
          </div>
        </div>
      </div>

      {/* Report table */}
      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        {loading && (
          <div style={{ padding: 32, textAlign: 'center', color: 'var(--muted)', fontSize: 13 }}>
            Loading report…
          </div>
        )}

        {error && !loading && (
          <div style={{ padding: 32, textAlign: 'center', color: 'var(--danger-fg)', fontSize: 13 }}>
            {error}
          </div>
        )}

        {!loading && !error && data && (
          <div style={{ overflowX: 'auto' }}>
            <table className="data-table" style={{ minWidth: 600 }}>
              <thead>
                <tr>
                  <th
                    style={{
                      position: 'sticky',
                      left: 0,
                      background: 'var(--table-header-bg, #f5f7fa)',
                      zIndex: 2,
                      minWidth: 220,
                    }}
                  >
                    Account
                  </th>
                  {columns.map(col => (
                    <th key={col.key} className="col-right" style={{ minWidth: 130 }}>
                      {col.label}
                    </th>
                  ))}
                  <th className="col-right" style={{ minWidth: 130, fontWeight: 700 }}>
                    Total
                  </th>
                </tr>
              </thead>
              <tbody>
                {sections.map(({ type, label }) => {
                  const sectionRows = data.rows.filter(r => r.accountType === type && !isFxRow(r))
                  const totals = sectionTotals[type] ?? {}
                  if (sectionRows.length === 0) return null
                  return (
                    <>
                      {/* Section header */}
                      <tr key={`section-${type}`} style={{ background: 'var(--info-bg)' }}>
                        <td
                          colSpan={columns.length + 2}
                          style={{
                            position: 'sticky',
                            left: 0,
                            fontWeight: 700,
                            fontSize: 11,
                            textTransform: 'uppercase',
                            letterSpacing: '0.06em',
                            color: 'var(--navy)',
                            padding: '6px 12px',
                          }}
                        >
                          {label}
                        </td>
                      </tr>

                      {/* Account rows */}
                      {sectionRows.map(row => (
                        <tr key={row.accountCode}>
                          <td
                            style={{
                              position: 'sticky',
                              left: 0,
                              background: 'var(--card-bg, #fff)',
                              zIndex: 1,
                              paddingLeft: 24,
                            }}
                          >
                            <span style={{ color: 'var(--muted)', fontSize: 11, marginRight: 6 }}>
                              {row.accountCode}
                            </span>
                            {row.accountName}
                          </td>
                          {columns.map(col => (
                            <td key={col.key} className="col-right" style={{ fontSize: 13 }}>
                              {fmt(row.amountsBySubAccount[col.key])}
                            </td>
                          ))}
                          <td className="col-right" style={{ fontSize: 13 }}>
                            {fmt(row.totalAmount)}
                          </td>
                        </tr>
                      ))}

                      {/* Section subtotal */}
                      <tr
                        key={`subtotal-${type}`}
                        style={{ background: 'var(--surface-alt, #f9fafc)', borderTop: '1px solid var(--border)' }}
                      >
                        <td
                          style={{
                            position: 'sticky',
                            left: 0,
                            background: 'var(--surface-alt, #f9fafc)',
                            zIndex: 1,
                            fontWeight: 600,
                            fontSize: 12,
                            paddingLeft: 12,
                          }}
                        >
                          Total {label}
                        </td>
                        {columns.map(col => (
                          <td key={col.key} className="col-right" style={{ fontWeight: 600, fontSize: 13 }}>
                            {fmt(totals[col.key])}
                          </td>
                        ))}
                        <td className="col-right" style={{ fontWeight: 600, fontSize: 13 }}>
                          {fmt(totals['__total'])}
                        </td>
                      </tr>
                    </>
                  )
                })}

                {/* Other Income / (Expenses) — realized FX gain/loss */}
                {hasFxActivity && (
                  <>
                    <tr key="section-other" style={{ background: 'var(--info-bg)' }}>
                      <td
                        colSpan={columns.length + 2}
                        style={{
                          position: 'sticky',
                          left: 0,
                          fontWeight: 700,
                          fontSize: 11,
                          textTransform: 'uppercase',
                          letterSpacing: '0.06em',
                          color: 'var(--navy)',
                          padding: '6px 12px',
                        }}
                      >
                        Other Income / (Expenses)
                      </td>
                    </tr>
                    <tr key="fx-net">
                      <td
                        style={{
                          position: 'sticky',
                          left: 0,
                          background: 'var(--card-bg, #fff)',
                          zIndex: 1,
                          paddingLeft: 24,
                        }}
                      >
                        Foreign Exchange Gain / (Loss)
                      </td>
                      {columns.map(col => (
                        <td key={col.key} className="col-right" style={{ fontSize: 13 }}>
                          {fmt(fxNet[col.key])}
                        </td>
                      ))}
                      <td className="col-right" style={{ fontSize: 13 }}>{fmt(fxNet['__total'])}</td>
                    </tr>
                  </>
                )}

                {/* Net Income row */}
                <tr style={{ background: 'var(--info-bg)', borderTop: '2px solid var(--navy)' }}>
                  <td
                    style={{
                      position: 'sticky',
                      left: 0,
                      background: 'var(--info-bg)',
                      zIndex: 1,
                      fontWeight: 700,
                      color: 'var(--navy)',
                      fontSize: 13,
                    }}
                  >
                    Net Income
                  </td>
                  {columns.map(col => {
                    const v = netIncome[col.key] ?? 0
                    return (
                      <td
                        key={col.key}
                        className="col-right"
                        style={{
                          fontWeight: 700,
                          fontSize: 13,
                          color: v >= 0 ? 'var(--green, #1A7A48)' : 'var(--danger-fg)',
                        }}
                      >
                        {fmt(v)}
                      </td>
                    )
                  })}
                  <td
                    className="col-right"
                    style={{
                      fontWeight: 700,
                      fontSize: 13,
                      color: (netIncome['__total'] ?? 0) >= 0 ? 'var(--green, #1A7A48)' : 'var(--danger-fg)',
                    }}
                  >
                    {fmt(netIncome['__total'])}
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        )}

        {!loading && !error && data && fxSections.length > 0 && (
          <div style={{ padding: 16, borderTop: '1px solid var(--border)' }}>
            <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 8 }}>Foreign-currency activity</div>
            <ReportTable sections={fxSections} amountHeader="Original amount" />
          </div>
        )}

        {!loading && !error && data && data.rows.length === 0 && (
          <div style={{ padding: 32, textAlign: 'center', color: 'var(--muted)', fontSize: 13 }}>
            No journal entry lines found for this period.
          </div>
        )}
      </div>
    </AppShell>
  )
}
