import { useCallback, useEffect, useState } from 'react'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

interface ServiceMetric {
  key: string
  value: string
  status?: string | null
}

interface ServiceHealth {
  name: string
  status: 'healthy' | 'degraded' | 'unreachable'
  metrics: ServiceMetric[]
  checkedAt: string
}

interface Heartbeat {
  apiLatencyP50Ms: number
  apiLatencyP95Ms: number
  apiErrorRate1H: number
  jobsRunning: number
  jobsPending: number
  jobsFailed24H: number
  jobsCompleted24H: number
  activeSessions: number
  activeTenants: number
  apiRequestsPerMin: number
}

interface Deployment {
  version: string
  commitHash: string
  branch: string
  deployedAt: string
  deployedBy: string | null
  uptime30DPct: number
  errorRate1H: number
}

interface Incident {
  occurredAt: string
  service: string
  severity: string
  description: string
  durationMinutes: number | null
  resolved: boolean
}

interface HealthData {
  checkedAt: string
  overallStatus: 'operational' | 'degraded' | 'outage'
  services: ServiceHealth[]
  heartbeat: Heartbeat
  deployment: Deployment
  incidents: Incident[]
}

const STATUS_LABEL: Record<string, string> = {
  operational: 'All Systems Operational', degraded: 'Degraded', outage: 'Outage',
}

const SERVICE_STATUS_LABEL: Record<string, string> = {
  healthy: 'Healthy', degraded: 'Degraded', unreachable: 'Outage',
}

function ServiceDot({ status }: { status: string }) {
  return <span className={`health-dot health-dot--${status}`} />
}

function ServiceBadge({ status }: { status: string }) {
  return <span className={`health-badge health-badge--${status}`}>{SERVICE_STATUS_LABEL[status] ?? status}</span>
}

function timeAgo(iso: string) {
  const s = Math.max(0, Math.floor((Date.now() - new Date(iso).getTime()) / 1000))
  if (s < 60) return 'just now'
  const m = Math.floor(s / 60)
  return `${m} min ago`
}

function Sparkline({ points, color = '#14408C' }: { points: number[]; color?: string }) {
  const max = Math.max(...points, 1)
  const min = Math.min(...points, 0)
  const range = Math.max(max - min, 1)
  const w = 240
  const h = 40
  const step = points.length > 1 ? w / (points.length - 1) : w
  const path = points
    .map((p, i) => `${i === 0 ? 'M' : 'L'} ${(i * step).toFixed(1)} ${(h - ((p - min) / range) * h).toFixed(1)}`)
    .join(' ')

  return (
    <svg width={w} height={h} viewBox={`0 0 ${w} ${h}`} className="health-sparkline-wrap">
      <path d={path} fill="none" stroke={color} strokeWidth={1.75} strokeLinecap="round" strokeLinejoin="round" />
    </svg>
  )
}

function SkeletonBlock({ w, h = 14 }: { w: number; h?: number }) {
  return <div className="admin-skeleton" style={{ width: w, height: h }} />
}

