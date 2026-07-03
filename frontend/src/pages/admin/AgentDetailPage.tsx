import { useEffect, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface PortalUser {
  id: string
  fullName: string
  email: string
  portalRole: 'admin' | 'support_agent'
  isActive: boolean
  lastLoginAt: string | null
  createdAt: string
  createdByName: string | null
  suspensionReason: string | null
  suspendedAt: string | null
}

interface ActivityEntry {
  performedAt: string
  action: string
  entityType: string
  entityId: string
  tenantId: string | null
  tenantName: string | null
  oldValue: string | null
  newValue: string | null
}

interface ActivitySummary {
  totalActions: number
  planOverrides: number
  suspensions: number
  lastActiveAt: string | null
}

interface ActivityPage {
  totalCount: number
  page: number
  pageSize: number
  entries: ActivityEntry[]
  summary: ActivitySummary
}

const ACTION_TYPES = ['', 'INSERT', 'UPDATE', 'SOFT_DELETE', 'PLAN_OVERRIDE', 'PORTAL_USER_SUSPENDED', 'PORTAL_USER_REINSTATED', 'TENANT_SUSPENDED']

const PRIVILEGED_ACTIONS = new Set(['PLAN_OVERRIDE', 'PORTAL_USER_SUSPENDED', 'TENANT_SUSPENDED'])

const actionBadgeStyle = (action: string): React.CSSProperties => {
  switch (action) {
    case 'INSERT':                 return { backgroundColor: '#dcfce7', color: '#15803d' }
    case 'UPDATE':                  return { backgroundColor: '#dbeafe', color: '#1d4ed8' }
    case 'SOFT_DELETE':             return { backgroundColor: '#fef3c7', color: '#b45309' }
    case 'PLAN_OVERRIDE':           return { backgroundColor: '#fef3c7', color: '#b45309', fontWeight: 700 }
    case 'PORTAL_USER_SUSPENDED':
    case 'TENANT_SUSPENDED':        return { backgroundColor: '#fee2e2', color: '#b91c1c' }
    default:                        return { backgroundColor: '#f1f5f9', color: '#475569' }
  }
}

const actionLabel = (action: string) =>
  action.split('_').map(w => w.charAt(0) + w.slice(1).toLowerCase()).join(' ')

const fmtPHTime = (iso: string) =>
  new Date(iso).toLocaleString('en-PH', {
    timeZone: 'Asia/Manila',
    year: 'numeric', month: 'short', day: 'numeric',
    hour: '2-digit', minute: '2-digit', second: '2-digit',
  })

const fmtDate = (iso: string) =>
  new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' })

function JsonViewer({ label, json }: { label: string; json: string | null }) {
  const [open, setOpen] = useState(false)
  if (!json) return <span style={{ color: '#cbd5e1' }}>—</span>

  let formatted = json
  try { formatted = JSON.stringify(JSON.parse(json), null, 2) } catch { /* keep raw */ }

  return (
    <div>
      <button
        onClick={() => setOpen(o => !o)}
        style={{
          fontSize: 11, padding: '2px 8px', borderRadius: 4, border: '1px solid #e2e8f0',
          background: '#f8fafc', cursor: 'pointer', color: '#475569',
        }}
      >
        {open ? '▲' : '▼'} {label}
      </button>
      {open && (
        <pre style={{
          marginTop: 6, padding: '8px 10px', borderRadius: 6, background: '#1e293b',
          color: '#e2e8f0', fontSize: 11, overflowX: 'auto', maxHeight: 200, whiteSpace: 'pre-wrap',
          wordBreak: 'break-all',
        }}>
          {formatted}
        </pre>
      )}
    </div>
  )
}

function CopyButton({ text }: { text: string }) {
  const [copied, setCopied] = useState(false)
  const copy = () => {
    navigator.clipboard.writeText(text)
    setCopied(true)
    setTimeout(() => setCopied(false), 1500)
  }
  return (
    <button
      onClick={copy}
      title="Copy"
      style={{
        padding: '1px 5px', fontSize: 10, borderRadius: 3, border: '1px solid #e2e8f0',
        background: '#f8fafc', cursor: 'pointer', color: '#94a3b8', flexShrink: 0,
      }}
    >
      {copied ? '✓' : 'copy'}
    </button>
  )
}

const selectStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 10px', borderRadius: 6, border: '1px solid #e2e8f0',
  background: '#fff', color: '#1C1C2A', cursor: 'pointer', minWidth: 150,
}
const inputStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 10px', borderRadius: 6, border: '1px solid #e2e8f0',
  background: '#fff', color: '#1C1C2A',
}
const btnPrimaryStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 14px', borderRadius: 6, border: 'none',
  background: '#14408C', color: '#fff', cursor: 'pointer', fontWeight: 600, alignSelf: 'flex-end',
}
const btnSecondaryStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 14px', borderRadius: 6, border: '1px solid #e2e8f0',
  background: '#fff', color: '#475569', cursor: 'pointer', alignSelf: 'flex-end',
}
const btnExportStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 14px', borderRadius: 6, border: '1px solid #1A7A48',
  background: '#fff', color: '#1A7A48', cursor: 'pointer', fontWeight: 600, alignSelf: 'flex-end',
}

