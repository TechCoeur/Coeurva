import { useEffect, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface TenantRow {
  tenantId: string
  businessName: string
  ownerEmail: string | null
  planTier: string | null
  isActive: boolean
  createdAt: string
  userCount: number
}

function CopyButton({ value }: { value: string }) {
  const [copied, setCopied] = useState(false)
  const handle = (e: React.MouseEvent) => {
    e.stopPropagation()
    navigator.clipboard.writeText(value)
    setCopied(true)
    setTimeout(() => setCopied(false), 1500)
  }
  return (
    <button
      onClick={handle}
      title="Copy tenant ID"
      className="admin-copy-btn"
    >
      {copied ? (
        <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
          <polyline points="20 6 9 17 4 12"/>
        </svg>
      ) : (
        <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
          <rect x="9" y="9" width="13" height="13" rx="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/>
        </svg>
      )}
    </button>
  )
}

function SkeletonRow() {
  return (
    <tr className="admin-table-row">
      {[140, 180, 160, 70, 80, 90].map((w, i) => (
        <td key={i} className="admin-table-cell">
          <div className="admin-skeleton" style={{ width: w }} />
        </td>
      ))}
    </tr>
  )
}

export function TenantSearch({ initialPlan = null }: { initialPlan?: string | null }) {
  const { session } = useAdminAuth()
  const navigate = useNavigate()
  const [query, setQuery] = useState('')
  const [plan, setPlan] = useState(initialPlan)
  const [rows, setRows] = useState<TenantRow[]>([])
  const [loading, setLoading] = useState(true)
  const [searched, setSearched] = useState(false)
  const debounceRef = useRef<ReturnType<typeof setTimeout> | null>(null)

  useEffect(() => {
    if (debounceRef.current) clearTimeout(debounceRef.current)

    const trimmed = query.trim()
    const delay = trimmed ? 300 : 0

    if (!trimmed && !plan) {
      setRows([])
      setLoading(false)
      setSearched(false)
      return
    }

    setLoading(true)
    debounceRef.current = setTimeout(async () => {
      try {
        const token = session?.access_token
        const params = new URLSearchParams()
        if (trimmed) params.set('q', trimmed)
        if (plan) params.set('plan', plan)
        const url = `${import.meta.env.VITE_API_URL}/api/admin/tenants?${params.toString()}`
        const res = await fetch(url, { headers: { Authorization: `Bearer ${token}` } })
        if (res.ok) {
          const data = await res.json()
          setRows(data)
        } else {
          setRows([])
        }
      } catch {
        setRows([])
      } finally {
        setLoading(false)
        setSearched(true)
      }
    }, delay)

    return () => {
      if (debounceRef.current) clearTimeout(debounceRef.current)
    }
  }, [query, plan, session])

  const formatDate = (iso: string) =>
    new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' })

  const truncateId = (id: string) => `…${id.slice(-8)}`

  return (
    <div className="admin-tenant-search">
      <div className="admin-search-bar">
        <svg className="admin-search-icon" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
          <circle cx="11" cy="11" r="8"/><line x1="21" y1="21" x2="16.65" y2="16.65"/>
        </svg>
        <input
          type="text"
          className="admin-search-input"
          placeholder="Search by business name, owner email, or tenant ID…"
          value={query}
          onChange={e => setQuery(e.target.value)}
          autoFocus
        />
        {query && (
          <button className="admin-search-clear" onClick={() => setQuery('')}>
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
              <line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/>
            </svg>
          </button>
        )}
      </div>

      {plan && (
        <div className="admin-plan-filter-chip">
          Plan: <strong>{plan}</strong>
          <button onClick={() => setPlan(null)}>
            <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
              <line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/>
            </svg>
          </button>
        </div>
      )}

      {(loading || searched || rows.length > 0) && (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead>
              <tr>
                <th className="admin-table-th">Tenant ID</th>
                <th className="admin-table-th">Business Name</th>
                <th className="admin-table-th">Owner Email</th>
                <th className="admin-table-th">Plan</th>
                <th className="admin-table-th">Status</th>
                <th className="admin-table-th">Created</th>
                <th className="admin-table-th">Users</th>
              </tr>
            </thead>
            <tbody>
              {loading ? (
                Array.from({ length: 5 }).map((_, i) => <SkeletonRow key={i} />)
              ) : rows.length === 0 ? (
                <tr>
                  <td colSpan={7} className="admin-table-empty">
                    {query.trim()
                      ? <>No tenants found for <strong>"{query}"</strong></>
                      : 'No tenants on the platform yet.'}
                  </td>
                </tr>
              ) : (
                rows.map(row => (
                  <tr
                    key={row.tenantId}
                    className="admin-table-row admin-table-row--clickable"
                    onClick={() => navigate(`/admin/tenants/${row.tenantId}`)}
                  >
                    <td className="admin-table-cell admin-table-cell--id">
                      <span title={row.tenantId}>{truncateId(row.tenantId)}</span>
                      <CopyButton value={row.tenantId} />
                    </td>
                    <td className="admin-table-cell admin-table-cell--name">{row.businessName}</td>
                    <td className="admin-table-cell">{row.ownerEmail ?? '—'}</td>
                    <td className="admin-table-cell">{row.planTier ?? '—'}</td>
                    <td className="admin-table-cell">
                      <span className={`admin-status-badge admin-status-badge--${row.isActive ? 'active' : 'suspended'}`}>
                        {row.isActive ? 'Active' : 'Suspended'}
                      </span>
                    </td>
                    <td className="admin-table-cell">{formatDate(row.createdAt)}</td>
                    <td className="admin-table-cell">{row.userCount}</td>
                  </tr>
                ))
              )}
            </tbody>
          </table>
        </div>
      )}

      {!loading && !searched && (
        <div className="admin-search-hint">
          <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" style={{ opacity: 0.3 }}>
            <circle cx="11" cy="11" r="8"/><line x1="21" y1="21" x2="16.65" y2="16.65"/>
          </svg>
          <p>Search by business name, owner email address, or paste a tenant UUID.</p>
        </div>
      )}
    </div>
  )
}
