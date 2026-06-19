import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface Ticket {
  ticketId: string
  tenantId: string
  businessName: string
  ownerEmail: string
  assignedToEmail: string
  message: string | null
  status: string
  createdAt: string
  resolvedAt: string | null
}

function SkeletonRow() {
  return (
    <tr className="admin-table-row">
      {[160, 180, 160, 80, 110].map((w, i) => (
        <td key={i} className="admin-table-cell"><div className="admin-skeleton" style={{ width: w }} /></td>
      ))}
    </tr>
  )
}

export function OnboardingTicketsPage() {
  const { session } = useAdminAuth()
  const navigate    = useNavigate()
  const [tickets,  setTickets]  = useState<Ticket[]>([])
  const [loading,  setLoading]  = useState(true)
  const [filter,   setFilter]   = useState<'open' | 'resolved' | 'all'>('open')

  useEffect(() => {
    setLoading(true)
    const status = filter === 'all' ? '' : `?status=${filter}`
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/onboarding-tickets${status}`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(r => r.ok ? r.json() : [])
      .then(setTickets)
      .catch(() => setTickets([]))
      .finally(() => setLoading(false))
  }, [session, filter])

  const fmt = (iso: string) =>
    new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' })

  return (
    <div>
      <div style={{ display: 'flex', alignItems: 'flex-start', justifyContent: 'space-between', marginBottom: 24 }}>
        <div>
          <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Onboarding Tickets</h1>
          <p className="text-sm text-slate-500">Wrong-information reports from newly registered tenants.</p>
        </div>
        <div className="admin-filter-tabs">
          {(['open', 'resolved', 'all'] as const).map(f => (
            <button
              key={f}
              className={`admin-filter-tab${filter === f ? ' active' : ''}`}
              onClick={() => setFilter(f)}
            >
              {f.charAt(0).toUpperCase() + f.slice(1)}
            </button>
          ))}
        </div>
      </div>

      <div className="admin-table-wrap">
        <table className="admin-table">
          <thead>
            <tr>
              <th className="admin-table-th">Business</th>
              <th className="admin-table-th">Owner Email</th>
              <th className="admin-table-th">Assigned To</th>
              <th className="admin-table-th">Status</th>
              <th className="admin-table-th">Reported</th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              Array.from({ length: 4 }).map((_, i) => <SkeletonRow key={i} />)
            ) : tickets.length === 0 ? (
              <tr>
                <td colSpan={5} className="admin-table-empty">
                  No {filter !== 'all' ? filter : ''} tickets found.
                </td>
              </tr>
            ) : (
              tickets.map(t => (
                <tr
                  key={t.ticketId}
                  className="admin-table-row admin-table-row--clickable"
                  onClick={() => navigate(`/admin/onboarding-tickets/${t.ticketId}`)}
                >
                  <td className="admin-table-cell admin-table-cell--name">{t.businessName}</td>
                  <td className="admin-table-cell">{t.ownerEmail}</td>
                  <td className="admin-table-cell">{t.assignedToEmail}</td>
                  <td className="admin-table-cell">
                    <span className={`admin-status-badge admin-status-badge--${t.status === 'open' ? 'active' : 'resolved'}`}>
                      {t.status === 'open' ? 'Open' : 'Resolved'}
                    </span>
                  </td>
                  <td className="admin-table-cell">{fmt(t.createdAt)}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </div>
  )
}
