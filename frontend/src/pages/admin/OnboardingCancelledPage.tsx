import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface CancelledTenant {
  id: string
  businessName: string
  ownerEmail: string
  phone: string | null
  planTier: string
  onboardedByEmail: string | null
  cancelledAt: string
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

export function OnboardingCancelledPage() {
  const { session } = useAdminAuth()
  const navigate    = useNavigate()
  const [rows,    setRows]    = useState<CancelledTenant[]>([])
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/onboarding-cancelled`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(r => r.ok ? r.json() : [])
      .then(setRows)
      .catch(() => setRows([]))
      .finally(() => setLoading(false))
  }, [session])

  const fmt = (iso: string) =>
    new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })

  return (
    <div>
      <button className="admin-back-btn" onClick={() => navigate('/admin/dashboard')}>
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
          <polyline points="15 18 9 12 15 6"/>
        </svg>
        Back to dashboard
      </button>

      <div style={{ marginTop: 16, marginBottom: 24 }}>
        <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Cancelled Onboardings</h1>
        <p className="text-sm text-slate-500">Tenants who chose to cancel their registration during onboarding. Their data has been removed.</p>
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
              <th className="admin-table-th">Cancelled At</th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              Array.from({ length: 4 }).map((_, i) => <SkeletonRow key={i} />)
            ) : rows.length === 0 ? (
              <tr>
                <td colSpan={6} className="admin-table-empty">No cancelled onboardings.</td>
              </tr>
            ) : (
              rows.map(r => (
                <tr key={r.id} className="admin-table-row">
                  <td className="admin-table-cell admin-table-cell--name">{r.businessName}</td>
                  <td className="admin-table-cell">{r.ownerEmail}</td>
                  <td className="admin-table-cell">{r.phone ?? '—'}</td>
                  <td className="admin-table-cell">
                    <span style={{ fontSize: 12, fontWeight: 600, color: '#6B7280', background: '#F1F5F9', padding: '2px 8px', borderRadius: 10 }}>
                      {PLAN_LABEL[r.planTier] ?? r.planTier}
                    </span>
                  </td>
                  <td className="admin-table-cell">{r.onboardedByEmail ?? '—'}</td>
                  <td className="admin-table-cell">{fmt(r.cancelledAt)}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </div>
  )
}
