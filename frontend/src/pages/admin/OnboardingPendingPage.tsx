import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface PendingTenant {
  tenantId: string
  businessName: string
  ownerEmail: string
  phone: string | null
  planTier: string
  onboardedByEmail: string | null
  hasOpenTicket: boolean
  createdAt: string
}

const PLAN_LABEL: Record<string, string> = {
  starter: 'Starter', pro: 'Pro', business: 'Business', enterprise: 'Enterprise',
}

function SkeletonRow() {
  return (
    <tr className="admin-table-row">
      {[160, 180, 120, 100, 140, 110].map((w, i) => (
        <td key={i} className="admin-table-cell"><div className="admin-skeleton" style={{ width: w }} /></td>
      ))}
    </tr>
  )
}

export function OnboardingPendingPage() {
  const { session } = useAdminAuth()
  const navigate    = useNavigate()
  const [rows,    setRows]    = useState<PendingTenant[]>([])
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/onboarding-pending`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(r => r.ok ? r.json() : [])
      .then(setRows)
      .catch(() => setRows([]))
      .finally(() => setLoading(false))
  }, [session])

  const fmt = (iso: string) =>
    new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' })

  return (
    <div>
      <button className="admin-back-btn" onClick={() => navigate('/admin/dashboard')}>
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
          <polyline points="15 18 9 12 15 6"/>
        </svg>
        Back to dashboard
      </button>

      <div style={{ marginTop: 16, marginBottom: 24 }}>
        <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Pending Onboarding</h1>
        <p className="text-sm text-slate-500">Tenants registered by support but who have not yet completed their onboarding.</p>
      </div>

      <div className="admin-table-wrap">
        <table className="admin-table">
          <thead>
            <tr>
              <th className="admin-table-th">Business</th>
              <th className="admin-table-th">Owner Email</th>
              <th className="admin-table-th">Phone</th>
              <th className="admin-table-th">Plan</th>
              <th className="admin-table-th">Registered By</th>
              <th className="admin-table-th">Status</th>
              <th className="admin-table-th">Registered</th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              Array.from({ length: 4 }).map((_, i) => <SkeletonRow key={i} />)
            ) : rows.length === 0 ? (
              <tr>
                <td colSpan={7} className="admin-table-empty">No pending onboardings — all tenants are fully set up.</td>
              </tr>
            ) : (
              rows.map(r => (
                <tr
                  key={r.tenantId}
                  className="admin-table-row admin-table-row--clickable"
                  onClick={() => r.hasOpenTicket
                    ? navigate('/admin/onboarding-tickets')
                    : navigate(`/admin/tenants/${r.tenantId}`)
                  }
                >
                  <td className="admin-table-cell admin-table-cell--name">{r.businessName}</td>
                  <td className="admin-table-cell">{r.ownerEmail}</td>
                  <td className="admin-table-cell">{r.phone ?? '—'}</td>
                  <td className="admin-table-cell">
                    <span style={{ fontSize: 12, fontWeight: 600, color: '#1E40AF', background: '#DBEAFE', padding: '2px 8px', borderRadius: 10 }}>
                      {PLAN_LABEL[r.planTier] ?? r.planTier}
                    </span>
                  </td>
                  <td className="admin-table-cell">{r.onboardedByEmail ?? '—'}</td>
                  <td className="admin-table-cell">
                    {r.hasOpenTicket ? (
                      <span className="admin-status-badge admin-status-badge--active" style={{ background: '#FFF7ED', color: '#C2410C', borderColor: '#FED7AA' }}>
                        Wrong info reported
                      </span>
                    ) : (
                      <span className="admin-status-badge" style={{ background: '#F1F5F9', color: '#64748B' }}>
                        Awaiting setup
                      </span>
                    )}
                  </td>
                  <td className="admin-table-cell">{fmt(r.createdAt)}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </div>
  )
}
