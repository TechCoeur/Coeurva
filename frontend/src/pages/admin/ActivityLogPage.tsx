import { useCallback, useEffect, useState } from 'react'
import { useAdminAuth } from '../../contexts/AdminAuthContext'
import { useToast } from '../../contexts/ToastContext'
import { adminFetch } from '../../lib/adminApi'
import { downloadBlob } from '../../utils/download'

interface Row { id: string; occurredAt: string; actorEmail: string | null; actorRole: string | null; action: string; targetType: string | null; targetId: string | null; tenantId: string | null; ipAddress: string | null; httpStatus: number | null }
interface Page { items: Row[]; total: number; page: number; pageSize: number; canExport: boolean }

export function ActivityLogPage() {
  const { session } = useAdminAuth()
  const toast = useToast()
  const [data, setData] = useState<Page | null>(null)
  const [failed, setFailed] = useState(false)
  const [page, setPage] = useState(1)
  const [actor, setActor] = useState('')
  const [action, setAction] = useState('')
  const [tenantId, setTenantId] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')

  const params = { actor, action, tenantId, from, to }
  const load = useCallback(() => {
    if (!session) return
    setFailed(false)
    adminFetch(session, '/api/admin/logs/activity', { params: { actor, action, tenantId, from, to, page, pageSize: 25 } })
      .then(r => r.json()).then(setData).catch(() => setFailed(true))
  }, [session, actor, action, tenantId, from, to, page])
  useEffect(() => { load() }, [load])

  async function exportCsv() {
    if (!session) return
    try {
      const r = await adminFetch(session, '/api/admin/logs/activity/export', { params })
      downloadBlob(await r.blob(), 'admin-activity.csv', 'text/csv')
    } catch { toast.error('Export failed.') }
  }

  const reset = <T,>(set: (v: T) => void) => (v: T) => { set(v); setPage(1) }
  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1

  return (
    <div>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-start', marginBottom: 16 }}>
        <div>
          <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Activity Log</h1>
          <p className="text-sm text-slate-500">What portal users did, and to which tenant. Entries cannot be edited or deleted.</p>
        </div>
        {data?.canExport && <button className="admin-onboard-btn" onClick={exportCsv}>Export CSV</button>}
      </div>

      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 12 }}>
        <input aria-label="Actor" placeholder="Actor email" value={actor} onChange={e => reset(setActor)(e.target.value)} />
        <input aria-label="Action" placeholder="Action contains" value={action} onChange={e => reset(setAction)(e.target.value)} />
        <input aria-label="Tenant id" placeholder="Tenant id" value={tenantId} onChange={e => reset(setTenantId)(e.target.value.trim())} />
        <input aria-label="From date" type="date" value={from} onChange={e => reset(setFrom)(e.target.value)} />
        <input aria-label="To date" type="date" value={to} onChange={e => reset(setTo)(e.target.value)} />
      </div>

      {failed && <div role="alert" className="admin-table-empty">Could not load the activity log. <button onClick={load}>Retry</button></div>}
      {!failed && !data && <div aria-busy="true">Loading…</div>}
      {data && (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead><tr><th className="admin-table-th">Time</th><th className="admin-table-th">Actor</th><th className="admin-table-th">Action</th><th className="admin-table-th">Target</th><th className="admin-table-th">IP</th><th className="admin-table-th">Result</th></tr></thead>
            <tbody>
              {data.items.length === 0 && <tr><td colSpan={6} className="admin-table-empty">No activity matches these filters.</td></tr>}
              {data.items.map(r => (
                <tr key={r.id} className="admin-table-row">
                  <td className="admin-table-cell">{new Date(r.occurredAt).toLocaleString('en-PH', { dateStyle: 'medium', timeStyle: 'short' })}</td>
                  <td className="admin-table-cell">{r.actorEmail ?? '—'}{r.actorRole ? ` (${r.actorRole})` : ''}</td>
                  <td className="admin-table-cell">{r.action}</td>
                  <td className="admin-table-cell">{r.targetType ?? '—'} {r.targetId ?? ''}</td>
                  <td className="admin-table-cell">{r.ipAddress ?? '—'}</td>
                  <td className="admin-table-cell">{r.httpStatus ?? '—'}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {pages > 1 && (
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', padding: 8 }}>
              <button disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Previous</button>
              <span>Page {page} of {pages}</span>
              <button disabled={page >= pages} onClick={() => setPage(p => p + 1)}>Next</button>
            </div>
          )}
        </div>
      )}
    </div>
  )
}
