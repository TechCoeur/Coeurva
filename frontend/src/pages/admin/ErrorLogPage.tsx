import { useCallback, useEffect, useState } from 'react'
import { useAdminAuth } from '../../contexts/AdminAuthContext'
import { useToast } from '../../contexts/ToastContext'
import { adminFetch } from '../../lib/adminApi'

interface ErrorItem {
  id: string; occurredAt: string; severity: string; errorType: string; route: string; message: string; httpStatus: number | null
  tenantId: string | null; tenantName?: string | null; correlationId: string | null; fingerprint: string | null
  triageState: string; triageNote: string | null; count: number; firstSeen: string | null; lastSeen: string | null
}
interface Page { items: ErrorItem[]; total: number; page: number; pageSize: number }
interface Detail { error: ErrorItem; stackTrace: string | null; canSeeStack: boolean }

const when = (iso: string | null) => (iso ? new Date(iso).toLocaleString('en-PH', { dateStyle: 'medium', timeStyle: 'short' }) : '—')

export function ErrorLogPage() {
  const { session } = useAdminAuth()
  const toast = useToast()
  const [data, setData] = useState<Page | null>(null)
  const [failed, setFailed] = useState(false)
  const [page, setPage] = useState(1)
  const [grouped, setGrouped] = useState(true)
  const [severity, setSeverity] = useState('')
  const [state, setState] = useState('open')
  const [q, setQ] = useState('')
  const [route, setRoute] = useState('')
  const [status, setStatus] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [detail, setDetail] = useState<Detail | null>(null)
  const [note, setNote] = useState('')

  const load = useCallback(() => {
    if (!session) return
    setFailed(false)
    adminFetch(session, '/api/admin/logs/errors', { params: { grouped, severity, state, q, route, status, from, to, page, pageSize: 25 } })
      .then(r => r.json()).then(setData).catch(() => setFailed(true))
  }, [session, grouped, severity, state, q, route, status, from, to, page])
  useEffect(() => { load() }, [load])

  async function open(item: ErrorItem) {
    if (!session) return
    try {
      const r = await adminFetch(session, `/api/admin/logs/errors/${item.id}`)
      setDetail(await r.json()); setNote('')
    } catch { toast.error('Could not load the error.') }
  }

  async function triage(newState: 'acknowledged' | 'resolved' | 'open') {
    if (!session || !detail) return
    try {
      await adminFetch(session, `/api/admin/logs/errors/${detail.error.id}/triage`, { method: 'POST', body: JSON.stringify({ state: newState, note: note || null }) })
      toast.success(newState === 'open' ? 'Reopened.' : `Marked ${newState}.`)
      setDetail(null); load()
    } catch { toast.error('Could not update the error.') }
  }

  const pages = data ? Math.max(1, Math.ceil(data.total / data.pageSize)) : 1
  const reset = <T,>(set: (v: T) => void) => (v: T) => { set(v); setPage(1) }

  return (
    <div>
      <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Error Log</h1>
      <p className="text-sm text-slate-500" style={{ marginBottom: 16 }}>Application errors, grouped by cause. Messages are redacted before they are stored.</p>

      <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', marginBottom: 12 }}>
        <input aria-label="Search errors" placeholder="Search message, type or correlation id" value={q} onChange={e => reset(setQ)(e.target.value)} />
        <input aria-label="Route" placeholder="Route contains" value={route} onChange={e => reset(setRoute)(e.target.value)} />
        <input aria-label="Status code" placeholder="HTTP status" inputMode="numeric" style={{ width: 90 }} value={status} onChange={e => reset(setStatus)(e.target.value.replace(/\D/g, ''))} />
        <select aria-label="Severity" value={severity} onChange={e => reset(setSeverity)(e.target.value)}><option value="">Any severity</option><option value="error">Error</option><option value="warning">Warning</option></select>
        <select aria-label="State" value={state} onChange={e => reset(setState)(e.target.value)}><option value="">Any state</option><option value="open">Open</option><option value="acknowledged">Acknowledged</option><option value="resolved">Resolved</option></select>
        <input aria-label="From date" type="date" value={from} onChange={e => reset(setFrom)(e.target.value)} />
        <input aria-label="To date" type="date" value={to} onChange={e => reset(setTo)(e.target.value)} />
        <label><input type="checkbox" checked={grouped} onChange={e => reset(setGrouped)(e.target.checked)} /> Group repeated errors</label>
      </div>

      {failed && <div role="alert" className="admin-table-empty">Could not load the error log. <button onClick={load}>Retry</button></div>}
      {!failed && !data && <div aria-busy="true">Loading…</div>}
      {data && (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead><tr><th className="admin-table-th">Last seen</th><th className="admin-table-th">Type</th><th className="admin-table-th">Route</th><th className="admin-table-th">Message</th><th className="admin-table-th">Status</th>{grouped && <th className="admin-table-th">Count</th>}<th className="admin-table-th">State</th></tr></thead>
            <tbody>
              {data.items.length === 0 && <tr><td colSpan={7} className="admin-table-empty">No errors match these filters.</td></tr>}
              {data.items.map(e => (
                <tr key={e.id} className="admin-table-row" onClick={() => open(e)} style={{ cursor: 'pointer' }}>
                  <td className="admin-table-cell">{when(e.lastSeen ?? e.occurredAt)}</td>
                  <td className="admin-table-cell">{e.errorType}</td>
                  <td className="admin-table-cell">{e.route}</td>
                  <td className="admin-table-cell">{e.message.slice(0, 90)}</td>
                  <td className="admin-table-cell">{e.httpStatus ?? '—'}</td>
                  {grouped && <td className="admin-table-cell" data-testid="error-count">{e.count}</td>}
                  <td className="admin-table-cell">{e.triageState}</td>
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

      {detail && (
        <aside role="dialog" aria-label="Error detail" style={{ position: 'fixed', top: 0, right: 0, bottom: 0, width: 440, background: '#fff', boxShadow: '-8px 0 24px rgba(0,0,0,.15)', padding: 20, overflow: 'auto', zIndex: 60 }}>
          <button onClick={() => setDetail(null)} aria-label="Close">✕</button>
          <h2 style={{ fontWeight: 600 }}>{detail.error.errorType}</h2>
          <dl style={{ fontSize: 13 }}>
            <dt>Route</dt><dd>{detail.error.route}</dd>
            <dt>Message</dt><dd>{detail.error.message}</dd>
            <dt>Tenant</dt><dd>{detail.error.tenantName ?? detail.error.tenantId ?? '—'}</dd>
            <dt>Correlation id</dt><dd data-testid="correlation-id">{detail.error.correlationId ?? '—'}</dd>
            <dt>Occurred</dt><dd>{when(detail.error.occurredAt)}</dd>
          </dl>
          {detail.canSeeStack
            ? <pre aria-label="Stack trace" style={{ fontSize: 11, whiteSpace: 'pre-wrap' }}>{detail.stackTrace ?? 'No stack trace recorded.'}</pre>
            : <p style={{ fontSize: 12, color: '#64748b' }}>Stack traces are visible to portal admins only.</p>}
          <label>Note<textarea aria-label="Triage note" rows={2} value={note} onChange={e => setNote(e.target.value)} /></label>
          <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
            <button onClick={() => triage('acknowledged')}>Acknowledge</button>
            <button onClick={() => triage('resolved')}>Resolve</button>
            {detail.error.triageState !== 'open' && <button onClick={() => triage('open')}>Reopen</button>}
          </div>
        </aside>
      )}
    </div>
  )
}
