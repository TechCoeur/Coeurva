import { useCallback, useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { usePermissions } from '../../hooks/usePermissions'
import { money } from '../../utils/money'
import { BillStatusBadge } from './billStatus'

interface BillRow {
  id: string; vendorName: string; billNumber: string; dueDate: string; currency: string
  totalAmount: number; outstanding: number; status: string; isOverdue: boolean
}
interface Page { items: BillRow[]; total: number; page: number; pageSize: number }

const FILTERS = [
  ['', 'All'], ['draft', 'Draft'], ['open', 'Open'], ['partially_paid', 'Partially paid'], ['overdue', 'Overdue'], ['paid', 'Paid'], ['void', 'Void'],
] as const

export function BillsPage() {
  const { can } = usePermissions()
  const [data, setData] = useState<Page | null>(null)
  const [error, setError] = useState(false)
  const [status, setStatus] = useState('')
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)

  const load = useCallback(() => {
    setError(false)
    apiClient.get<Page>('/api/bills', { params: { status: status || undefined, search: search || undefined, page, pageSize: 25 } })
      .then(r => setData(r.data)).catch(() => setError(true))
  }, [status, search, page])
  useEffect(() => { load() }, [load])

  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1

  return (
    <AppShell title="Bills" subtitle="What you owe your vendors">
      <div className="page-header">
        <div><div className="page-title">Bills</div><div className="page-subtitle">Vendor bills and what you owe</div></div>
        {can('create:bill') && <Link className="btn btn-primary" to="/bills/new">New bill</Link>}
      </div>

      <div className="card" style={{ marginBottom: 12, display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'center' }}>
        {FILTERS.map(([value, label]) => (
          <button key={value} className={`btn btn-sm ${status === value ? 'btn-primary' : 'btn-ghost'}`} onClick={() => { setStatus(value); setPage(1) }}>{label}</button>
        ))}
        <input className="form-input" style={{ marginLeft: 'auto', maxWidth: 240 }} aria-label="Search bills" placeholder="Search vendor or bill number"
          value={search} onChange={e => { setSearch(e.target.value); setPage(1) }} />
      </div>

      {error && <div className="alert alert-danger" role="alert">Could not load bills. <button className="btn btn-ghost btn-sm" onClick={load}>Retry</button></div>}
      {!error && !data && <div aria-busy="true">Loading…</div>}
      {data && data.items.length === 0 && (
        <div className="card" style={{ textAlign: 'center', padding: 32 }}>
          <div className="card-title">No bills yet</div>
          <p style={{ color: 'var(--muted)', fontSize: 13 }}>Record what you owe suppliers so you never miss a due date.</p>
          {can('create:bill') && <Link className="btn btn-primary" to="/bills/new">Record your first bill</Link>}
        </div>
      )}
      {data && data.items.length > 0 && (
        <div className="card">
          <div className="table-scroll">
            <table className="data-table">
              <thead><tr><th>Vendor</th><th>Bill #</th><th>Due</th><th>Status</th><th style={{ textAlign: 'right' }}>Total</th><th style={{ textAlign: 'right' }}>Outstanding</th></tr></thead>
              <tbody>
                {data.items.map(b => (
                  <tr key={b.id}>
                    <td>{b.vendorName}</td>
                    <td><Link to={`/bills/${b.id}`}>{b.billNumber}</Link></td>
                    <td>{b.dueDate.slice(0, 10)}</td>
                    <td><BillStatusBadge status={b.status} overdue={b.isOverdue} /></td>
                    <td style={{ textAlign: 'right' }}>{money(b.totalAmount, b.currency)}</td>
                    <td style={{ textAlign: 'right' }}>{b.status === 'draft' || b.status === 'void' ? '—' : money(b.outstanding, b.currency)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {pages > 1 && (
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', marginTop: 8 }}>
              <button className="btn btn-ghost btn-sm" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Previous</button>
              <span style={{ fontSize: 12, alignSelf: 'center' }}>Page {page} of {pages}</span>
              <button className="btn btn-ghost btn-sm" disabled={page >= pages} onClick={() => setPage(p => p + 1)}>Next</button>
            </div>
          )}
        </div>
      )}
    </AppShell>
  )
}
