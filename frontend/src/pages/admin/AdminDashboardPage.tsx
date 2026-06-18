import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface DashboardStats {
  totalTenants: number
  activeTenants: number
  suspendedTenants: number
  newTenantsThisMonth: number
  totalUsers: number
}

interface RecentTenant {
  tenantId: string
  businessName: string
  ownerEmail: string | null
  planTier: string | null
  isActive: boolean
  createdAt: string
  userCount: number
}

function StatCard({ label, value, sub, accent }: {
  label: string
  value: number | string
  sub?: string
  accent?: 'green' | 'red' | 'blue' | 'default'
}) {
  const accentColor = {
    green: '#1A7A48',
    red: '#dc2626',
    blue: '#14408C',
    default: '#1C2A4A',
  }[accent ?? 'default']

  return (
    <div className="admin-stat-card">
      <div className="admin-stat-label">{label}</div>
      <div className="admin-stat-value" style={{ color: accentColor }}>{value}</div>
      {sub && <div className="admin-stat-sub">{sub}</div>}
    </div>
  )
}

function SkeletonStatCard() {
  return (
    <div className="admin-stat-card">
      <div className="admin-skeleton" style={{ width: 90, height: 13, marginBottom: 12 }} />
      <div className="admin-skeleton" style={{ width: 56, height: 28 }} />
    </div>
  )
}

function SkeletonRow() {
  return (
    <tr className="admin-table-row">
      {[140, 180, 160, 70, 80, 90, 50].map((w, i) => (
        <td key={i} className="admin-table-cell">
          <div className="admin-skeleton" style={{ width: w }} />
        </td>
      ))}
    </tr>
  )
}

export function AdminDashboardPage() {
  const { session } = useAdminAuth()
  const navigate = useNavigate()
  const [stats, setStats] = useState<DashboardStats | null>(null)
  const [recentTenants, setRecentTenants] = useState<RecentTenant[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    async function load() {
      try {
        const res = await fetch(
          `${import.meta.env.VITE_API_URL}/api/admin/dashboard`,
          { headers: { Authorization: `Bearer ${session?.access_token}` } },
        )
        if (!res.ok) throw new Error(`HTTP ${res.status}`)
        const data = await res.json()
        setStats(data.stats)
        setRecentTenants(data.recentTenants)
      } catch (e) {
        setError('Failed to load dashboard data.')
      } finally {
        setLoading(false)
      }
    }
    if (session) load()
  }, [session])

  const formatDate = (iso: string) =>
    new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' })

  const monthName = new Date().toLocaleString('en-US', { month: 'long' })

  return (
    <div>
      <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Dashboard</h1>
      <p className="text-sm text-slate-500 mb-6">Platform overview for the TechCoeur Support Portal.</p>

      {/* Stat cards */}
      <div className="admin-stat-grid">
        {loading ? (
          Array.from({ length: 5 }).map((_, i) => <SkeletonStatCard key={i} />)
        ) : stats ? (
          <>
            <StatCard label="Total Tenants" value={stats.totalTenants} accent="blue" />
            <StatCard label="Active Tenants" value={stats.activeTenants} accent="green" />
            <StatCard label="Suspended" value={stats.suspendedTenants} accent={stats.suspendedTenants > 0 ? 'red' : 'default'} />
            <StatCard label={`New in ${monthName}`} value={stats.newTenantsThisMonth} accent="blue" />
            <StatCard label="Total Users" value={stats.totalUsers} />
          </>
        ) : (
          <>
            <StatCard label="Total Tenants" value="—" />
            <StatCard label="Active Tenants" value="—" />
            <StatCard label="Suspended" value="—" />
            <StatCard label={`New in ${monthName}`} value="—" />
            <StatCard label="Total Users" value="—" />
          </>
        )}
      </div>

      {/* Recent tenants */}
      <div className="admin-section-header">
        <h2 className="admin-section-title">Recently Joined Tenants</h2>
      </div>

      <div className="admin-table-wrap">
        <table className="admin-table">
          <thead>
            <tr>
              <th className="admin-table-th">Business Name</th>
              <th className="admin-table-th">Owner Email</th>
              <th className="admin-table-th">Plan</th>
              <th className="admin-table-th">Status</th>
              <th className="admin-table-th">Users</th>
              <th className="admin-table-th">Joined</th>
            </tr>
          </thead>
          <tbody>
            {loading ? (
              Array.from({ length: 6 }).map((_, i) => <SkeletonRow key={i} />)
            ) : recentTenants.length === 0 ? (
              <tr>
                <td colSpan={6} className="admin-table-empty">No tenants yet.</td>
              </tr>
            ) : (
              recentTenants.map(t => (
                <tr
                  key={t.tenantId}
                  className="admin-table-row admin-table-row--clickable"
                  onClick={() => navigate(`/admin/tenants/${t.tenantId}`)}
                >
                  <td className="admin-table-cell admin-table-cell--name">{t.businessName}</td>
                  <td className="admin-table-cell">{t.ownerEmail ?? '—'}</td>
                  <td className="admin-table-cell">{t.planTier ?? '—'}</td>
                  <td className="admin-table-cell">
                    <span className={`admin-status-badge admin-status-badge--${t.isActive ? 'active' : 'suspended'}`}>
                      {t.isActive ? 'Active' : 'Suspended'}
                    </span>
                  </td>
                  <td className="admin-table-cell">{t.userCount}</td>
                  <td className="admin-table-cell">{formatDate(t.createdAt)}</td>
                </tr>
              ))
            )}
          </tbody>
        </table>
      </div>
    </div>
  )
}