export function AgentDetailPage() {
  const { userId } = useParams<{ userId: string }>()
  const { session } = useAdminAuth()
  const navigate = useNavigate()

  const [agent, setAgent] = useState<PortalUser | null>(null)
  const [agentLoading, setAgentLoading] = useState(true)
  const [agentError, setAgentError] = useState<string | null>(null)

  const [data, setData] = useState<ActivityPage | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)

  const [filterAction, setFilterAction] = useState('')
  const [filterFrom, setFilterFrom] = useState('')
  const [filterTo, setFilterTo] = useState('')
  const [page, setPage] = useState(1)

  const pageSize = 50

  const loadAgent = () => {
    if (!userId || !session) return
    setAgentLoading(true)
    setAgentError(null)
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/portal-users/${userId}`, {
      headers: { Authorization: `Bearer ${session.access_token}` },
    })
      .then(async res => {
        if (res.status === 404) throw new Error('Portal user not found.')
        if (!res.ok) throw new Error('Failed to load agent.')
        return res.json() as Promise<PortalUser>
      })
      .then(setAgent)
      .catch(e => setAgentError(e.message))
      .finally(() => setAgentLoading(false))
  }

  const buildParams = (pg: number) => {
    const p = new URLSearchParams()
    if (filterAction) p.set('action', filterAction)
    if (filterFrom) p.set('fromDate', filterFrom)
    if (filterTo) p.set('toDate', filterTo)
    p.set('page', String(pg))
    p.set('pageSize', String(pageSize))
    return p.toString()
  }

  const loadActivity = (pg: number) => {
    if (!userId || !session) return
    setLoading(true)
    setError(null)
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/portal-users/${userId}/activity?${buildParams(pg)}`, {
      headers: { Authorization: `Bearer ${session.access_token}` },
    })
      .then(async res => {
        if (!res.ok) throw new Error('Failed to load activity log.')
        return res.json() as Promise<ActivityPage>
      })
      .then(setData)
      .catch(e => setError(e.message))
      .finally(() => setLoading(false))
  }

  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(loadAgent, [userId, session])
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { loadActivity(page) }, [userId, session, page, filterAction, filterFrom, filterTo])

  const applyFilters = () => { setPage(1); loadActivity(1) }

  const resetFilters = () => {
    setFilterAction('')
    setFilterFrom('')
    setFilterTo('')
    setPage(1)
  }

  const exportCsv = async () => {
    if (!userId) return
    setExporting(true)
    try {
      const p = new URLSearchParams()
      if (filterAction) p.set('action', filterAction)
      if (filterFrom) p.set('fromDate', filterFrom)
      if (filterTo) p.set('toDate', filterTo)
      const res = await fetch(
        `${import.meta.env.VITE_API_URL}/api/admin/portal-users/${userId}/activity/export?${p}`,
        { headers: { Authorization: `Bearer ${session?.access_token}` } },
      )
      if (!res.ok) throw new Error('Export failed.')
      const blob = await res.blob()
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = `agent-activity-${userId}-${new Date().toISOString().slice(0, 10)}.csv`
      a.click()
      URL.revokeObjectURL(url)
    } catch { /* silently fail — user sees no download */ }
    finally { setExporting(false) }
  }

  const totalPages = data ? Math.ceil(data.totalCount / pageSize) : 1

  if (agentLoading) {
    return (
      <div className="tp-loading">
        <div className="admin-spinner" />
        <span>Loading agent…</span>
      </div>
    )
  }

  if (agentError || !agent) {
    return (
      <div className="tp-error">
        <p>{agentError ?? 'Something went wrong.'}</p>
        <button className="tp-back-btn" onClick={() => navigate('/admin/portal-users')}>← Portal Users</button>
      </div>
    )
  }

  const isPending = !agent.isActive && !agent.lastLoginAt
  const status = agent.isActive ? 'active' : isPending ? 'pending' : 'suspended'
  const initials = agent.fullName.split(' ').filter(Boolean).slice(0, 2).map(w => w[0].toUpperCase()).join('')

  return (
    <div className="tp-page">
      <button className="tp-back-btn" onClick={() => navigate('/admin/portal-users')}>
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
          <polyline points="15 18 9 12 15 6"/>
        </svg>
        Portal Users
      </button>

      {/* Header */}
      <div className="tp-header">
        <div style={{ display: 'flex', alignItems: 'center', gap: 14 }}>
          <div className="admin-agent-avatar" style={{ width: 48, height: 48, fontSize: 16 }}>
            {initials}
          </div>
          <div className="tp-header-main">
            <h1 className="tp-business-name">{agent.fullName}</h1>
            <div className="tp-header-meta">
              <span
                className="admin-role-badge"
                style={agent.portalRole === 'admin'
                  ? { background: 'rgba(28,42,74,0.12)', color: '#1C2A4A' }
                  : { background: 'rgba(217,119,6,0.15)', color: '#D97706' }}
              >
                {agent.portalRole === 'admin' ? 'Admin' : 'Support Agent'}
              </span>
              <span
                className={`admin-status-badge admin-status-badge--${status}`}
                style={isPending ? { background: 'rgba(37,99,235,0.12)', color: '#2563EB' } : undefined}
              >
                {status === 'active' ? 'Active' : status === 'pending' ? 'Pending' : 'Suspended'}
              </span>
            </div>
          </div>
        </div>
        <div className="tp-header-date">
          Member since {fmtDate(agent.createdAt)}
        </div>
      </div>

      {/* Summary stats */}
      {data && (
        <div className="tp-metrics-grid">
          <div className="tp-metric-card">
            <div className="tp-metric-label">Total Actions</div>
            <div className="tp-metric-value">{data.summary.totalActions.toLocaleString()}</div>
          </div>
          <div className="tp-metric-card">
            <div className="tp-metric-label">Plan Overrides</div>
            <div className="tp-metric-value">{data.summary.planOverrides.toLocaleString()}</div>
          </div>
          <div className="tp-metric-card">
            <div className="tp-metric-label">Suspensions</div>
            <div className="tp-metric-value">{data.summary.suspensions.toLocaleString()}</div>
          </div>
          <div className="tp-metric-card">
            <div className="tp-metric-label">Last Active</div>
            <div className="tp-metric-value" style={{ fontSize: 15 }}>
              {data.summary.lastActiveAt ? fmtPHTime(data.summary.lastActiveAt) : '—'}
            </div>
          </div>
        </div>
      )}

      <div className="tp-tab-content">
        {/* Filter bar */}
        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'flex-end' }}>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>Action Type</label>
            <select value={filterAction} onChange={e => setFilterAction(e.target.value)} style={selectStyle}>
              {ACTION_TYPES.map(a => <option key={a} value={a}>{a ? actionLabel(a) : 'All actions'}</option>)}
            </select>
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>From</label>
            <input type="date" value={filterFrom} onChange={e => setFilterFrom(e.target.value)} style={inputStyle} />
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>To</label>
            <input type="date" value={filterTo} onChange={e => setFilterTo(e.target.value)} style={inputStyle} />
          </div>
          <button onClick={applyFilters} style={btnPrimaryStyle}>Apply</button>
          <button onClick={resetFilters} style={btnSecondaryStyle}>Reset</button>
          <div style={{ marginLeft: 'auto' }}>
            <button onClick={exportCsv} disabled={exporting} style={btnExportStyle}>
              {exporting ? 'Exporting…' : '↓ Export CSV'}
            </button>
          </div>
        </div>

        {/* Result count */}
        {data && (
          <div style={{ fontSize: 12, color: '#94a3b8' }}>
            {data.totalCount.toLocaleString()} {data.totalCount === 1 ? 'entry' : 'entries'}
            {data.totalCount > pageSize && ` · page ${page} of ${totalPages}`}
          </div>
        )}

        {/* Table */}
        {loading ? (
          <div className="tp-loading" style={{ paddingTop: '1.5rem' }}>
            <div className="admin-spinner" />
            <span>Loading activity…</span>
          </div>
        ) : error ? (
          <div className="tp-error"><p>{error}</p></div>
        ) : !data || data.entries.length === 0 ? (
          <div className="tp-empty tp-empty--centered">
            <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" style={{ opacity: 0.3 }}>
              <polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>
            </svg>
            <p>No activity found for the selected filters.</p>
          </div>
        ) : (
          <div className="admin-table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th className="admin-table-th" style={{ width: 160 }}>Timestamp (PHT)</th>
                  <th className="admin-table-th" style={{ width: 140 }}>Action</th>
                  <th className="admin-table-th" style={{ width: 110 }}>Entity Type</th>
                  <th className="admin-table-th" style={{ width: 120 }}>Entity ID</th>
                  <th className="admin-table-th">Tenant</th>
                  <th className="admin-table-th" style={{ width: 160 }}>Changes</th>
                </tr>
              </thead>
              <tbody>
                {data.entries.map((e, i) => (
                  <tr
                    key={i}
                    className="admin-table-row"
                    style={PRIVILEGED_ACTIONS.has(e.action) ? { borderLeft: '3px solid #D97706' } : undefined}
                  >
                    <td className="admin-table-cell" style={{ fontFamily: "'JetBrains Mono', monospace", fontSize: 12, color: '#64748b', whiteSpace: 'nowrap' }}>
                      {fmtPHTime(e.performedAt)}
                    </td>
                    <td className="admin-table-cell">
                      <span style={{ ...actionBadgeStyle(e.action), padding: '2px 8px', borderRadius: 12, fontSize: 11, whiteSpace: 'nowrap' }}>
                        {actionLabel(e.action)}
                      </span>
                    </td>
                    <td className="admin-table-cell" style={{ fontSize: 12 }}>{e.entityType}</td>
                    <td className="admin-table-cell">
                      <div style={{ display: 'flex', alignItems: 'center', gap: 4, fontFamily: "'JetBrains Mono', monospace", fontSize: 11, color: '#64748b' }}>
                        <span title={e.entityId}>{e.entityId.slice(0, 8)}…</span>
                        <CopyButton text={e.entityId} />
                      </div>
                    </td>
                    <td className="admin-table-cell">
                      {e.tenantName ? (
                        <div>
                          <div style={{ fontWeight: 500, fontSize: 13 }}>{e.tenantName}</div>
                          {e.tenantId && (
                            <div style={{ fontFamily: "'JetBrains Mono', monospace", fontSize: 11, color: '#94a3b8' }}>
                              {e.tenantId.slice(0, 8)}…
                            </div>
                          )}
                        </div>
                      ) : (
                        <span style={{ color: '#cbd5e1' }}>—</span>
                      )}
                    </td>
                    <td className="admin-table-cell">
                      <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
                        <JsonViewer label="Before" json={e.oldValue} />
                        <JsonViewer label="After" json={e.newValue} />
                      </div>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}

        {/* Pagination */}
        {data && totalPages > 1 && (
          <div style={{ display: 'flex', justifyContent: 'center', gap: 8, paddingTop: 4 }}>
            <button disabled={page <= 1} onClick={() => setPage(p => p - 1)} style={btnSecondaryStyle}>
              ← Prev
            </button>
            <span style={{ fontSize: 13, color: '#64748b', lineHeight: '30px' }}>
              {page} / {totalPages}
            </span>
            <button disabled={page >= totalPages} onClick={() => setPage(p => p + 1)} style={btnSecondaryStyle}>
              Next →
            </button>
          </div>
        )}
      </div>
    </div>
  )
}
