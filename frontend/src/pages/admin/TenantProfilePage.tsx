import { useEffect, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

// ── Types ──────────────────────────────────────────────────────────────────

interface TenantProfile {
  tenantId: string
  businessName: string
  ownerEmail: string | null
  isActive: boolean
  suspensionReason: string | null
  suspendedAt: string | null
  createdAt: string
  planTier: string | null
  payMongoSubscriptionId: string | null
  subscriptionStatus: string | null
  nextBillingDate: string | null
  nextBillingAmountPhp: number | null
  userCount: number
  seatLimit: number
  invoiceCount: number
}

interface PlanHistoryEntry {
  planTier: string
  startedAt: string
  endedAt: string | null
}

interface BillingTransaction {
  transactionId: string
  amountPhp: number
  status: string
  processedAt: string
  payMongoPaymentId: string | null
}

interface TenantUser {
  userId: string
  fullName: string
  email: string
  role: 'Owner' | 'Accountant' | 'Staff' | 'Viewer'
  isActive: boolean
  lastLoginAt: string | null
  createdAt: string
}

interface ProfileData {
  profile: TenantProfile
  planHistory: PlanHistoryEntry[]
  recentBilling: BillingTransaction[]
}

// ── Helpers ────────────────────────────────────────────────────────────────

const fmtDate = (iso: string) =>
  new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' })

const fmtDateTime = (iso: string) =>
  new Date(iso).toLocaleString('en-PH', {
    year: 'numeric', month: 'short', day: 'numeric',
    hour: '2-digit', minute: '2-digit',
  })

const fmtPeso = (n: number) =>
  '₱' + n.toLocaleString('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 })

const planLabel = (tier: string | null) => {
  if (!tier) return 'Free'
  return tier.charAt(0).toUpperCase() + tier.slice(1)
}

const txStatusClass = (status: string) => {
  switch (status.toLowerCase()) {
    case 'paid': return 'tp-tx-badge tp-tx-badge--paid'
    case 'pending': return 'tp-tx-badge tp-tx-badge--pending'
    case 'failed': return 'tp-tx-badge tp-tx-badge--failed'
    case 'refunded': return 'tp-tx-badge tp-tx-badge--refunded'
    default: return 'tp-tx-badge'
  }
}

// ── Sub-components ─────────────────────────────────────────────────────────

function MetricCard({ label, value, sub }: { label: string; value: React.ReactNode; sub?: string }) {
  return (
    <div className="tp-metric-card">
      <div className="tp-metric-label">{label}</div>
      <div className="tp-metric-value">{value}</div>
      {sub && <div className="tp-metric-sub">{sub}</div>}
    </div>
  )
}

function SuspensionBanner({ reason, since }: { reason: string | null; since: string | null }) {
  return (
    <div className="tp-suspension-banner">
      <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" className="tp-suspension-icon">
        <circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>
      </svg>
      <div>
        <div className="tp-suspension-title">Tenant Suspended</div>
        {reason && <div className="tp-suspension-reason">Reason: {reason}</div>}
        {since && <div className="tp-suspension-since">Suspended on {fmtDateTime(since)}</div>}
      </div>
    </div>
  )
}

function OverviewTab({ data }: { data: ProfileData }) {
  const { profile } = data
  const seatPct = profile.seatLimit > 0
    ? Math.round((profile.userCount / profile.seatLimit) * 100)
    : 0

  return (
    <div className="tp-tab-content">
      <div className="tp-metrics-grid">
        <MetricCard
          label="Current Plan"
          value={planLabel(profile.planTier)}
          sub={profile.subscriptionStatus ?? undefined}
        />
        <MetricCard
          label="Users"
          value={`${profile.userCount} / ${profile.seatLimit}`}
          sub={`${seatPct}% of seats used`}
        />
        <MetricCard
          label="Total Invoices"
          value={profile.invoiceCount.toLocaleString()}
        />
        <MetricCard
          label="Member Since"
          value={fmtDate(profile.createdAt)}
        />
      </div>

      <div className="tp-section">
        <div className="tp-section-title">Seat Usage</div>
        <div className="tp-seat-bar-wrap">
          <div className="tp-seat-bar">
            <div className="tp-seat-bar-fill" style={{ width: `${Math.min(seatPct, 100)}%` }} />
          </div>
          <span className="tp-seat-bar-label">{profile.userCount} of {profile.seatLimit} seats</span>
        </div>
      </div>

      <div className="tp-section">
        <div className="tp-section-title">Account Details</div>
        <div className="tp-detail-grid">
          <div className="tp-detail-row">
            <span className="tp-detail-key">Tenant ID</span>
            <span className="tp-detail-val tp-mono">{profile.tenantId}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Owner Email</span>
            <span className="tp-detail-val">{profile.ownerEmail ?? '—'}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Created</span>
            <span className="tp-detail-val">{fmtDate(profile.createdAt)}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Status</span>
            <span className="tp-detail-val">
              <span className={`admin-status-badge admin-status-badge--${profile.isActive ? 'active' : 'suspended'}`}>
                {profile.isActive ? 'Active' : 'Suspended'}
              </span>
            </span>
          </div>
        </div>
      </div>
    </div>
  )
}

function SubscriptionTab({ data }: { data: ProfileData }) {
  const { profile, planHistory, recentBilling } = data

  return (
    <div className="tp-tab-content">
      <div className="tp-section">
        <div className="tp-section-title">Current Subscription</div>
        <div className="tp-detail-grid">
          <div className="tp-detail-row">
            <span className="tp-detail-key">Plan</span>
            <span className="tp-detail-val">{planLabel(profile.planTier)}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Status</span>
            <span className="tp-detail-val">{profile.subscriptionStatus ?? '—'}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">PayMongo Subscription ID</span>
            <span className="tp-detail-val tp-mono">{profile.payMongoSubscriptionId ?? '—'}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Next Billing Date</span>
            <span className="tp-detail-val">
              {profile.nextBillingDate ? fmtDate(profile.nextBillingDate) : '—'}
            </span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Next Billing Amount</span>
            <span className="tp-detail-val">
              {profile.nextBillingAmountPhp != null ? fmtPeso(profile.nextBillingAmountPhp) : '—'}
            </span>
          </div>
        </div>
      </div>

      {planHistory.length > 0 && (
        <div className="tp-section">
          <div className="tp-section-title">Plan History</div>
          <div className="admin-table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th className="admin-table-th">Plan</th>
                  <th className="admin-table-th">Started</th>
                  <th className="admin-table-th">Ended</th>
                </tr>
              </thead>
              <tbody>
                {planHistory.map((h, i) => (
                  <tr key={i} className="admin-table-row">
                    <td className="admin-table-cell admin-table-cell--name">{planLabel(h.planTier)}</td>
                    <td className="admin-table-cell">{fmtDate(h.startedAt)}</td>
                    <td className="admin-table-cell">{h.endedAt ? fmtDate(h.endedAt) : <span className="tp-current-badge">Current</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      <div className="tp-section">
        <div className="tp-section-title">Recent Billing (last 12)</div>
        {recentBilling.length === 0 ? (
          <div className="tp-empty">No billing transactions on record.</div>
        ) : (
          <div className="admin-table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th className="admin-table-th">Transaction ID</th>
                  <th className="admin-table-th">PayMongo ID</th>
                  <th className="admin-table-th">Amount</th>
                  <th className="admin-table-th">Status</th>
                  <th className="admin-table-th">Processed</th>
                </tr>
              </thead>
              <tbody>
                {recentBilling.map(tx => (
                  <tr key={tx.transactionId} className="admin-table-row">
                    <td className="admin-table-cell admin-table-cell--id tp-mono">{tx.transactionId.slice(0, 8)}…</td>
                    <td className="admin-table-cell tp-mono">{tx.payMongoPaymentId ?? '—'}</td>
                    <td className="admin-table-cell">{fmtPeso(tx.amountPhp)}</td>
                    <td className="admin-table-cell"><span className={txStatusClass(tx.status)}>{tx.status}</span></td>
                    <td className="admin-table-cell">{fmtDateTime(tx.processedAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  )
}

// Note: user management actions (deactivation, role changes) are intentionally absent from
// admin portal v1 — tenant owners manage their own users. Admin portal is investigative only.
function UsersTab({ tenantId, session }: { tenantId: string; session: { access_token: string } | null }) {
  const [users, setUsers] = useState<TenantUser[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    setLoading(true)
    setError(null)
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/users`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(async res => {
        if (!res.ok) throw new Error('Failed to load users.')
        return res.json() as Promise<TenantUser[]>
      })
      .then(setUsers)
      .catch(e => setError(e.message))
      .finally(() => setLoading(false))
  }, [tenantId, session])

  const roleBadgeStyle = (role: TenantUser['role']): React.CSSProperties => {
    switch (role) {
      case 'Owner':      return { backgroundColor: '#14408C', color: '#fff' }
      case 'Accountant': return { backgroundColor: '#1A7A48', color: '#fff' }
      case 'Staff':      return { backgroundColor: '#6b7280', color: '#fff' }
      case 'Viewer':     return { backgroundColor: '#e5e7eb', color: '#374151' }
    }
  }

  if (loading) {
    return (
      <div className="tp-tab-content">
        <div className="tp-loading" style={{ paddingTop: '2rem' }}>
          <div className="admin-spinner" />
          <span>Loading users…</span>
        </div>
      </div>
    )
  }

  if (error) {
    return (
      <div className="tp-tab-content">
        <div className="tp-error"><p>{error}</p></div>
      </div>
    )
  }

  if (users.length === 0) {
    return (
      <div className="tp-tab-content">
        <div className="tp-empty tp-empty--centered">
          <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" style={{ opacity: 0.3 }}>
            <path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/>
            <path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>
          </svg>
          <p>No users found for this tenant.</p>
        </div>
      </div>
    )
  }

  return (
    <div className="tp-tab-content">
      <div className="admin-table-wrap">
        <table className="admin-table">
          <thead>
            <tr>
              <th className="admin-table-th">Name</th>
              <th className="admin-table-th">Email</th>
              <th className="admin-table-th">Role</th>
              <th className="admin-table-th">Status</th>
              <th className="admin-table-th">Last Login</th>
              <th className="admin-table-th">Member Since</th>
            </tr>
          </thead>
          <tbody>
            {users.map(u => (
              <tr key={u.userId} className="admin-table-row">
                <td className="admin-table-cell admin-table-cell--name">{u.fullName}</td>
                <td className="admin-table-cell">{u.email}</td>
                <td className="admin-table-cell">
                  <span
                    className="tp-role-badge"
                    style={roleBadgeStyle(u.role)}
                  >
                    {u.role}
                  </span>
                </td>
                <td className="admin-table-cell">
                  <span className={`admin-status-badge admin-status-badge--${u.isActive ? 'active' : 'suspended'}`}>
                    {u.isActive ? 'Active' : 'Inactive'}
                  </span>
                </td>
                <td className="admin-table-cell">
                  {u.lastLoginAt ? fmtDateTime(u.lastLoginAt) : '—'}
                </td>
                <td className="admin-table-cell">{fmtDate(u.createdAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

function ActivityTab() {
  return (
    <div className="tp-tab-content">
      <div className="tp-empty tp-empty--centered">
        <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" style={{ opacity: 0.3 }}>
          <polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>
        </svg>
        <p>Audit activity for this tenant.</p>
        <p className="tp-empty-sub">Tenant-scoped activity log coming soon.</p>
      </div>
    </div>
  )
}

// ── Page ───────────────────────────────────────────────────────────────────

type Tab = 'overview' | 'subscription' | 'users' | 'activity'

export function TenantProfilePage() {
  const { tenantId } = useParams<{ tenantId: string }>()
  const { session } = useAdminAuth()
  const navigate = useNavigate()
  const [data, setData] = useState<ProfileData | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [tab, setTab] = useState<Tab>('overview')

  useEffect(() => {
    if (!tenantId) return
    setLoading(true)
    setError(null)

    fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(async res => {
        if (res.status === 404) throw new Error('Tenant not found.')
        if (!res.ok) throw new Error('Failed to load tenant profile.')
        return res.json() as Promise<ProfileData>
      })
      .then(setData)
      .catch(e => setError(e.message))
      .finally(() => setLoading(false))
  }, [tenantId, session])

  if (loading) {
    return (
      <div className="tp-loading">
        <div className="admin-spinner" />
        <span>Loading tenant profile…</span>
      </div>
    )
  }

  if (error || !data) {
    return (
      <div className="tp-error">
        <p>{error ?? 'Something went wrong.'}</p>
        <button className="tp-back-btn" onClick={() => navigate('/admin/tenants')}>← Back to Tenants</button>
      </div>
    )
  }

  const { profile } = data
  const tabs: { id: Tab; label: string }[] = [
    { id: 'overview', label: 'Overview' },
    { id: 'subscription', label: 'Subscription' },
    { id: 'users', label: `Users (${profile.userCount})` },
    { id: 'activity', label: 'Activity' },
  ]

  return (
    <div className="tp-page">
      {/* Back */}
      <button className="tp-back-btn" onClick={() => navigate('/admin/tenants')}>
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
          <polyline points="15 18 9 12 15 6"/>
        </svg>
        Back to Tenants
      </button>

      {/* Suspension banner */}
      {!profile.isActive && (
        <SuspensionBanner reason={profile.suspensionReason} since={profile.suspendedAt} />
      )}

      {/* Header */}
      <div className="tp-header">
        <div className="tp-header-main">
          <h1 className="tp-business-name">{profile.businessName}</h1>
          <div className="tp-header-meta">
            <span className="tp-id-badge" title={profile.tenantId}>
              ID: {profile.tenantId.slice(0, 8)}…
            </span>
            <span className={`admin-status-badge admin-status-badge--${profile.isActive ? 'active' : 'suspended'}`}>
              {profile.isActive ? 'Active' : 'Suspended'}
            </span>
            {profile.planTier && (
              <span className="tp-plan-badge">{planLabel(profile.planTier)}</span>
            )}
          </div>
        </div>
        <div className="tp-header-date">
          Member since {fmtDate(profile.createdAt)}
        </div>
      </div>

      {/* Tabs */}
      <div className="tp-tabs">
        {tabs.map(t => (
          <button
            key={t.id}
            className={`tp-tab${tab === t.id ? ' tp-tab--active' : ''}`}
            onClick={() => setTab(t.id)}
          >
            {t.label}
          </button>
        ))}
      </div>

      {/* Tab content */}
      {tab === 'overview' && <OverviewTab data={data} />}
      {tab === 'subscription' && <SubscriptionTab data={data} />}
      {tab === 'users' && <UsersTab tenantId={profile.tenantId} session={session} />}
      {tab === 'activity' && <ActivityTab />}
    </div>
  )
}