export function HealthPage() {
  const { session } = useAdminAuth()
  const [data, setData] = useState<HealthData | null>(null)
  const [loading, setLoading] = useState(true)
  const [lastChecked, setLastChecked] = useState<Date | null>(null)
  const [secondsAgo, setSecondsAgo] = useState(0)
  const [latencyHistory, setLatencyHistory] = useState<number[]>([])
  const [sessionHistory, setSessionHistory] = useState<number[]>([])

  const load = useCallback(async () => {
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/admin/health`, {
        headers: { Authorization: `Bearer ${session?.access_token}` },
      })
      if (res.ok) {
        const json: HealthData = await res.json()
        setData(json)
        setLastChecked(new Date())
        setLatencyHistory(h => [...h, json.heartbeat.apiLatencyP50Ms].slice(-24))
        setSessionHistory(h => [...h, json.heartbeat.activeSessions].slice(-24))
      }
    } finally {
      setLoading(false)
    }
  }, [session])

  useEffect(() => { if (session) load() }, [session, load])

  useEffect(() => {
    if (!session) return
    const id = setInterval(load, 60_000)
    return () => clearInterval(id)
  }, [session, load])

  useEffect(() => {
    const id = setInterval(() => setSecondsAgo(s => s + 1), 1_000)
    return () => clearInterval(id)
  }, [])

  useEffect(() => { setSecondsAgo(0) }, [lastChecked])

  const fmt = (iso: string) =>
    new Date(iso).toLocaleString('en-PH', { year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })

  const healthyCount  = data?.services.filter(s => s.status === 'healthy').length ?? 0
  const degradedCount = data?.services.filter(s => s.status === 'degraded').length ?? 0
  const outageCount   = data?.services.filter(s => s.status === 'unreachable').length ?? 0

  return (
    <div className="dash-page">
      <div className="dash-topbar">
        <div>
          <h1 className="dash-title">Infrastructure &amp; Application Health</h1>
          <p className="dash-subtitle">Live status of every service Coeurva depends on</p>
        </div>
        <div className="dash-topbar-right">
          <button className="dash-refresh-btn" onClick={load} disabled={loading}>
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" strokeLinejoin="round">
              <polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/>
              <path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/>
            </svg>
            Refresh
          </button>
          {lastChecked && <span className="health-tick">Last checked {secondsAgo}s ago</span>}
        </div>
      </div>

      {!loading && data && (
        <div className={`dash-health-banner dash-health-banner--${data.overallStatus}`}>
          <span>
            {STATUS_LABEL[data.overallStatus]}
            <span className="health-status-counts">
              {' '}— {healthyCount} healthy, {degradedCount} degraded, {outageCount} outage
            </span>
          </span>
          <span className="dash-health-banner-link">Checked at {fmt(data.checkedAt)}</span>
        </div>
      )}

      {/* External Services */}
      <div className="dash-card">
        <div className="dash-card-header">
          <span className="dash-card-title">External Services</span>
        </div>
        <div className="health-service-grid">
          {loading ? (
            Array.from({ length: 6 }).map((_, i) => (
              <div key={i} className="health-service-card">
                <SkeletonBlock w={100} />
                <div style={{ marginTop: 12 }}><SkeletonBlock w={140} /></div>
              </div>
            ))
          ) : (
            data?.services.map(svc => (
              <div key={svc.name} className="health-service-card">
                <div className="health-service-header">
                  <ServiceDot status={svc.status} />
                  <span className="health-service-name">{svc.name}</span>
                  <ServiceBadge status={svc.status} />
                </div>
                {svc.metrics.map(m => (
                  <div key={m.key} className="health-metric-row">
                    <span className="health-metric-key">{m.key}</span>
                    <span className="health-metric-value">{m.value}</span>
                  </div>
                ))}
                <div className="health-service-checked">Last checked {timeAgo(svc.checkedAt)}</div>
              </div>
            ))
          )}
        </div>
      </div>

      {/* Application Heartbeat */}
      <div className="dash-card-header" style={{ marginTop: 4 }}>
        <span className="dash-card-title">Application Heartbeat</span>
      </div>
      <div className="health-heartbeat-grid">
        {/* API Performance */}
        <div className="dash-card">
          <div className="dash-card-header"><span className="dash-card-title">API Performance</span></div>
          {loading || !data ? <SkeletonBlock w={120} h={60} /> : (
            <>
              <div className="health-stat-tiles">
                <div className="health-stat-tile">
                  <div className="health-stat-tile-label">P50 latency</div>
                  <div className="health-stat-tile-value">{data.heartbeat.apiLatencyP50Ms}ms</div>
                </div>
                <div className="health-stat-tile">
                  <div className="health-stat-tile-label">P95 latency</div>
                  <div className="health-stat-tile-value">{data.heartbeat.apiLatencyP95Ms}ms</div>
                </div>
                <div className="health-stat-tile">
                  <div className="health-stat-tile-label">Error rate (1h)</div>
                  <div className={`health-stat-tile-value${data.heartbeat.apiErrorRate1H > 0 ? ' health-stat-tile-value--warn' : ''}`}>
                    {data.heartbeat.apiErrorRate1H}%
                  </div>
                </div>
                <div className="health-stat-tile">
                  <div className="health-stat-tile-label">Requests/min</div>
                  <div className="health-stat-tile-value">{data.heartbeat.apiRequestsPerMin}</div>
                </div>
              </div>
              <Sparkline points={latencyHistory.length ? latencyHistory : [data.heartbeat.apiLatencyP50Ms]} />
            </>
          )}
        </div>

        {/* Background Jobs */}
        <div className="dash-card">
          <div className="dash-card-header"><span className="dash-card-title">Background Jobs</span></div>
          {loading || !data ? <SkeletonBlock w={120} h={60} /> : (
            <div className="health-stat-tiles">
              <div className="health-stat-tile">
                <div className="health-stat-tile-label">Running</div>
                <div className="health-stat-tile-value">{data.heartbeat.jobsRunning}</div>
              </div>
              <div className="health-stat-tile">
                <div className="health-stat-tile-label">Pending</div>
                <div className="health-stat-tile-value">{data.heartbeat.jobsPending}</div>
              </div>
              <div className="health-stat-tile">
                <div className="health-stat-tile-label">Failed (24h)</div>
                <div className={`health-stat-tile-value${data.heartbeat.jobsFailed24H > 0 ? ' health-stat-tile-value--warn' : ''}`}>
                  {data.heartbeat.jobsFailed24H}
                </div>
              </div>
              <div className="health-stat-tile">
                <div className="health-stat-tile-label">Completed (24h)</div>
                <div className="health-stat-tile-value">{data.heartbeat.jobsCompleted24H}</div>
              </div>
            </div>
          )}
        </div>

        {/* Active Sessions */}
        <div className="dash-card">
          <div className="dash-card-header"><span className="dash-card-title">Active Sessions</span></div>
          {loading || !data ? <SkeletonBlock w={120} h={60} /> : (
            <>
              <div className="health-stat-tiles">
                <div className="health-stat-tile">
                  <div className="health-stat-tile-label">Sessions (15m)</div>
                  <div className="health-stat-tile-value">{data.heartbeat.activeSessions}</div>
                </div>
                <div className="health-stat-tile">
                  <div className="health-stat-tile-label">Tenants active</div>
                  <div className="health-stat-tile-value">{data.heartbeat.activeTenants}</div>
                </div>
              </div>
              <Sparkline points={sessionHistory.length ? sessionHistory : [data.heartbeat.activeSessions]} color="#16a34a" />
            </>
          )}
        </div>
      </div>

      {/* Deployment */}
      <div className="dash-card">
        <div className="dash-card-header"><span className="dash-card-title">Deployment</span></div>
        {loading || !data ? <SkeletonBlock w={300} h={40} /> : (
          <div className="health-info-grid">
            <div className="health-info-item">
              <span className="health-info-label">Version</span>
              <span className="health-info-value">{data.deployment.version}</span>
            </div>
            <div className="health-info-item">
              <span className="health-info-label">Commit</span>
              <span className="health-info-value">{data.deployment.commitHash}</span>
            </div>
            <div className="health-info-item">
              <span className="health-info-label">Branch</span>
              <span className="health-info-value">{data.deployment.branch}</span>
            </div>
            <div className="health-info-item">
              <span className="health-info-label">Deployed at</span>
              <span className="health-info-value">{fmt(data.deployment.deployedAt)}</span>
            </div>
            <div className="health-info-item">
              <span className="health-info-label">Uptime (30d)</span>
              <span className="health-info-value">{data.deployment.uptime30DPct}%</span>
            </div>
            <div className="health-info-item">
              <span className="health-info-label">Error rate (1h)</span>
              <span className="health-info-value">{data.deployment.errorRate1H}</span>
            </div>
          </div>
        )}
      </div>

      {/* Recent Incidents */}
      <div className="dash-card">
        <div className="dash-card-header"><span className="dash-card-title">Recent Incidents</span></div>
        {loading ? (
          <SkeletonBlock w={400} h={44} />
        ) : !data || data.incidents.length === 0 ? (
          <div className="dash-errors-empty">
            <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#22c55e" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <polyline points="20 6 9 17 4 12"/>
            </svg>
            No incidents recorded
          </div>
        ) : (
          <table className="dash-errors-table">
            <thead>
              <tr><th>DATE</th><th>SERVICE</th><th>SEVERITY</th><th>DESCRIPTION</th><th>DURATION</th><th>STATUS</th></tr>
            </thead>
            <tbody>
              {data.incidents.map((inc, i) => (
                <tr key={i}>
                  <td className="dash-errors-time">{fmt(inc.occurredAt)}</td>
                  <td>{inc.service}</td>
                  <td><code className="dash-errors-source">{inc.severity}</code></td>
                  <td className="dash-errors-msg">{inc.description}</td>
                  <td>{inc.durationMinutes != null ? `${inc.durationMinutes}m` : '—'}</td>
                  <td>
                    {inc.resolved
                      ? <span className="dash-http-badge" style={{ background: '#f0fdf4', color: '#15803d' }}>Resolved</span>
                      : <span className="dash-http-badge dash-http-badge--500">Ongoing</span>}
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
