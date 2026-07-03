import { useCallback, useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface DashboardData {
  stats: {
    totalTenants: number
    newThisWeek: number
    activeLast30Days: number
    totalTenantsForPct: number
    failedJobsLast24H: number
    pendingOnboarding: number
    cancelledOnboarding: number
  }
  plans: {
    starter: number
    pro: number
    business: number
    enterprise: number
    other: number
  }
  registrations: {
    last7: number
    last30: number
    daily: { day: string; count: number }[]
  }
  errors: {
    count: number
    tenantsAffected: number
    recent: {
      time: string
      tenantName: string
      tenantCode: string
      source: string
      message: string
      httpStatus: string | null
      isJob: boolean
    }[]
  }
  overallHealth: 'operational' | 'degraded' | 'outage'
  lastRefreshed: string
}

function timeAgo(date: Date) {
  const s = Math.floor((Date.now() - date.getTime()) / 1000)
  if (s < 60) return 'just now'
  const m = Math.floor(s / 60)
  return `${m} min ago`
}

function RegistrationsChart({ daily }: { daily: { day: string; count: number }[] }) {
  const max = Math.max(...daily.map(d => d.count), 1)
  return (
    <div className="dash-chart">
      {daily.map(({ day, count }) => (
        <div key={day} className="dash-chart-col">
          <div className="dash-chart-bar-wrap">
            <div
              className="dash-chart-bar"
              style={{ height: `${Math.max((count / max) * 100, count > 0 ? 8 : 0)}%` }}
              title={`${count} registration${count !== 1 ? 's' : ''}`}
            />
          </div>
          <div className="dash-chart-label">{day}</div>
        </div>
      ))}
    </div>
  )
}

function SkeletonBlock({ w, h = 14 }: { w: number; h?: number }) {
  return <div className="admin-skeleton" style={{ width: w, height: h }} />
}

export function AdminDashboardPage() {
  const { session } = useAdminAuth()
  const navigate    = useNavigate()
  const [data, setData] = useState<DashboardData | null>(null)
  const [loading, setLoading] = useState(true)
  const [lastUpdated, setLastUpdated] = useState<Date | null>(null)
  const [tick, setTick] = useState(0)

  const load = useCallback(async () => {
    setLoading(true)
    try {
      const res = await fetch(
        `${import.meta.env.VITE_API_URL}/api/admin/dashboard`,
        { headers: { Authorization: `Bearer ${session?.access_token}` } },
      )
      if (res.ok) {
        setData(await res.json())
        setLastUpdated(new Date())
      }
    } finally {
      setLoading(false)
    }
  }, [session])

  useEffect(() => { if (session) load() }, [session, load])

  // Tick every 30 s to update the "X min ago" label
  useEffect(() => {
    const id = setInterval(() => setTick(t => t + 1), 30_000)
    return () => clearInterval(id)
  }, [])

  const now = new Date()
  const dateLabel = now.toLocaleDateString('en-PH', {
    weekday: 'long', day: 'numeric', month: 'long', year: 'numeric',
  })
  const timezone = Intl.DateTimeFormat().resolvedOptions().timeZone

  const active30Pct = data
    ? Math.round((data.stats.activeLast30Days / Math.max(data.stats.totalTenantsForPct, 1)) * 100)
    : null

  const planRows = data ? [
    { tier: 'Starter',    label: 'Starter',    count: data.plans.starter,    badge: 'Free forever', badgeClass: 'dash-plan-badge--free' },
    { tier: 'Pro',        label: 'Pro',        count: data.plans.pro,        badge: '₱499/mo',      badgeClass: 'dash-plan-badge--pro' },
    { tier: 'Business',   label: 'Business',   count: data.plans.business,   badge: '₱1,299/mo',    badgeClass: 'dash-plan-badge--biz' },
    { tier: 'Enterprise', label: 'Enterprise', count: data.plans.enterprise, badge: 'Custom',       badgeClass: 'dash-plan-badge--ent' },
  ] : []

  const healthLabel = {
    operational: 'Operational',
    degraded: 'Degraded',
    outage: 'Outage',
  }[data?.overallHealth ?? 'operational']

  return (
    <div className="dash-page">
      {!loading && data && (
        <div className={`dash-health-banner dash-health-banner--${data.overallHealth}`}>
          <span>{healthLabel}</span>
          <button className="dash-health-banner-link" onClick={() => navigate('/admin/health')}>
            View infrastructure detail →
          </button>
        </div>
      )}

      {/* ── Top bar ── */}
      <div className="dash-topbar">
        <div>
          <h1 className="dash-title">Coeurva Platform Overview</h1>
          <p className="dash-subtitle">{dateLabel} · {timezone}</p>
        </div>
        <div className="dash-topbar-right">
          <button className="dash-refresh-btn" onClick={load} disabled={loading}>
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round" style={{ transform: loading ? 'rotate(360deg)' : undefined, transition: 'transform 0.4s' }}>
              <polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/>
              <path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/>
            </svg>
            Refresh
          </button>
          {lastUpdated && (
            <span className="dash-last-updated" key={tick}>
              Last updated {timeAgo(lastUpdated)}
            </span>
          )}
        </div>
      </div>

      {/* ── Stat cards ── */}
      <div className="dash-stat-row">
        {/* Total Tenants */}
        <div className="dash-stat-card">
          <div className="dash-stat-label">TOTAL TENANTS</div>
          {loading ? <SkeletonBlock w={60} h={36} /> : (
            <div className="dash-stat-value">{data?.stats.totalTenants ?? '—'}</div>
          )}
        </div>

        {/* Active 30D */}
        <div className="dash-stat-card">
          <div className="dash-stat-label">ACTIVE (30D)</div>
          {loading ? <SkeletonBlock w={60} h={36} /> : (
            <div className="dash-stat-value">{data?.stats.activeLast30Days ?? '—'}</div>
          )}
          {!loading && active30Pct !== null && (
            <div className="dash-stat-sub">{active30Pct}% of total</div>
          )}
        </div>

        {/* New This Week */}
        <div className="dash-stat-card">
          <div className="dash-stat-label">NEW THIS WEEK</div>
          {loading ? <SkeletonBlock w={60} h={36} /> : (
            <div className="dash-stat-value">{data?.stats.newThisWeek ?? '—'}</div>
          )}
        </div>

        {/* New This Month */}
        <div className="dash-stat-card">
          <div className="dash-stat-label">NEW THIS MONTH</div>
          {loading ? <SkeletonBlock w={60} h={36} /> : (
            <div className="dash-stat-value">{data?.registrations.last30 ?? '—'}</div>
          )}
        </div>
      </div>

      {/* ── Health alert cards ── */}
      <div className="dash-stat-row">
        {/* Errors 24H */}
        <div className={`dash-stat-card${data && data.errors.count > 0 ? ' dash-stat-card--warn' : ''}`}>
          <div className="dash-stat-label">ERRORS (24H)</div>
          {loading ? <SkeletonBlock w={40} h={36} /> : (
            <div className={`dash-stat-value${data && data.errors.count > 0 ? ' dash-stat-value--warn' : ''}`}>
              {data?.errors.count ?? '—'}
            </div>
          )}
          {!loading && data && (
            <div className="dash-stat-sub">
              {data.errors.count === 0 ? 'No errors' : `${data.errors.tenantsAffected} tenant${data.errors.tenantsAffected !== 1 ? 's' : ''} affected`}
            </div>
          )}
        </div>

        {/* Failed Jobs 24H */}
        <div className={`dash-stat-card${data && data.stats.failedJobsLast24H === 0 ? ' dash-stat-card--ok' : ' dash-stat-card--warn'}`}>
          <div className="dash-stat-label">FAILED JOBS (24H)</div>
          {loading ? <SkeletonBlock w={40} h={36} /> : (
            <div className={`dash-stat-value${data && data.stats.failedJobsLast24H === 0 ? ' dash-stat-value--ok' : ' dash-stat-value--warn'}`}>
              {data?.stats.failedJobsLast24H ?? '—'}
            </div>
          )}
          {!loading && data && (
            <div className="dash-stat-sub">
              {data.stats.failedJobsLast24H === 0 ? 'All jobs healthy' : 'Check Hangfire'}
            </div>
          )}
        </div>

        {/* spacer cards to keep grid alignment */}
        <div className="dash-stat-card dash-stat-card--ghost" />
        <div className="dash-stat-card dash-stat-card--ghost" />
      </div>

      {/* ── Onboarding status row ── */}
      <div className="dash-stat-row">
        {/* Pending Onboarding */}
        <div
          className={`dash-stat-card dash-stat-card--clickable${data && data.stats.pendingOnboarding > 0 ? ' dash-stat-card--warn' : ''}`}
          onClick={() => navigate('/admin/onboarding-pending')}
          role="button"
          tabIndex={0}
          onKeyDown={e => e.key === 'Enter' && navigate('/admin/onboarding-pending')}
        >
          <div className="dash-stat-label">PENDING ONBOARDING</div>
          {loading ? <SkeletonBlock w={40} h={36} /> : (
            <div className={`dash-stat-value${data && data.stats.pendingOnboarding > 0 ? ' dash-stat-value--warn' : ' dash-stat-value--ok'}`}>
              {data?.stats.pendingOnboarding ?? '—'}
            </div>
          )}
          {!loading && data && (
            <div className="dash-stat-sub">
              {data.stats.pendingOnboarding === 0
                ? 'All tenants onboarded'
                : 'Click to view list →'}
            </div>
          )}
        </div>

        {/* Cancelled Onboarding */}
        <div
          className="dash-stat-card dash-stat-card--clickable"
          onClick={() => navigate('/admin/onboarding-cancelled')}
          role="button"
          tabIndex={0}
          onKeyDown={e => e.key === 'Enter' && navigate('/admin/onboarding-cancelled')}
        >
          <div className="dash-stat-label">CANCELLED ONBOARDING</div>
          {loading ? <SkeletonBlock w={40} h={36} /> : (
            <div className="dash-stat-value" style={{ color: '#64748B' }}>
              {data?.stats.cancelledOnboarding ?? '—'}
            </div>
          )}
          {!loading && data && (
            <div className="dash-stat-sub">
              {data.stats.cancelledOnboarding === 0
                ? 'No cancellations'
                : 'Click to view list →'}
            </div>
          )}
        </div>

        {/* spacer cards to keep grid alignment */}
        <div className="dash-stat-card dash-stat-card--ghost" />
        <div className="dash-stat-card dash-stat-card--ghost" />
      </div>

      {/* ── Two-column section ── */}
      <div className="dash-cols">
        {/* Tenants by Plan */}
        <div className="dash-card">
          <div className="dash-card-header">
            <span className="dash-card-title">Tenants by Plan</span>
          </div>
          <div className="dash-plan-grid">
            {loading ? (
              Array.from({ length: 4 }).map((_, i) => (
                <div key={i} className="dash-plan-card">
                  <SkeletonBlock w={60} />
                  <SkeletonBlock w={40} h={28} />
                  <SkeletonBlock w={48} h={20} />
                </div>
              ))
            ) : (
              planRows.map(({ tier, label, count, badge, badgeClass }) => (
                <div
                  key={label}
                  className="dash-plan-card dash-stat-card--clickable"
                  onClick={() => navigate(`/admin/tenants?plan=${tier}`)}
                  role="button"
                  tabIndex={0}
                  onKeyDown={e => e.key === 'Enter' && navigate(`/admin/tenants?plan=${tier}`)}
                >
                  <div className="dash-plan-label">{label.toUpperCase()}</div>
                  <div className="dash-plan-count">{count}</div>
                  <span className={`dash-plan-badge ${badgeClass}`}>{badge}</span>
                </div>
              ))
            )}
          </div>
        </div>

        {/* New Registrations */}
        <div className="dash-card">
          <div className="dash-card-header">
            <span className="dash-card-title">New Registrations</span>
          </div>
          <div className="dash-reg-summary">
            <div className="dash-reg-stat">
              <div className="dash-stat-label">LAST 7 DAYS</div>
              {loading ? <SkeletonBlock w={40} h={28} /> : (
                <div className="dash-reg-value">{data?.registrations.last7 ?? '—'}</div>
              )}
            </div>
            <div className="dash-reg-stat">
              <div className="dash-stat-label">LAST 30 DAYS</div>
              {loading ? <SkeletonBlock w={40} h={28} /> : (
                <div className="dash-reg-value">{data?.registrations.last30 ?? '—'}</div>
              )}
            </div>
          </div>
          {!loading && data && (
            <>
              <div className="dash-chart-label-top">Registrations — last 7 days</div>
              <RegistrationsChart daily={data.registrations.daily} />
            </>
          )}
        </div>
      </div>

      {/* ── Recent Errors ── */}
      <div className="dash-card">
        <div className="dash-card-header">
          <span className="dash-card-title">
            <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="#f59e0b" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" style={{ marginRight: 6, verticalAlign: 'middle' }}>
              <path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/>
              <line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>
            </svg>
            Recent Errors
          </span>
        </div>

        {loading ? (
          <div style={{ padding: '12px 0', display: 'flex', flexDirection: 'column', gap: 10 }}>
            {Array.from({ length: 3 }).map((_, i) => <SkeletonBlock key={i} w={400} h={44} />)}
          </div>
        ) : !data || data.errors.recent.length === 0 ? (
          <div className="dash-errors-empty">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#22c55e" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <polyline points="20 6 9 17 4 12"/>
            </svg>
            No errors in the last 24 hours
          </div>
        ) : (
          <table className="dash-errors-table">
            <thead>
              <tr>
                <th>TIME</th><th>TENANT</th><th>SOURCE</th><th>MESSAGE</th><th>HTTP</th>
              </tr>
            </thead>
            <tbody>
              {data.errors.recent.map((e, i) => (
                <tr key={i}>
                  <td className="dash-errors-time">{e.time}</td>
                  <td>
                    <div className="dash-errors-tenant">{e.tenantName}</div>
                    <div className="dash-errors-code">{e.tenantCode}</div>
                  </td>
                  <td><code className="dash-errors-source">{e.source}</code></td>
                  <td className="dash-errors-msg">{e.message}</td>
                  <td>
                    {e.isJob
                      ? <span className="dash-http-badge dash-http-badge--job">Job</span>
                      : <span className="dash-http-badge dash-http-badge--500">{e.httpStatus}</span>
                    }
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
      </div>
    </div>
  )
}
