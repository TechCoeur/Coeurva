import { useEffect, useState } from 'react'
import { AppShell } from '../../components/layout/AppShell'
import { AccountSelector } from '../../components/accounting/AccountSelector'
import { apiClient } from '../../services/apiClient'

interface LedgerEntry {
  id: string
  entryNumber: string
  entryDate: string
  description: string | null
  debitAmount: number
  creditAmount: number
}

interface LedgerResponse {
  accountId: string
  accountCode: string
  accountName: string
  accountType: string
  entries: LedgerEntry[]
}

function toInputDate(d: Date) {
  return d.toISOString().slice(0, 10)
}

export function GeneralLedger() {
  const [accountId, setAccountId] = useState('')
  const today = new Date()
  const firstOfMonth = new Date(today.getFullYear(), today.getMonth(), 1)
  const [dateFrom, setDateFrom] = useState(toInputDate(firstOfMonth))
  const [dateTo, setDateTo]     = useState(toInputDate(today))
  const [data, setData]         = useState<LedgerResponse | null>(null)
  const [loading, setLoading]   = useState(false)
  const [error, setError]       = useState<string | null>(null)

  useEffect(() => {
    if (!accountId) { setData(null); return }
    setLoading(true)
    setError(null)
    apiClient.get<LedgerResponse>('/general-ledger', {
      params: { accountId, dateFrom, dateTo },
    })
      .then(r => setData(r.data))
      .catch(() => setError('Failed to load ledger.'))
      .finally(() => setLoading(false))
  }, [accountId, dateFrom, dateTo])

  // Compute running balance client-side (entries already ordered by date asc from API)
  const debitNormal = data?.accountType === 'asset' || data?.accountType === 'expense'
  const rows = (data?.entries ?? []).reduce<Array<LedgerEntry & { runningBalance: number }>>(
    (acc, e) => {
      const prev = acc.length > 0 ? acc[acc.length - 1].runningBalance : 0
      const runningBalance = prev + (debitNormal
        ? e.debitAmount - e.creditAmount
        : e.creditAmount - e.debitAmount)
      return [...acc, { ...e, runningBalance }]
    },
    [],
  )

  return (
    <AppShell title="Accounting" subtitle="General ledger">
      <div className="page-header">
        <div>
          <div className="page-title">General Ledger</div>
          <div className="page-subtitle">Account activity &amp; running balance</div>
        </div>
      </div>

      <div className="card" style={{ marginBottom: 16 }}>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 180px 180px', gap: 16, alignItems: 'end' }}>
          <div className="field" style={{ marginBottom: 0 }}>
            <label className="field-label">Account</label>
            <AccountSelector value={accountId} onChange={setAccountId} placeholder="Select account to view…" />
          </div>
          <div className="field" style={{ marginBottom: 0 }}>
            <label className="field-label">From</label>
            <input type="date" className="form-input" value={dateFrom} onChange={e => setDateFrom(e.target.value)} />
          </div>
          <div className="field" style={{ marginBottom: 0 }}>
            <label className="field-label">To</label>
            <input type="date" className="form-input" value={dateTo} onChange={e => setDateTo(e.target.value)} />
          </div>
        </div>
      </div>

      {error && <div className="card" style={{ color: 'var(--danger)', marginBottom: 16 }}>{error}</div>}

      {!accountId && !loading && (
        <div className="card" style={{ textAlign: 'center', color: 'var(--muted)', padding: 40 }}>
          Select an account to view its ledger activity.
        </div>
      )}

      {accountId && (
        <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
          {data && (
            <div style={{ padding: '12px 16px 8px', borderBottom: '1px solid var(--border)', display: 'flex', alignItems: 'center', gap: 8 }}>
              <span className="mono" style={{ color: 'var(--muted)', fontSize: 12 }}>{data.accountCode}</span>
              <span style={{ fontWeight: 600 }}>{data.accountName}</span>
              <span style={{ marginLeft: 8, fontSize: 11, color: 'var(--muted)' }}>{data.accountType}</span>
            </div>
          )}
          <div className="table-scroll">
            <table className="data-table">
              <thead>
                <tr>
                  <th>Date</th>
                  <th>Reference</th>
                  <th>Description</th>
                  <th className="col-right">Debit (₱)</th>
                  <th className="col-right">Credit (₱)</th>
                  <th className="col-right">Balance (₱)</th>
                </tr>
              </thead>
              <tbody>
                {loading && (
                  <tr><td colSpan={6} style={{ textAlign: 'center', color: 'var(--muted)', padding: 24 }}>Loading…</td></tr>
                )}
                {!loading && rows.length === 0 && accountId && (
                  <tr><td colSpan={6} style={{ textAlign: 'center', color: 'var(--muted)', padding: 24 }}>No activity in this period.</td></tr>
                )}
                {rows.map(row => (
                  <tr key={row.id}>
                    <td style={{ whiteSpace: 'nowrap' }}>{new Date(row.entryDate).toLocaleDateString('en-PH')}</td>
                    <td>
                      <a href={`/accounting/${row.id}`} className="link mono" style={{ fontSize: 12 }}>
                        {row.entryNumber}
                      </a>
                    </td>
                    <td style={{ color: 'var(--muted)' }}>{row.description ?? '—'}</td>
                    <td className="col-right mono">
                      {row.debitAmount > 0
                        ? (row.debitAmount / 100).toLocaleString('en-PH', { minimumFractionDigits: 2 })
                        : '—'}
                    </td>
                    <td className="col-right mono">
                      {row.creditAmount > 0
                        ? (row.creditAmount / 100).toLocaleString('en-PH', { minimumFractionDigits: 2 })
                        : '—'}
                    </td>
                    <td className="col-right mono" style={{ fontWeight: 500 }}>
                      {(row.runningBalance / 100).toLocaleString('en-PH', { minimumFractionDigits: 2 })}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
    </AppShell>
  )
}
