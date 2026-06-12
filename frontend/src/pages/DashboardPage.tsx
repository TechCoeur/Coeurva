import { useCallback, useEffect, useRef, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { AppShell } from '../components/layout/AppShell'
import { SummaryCard } from '../components/dashboard/SummaryCard'
import { apiClient } from '../services/apiClient'
import { supabase } from '../lib/supabase'
import { useTenant } from '../hooks/useTenant'

// ── types ────────────────────────────────────────────────────────────────────

interface DashboardSummary {
  revenueMtdCentavos: number
  outstandingCentavos: number
  overdueCentavos: number
  paidMtd: number
  clientCount: number
}

interface RevenueTrendPoint {
  month: string       // 'YYYY-MM'
  revenueCentavos: number
}

// ── helpers ───────────────────────────────────────────────────────────────────

const STALE_MS = 30_000

function phpFormat(centavos: number) {
  return '₱' + (centavos / 100).toLocaleString('en-PH', { minimumFractionDigits: 0, maximumFractionDigits: 0 })
}

function shortMonthLabel(yyyyMm: string) {
  const [y, m] = yyyyMm.split('-')
  return new Date(Number(y), Number(m) - 1, 1).toLocaleString('default', { month: 'short' })
}

// ── component ─────────────────────────────────────────────────────────────────

export function DashboardPage() {
  const navigate = useNavigate()
  const { tenant } = useTenant()
  const [checking, setChecking] = useState(true)

  const [summary, setSummary] = useState<DashboardSummary | null>(null)
  const [trend, setTrend] = useState<RevenueTrendPoint[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  const lastFetchRef = useRef<number>(0)

  const fetchDashboard = useCallback(async (force = false) => {
    const now = Date.now()
    if (!force && now - lastFetchRef.current < STALE_MS) return
    lastFetchRef.current = now

    setError(null)
    try {
      const [summaryRes, trendRes] = await Promise.all([
        apiClient.get<DashboardSummary>('/api/dashboard/summary'),
        apiClient.get<RevenueTrendPoint[]>('/api/dashboard/revenue-trend?months=12'),
      ])
      setSummary(summaryRes.data)
      setTrend(trendRes.data)
    } catch {
      setError('Failed to load dashboard data.')
    } finally {
      setLoading(false)
    }
  }, [])

  // Auth guard
  useEffect(() => {
    supabase.auth.getSession().then(({ data }) => {
      if (!data.session) navigate('/login', { replace: true })
      else setChecking(false)
    })
  }, [navigate])

  // Initial fetch + refetch on window focus
  useEffect(() => {
    if (checking) return
    fetchDashboard(true)

    const handleFocus = () => fetchDashboard()
    window.addEventListener('focus', handleFocus)
    return () => window.removeEventListener('focus', handleFocus)
  }, [checking, fetchDashboard])

  // Supabase Realtime — invalidate on invoice/payment changes for this tenant
  useEffect(() => {
    if (!tenant?.id) return

    const channel = supabase
      .channel('dashboard-realtime')
      .on(
        'postgres_changes',
        { event: '*', schema: 'public', table: 'invoices', filter: `tenant_id=eq.${tenant.id}` },
        () => { lastFetchRef.current = 0; fetchDashboard(true) }
      )
      .on(
        'postgres_changes',
        { event: '*', schema: 'public', table: 'payments', filter: `tenant_id=eq.${tenant.id}` },
        () => { lastFetchRef.current = 0; fetchDashboard(true) }
      )
      .subscribe()

    return () => { supabase.removeChannel(channel) }
  }, [tenant?.id, fetchDashboard])

  if (checking) return null

  // Bar chart scaling
  const maxRevenue = Math.max(...trend.map(p => p.revenueCentavos), 1)
  const now = new Date()
  const currentMonth = `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`

  const overdueCount = summary && summary.overdueCentavos > 0

  return (
    <AppShell title="Dashboard" subtitle={`${now.toLocaleString('default', { month: 'long' })} ${now.getFullYear()} · All figures in PHP`}>

      <div className="page-header">
        <div>
          <div className="page-title">Overview</div>
          <div className="page-subtitle">
            {now.toLocaleString('default', { month: 'long' })} {now.getFullYear()} · All figures in PHP
          </div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <Link to="/invoices" className="btn btn-secondary btn-sm">
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
            New invoice
          </Link>
          <Link to="/payments" className="btn btn-primary btn-sm">
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><rect x="1" y="4" width="22" height="16" rx="2"/><line x1="1" y1="10" x2="23" y2="10"/></svg>
            Record payment
          </Link>
        </div>
      </div>

      {error && (
        <div className="alert alert-warning">{error}</div>
      )}

      {overdueCount && (
        <div className="alert alert-warning">
          <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
            <path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/>
            <line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>
          </svg>
          Overdue invoices totalling {phpFormat(summary!.overdueCentavos)} —{' '}
          <Link to="/invoices" style={{ textDecoration: 'underline' }}>view and send reminders</Link>
        </div>
      )}

      <div className="metrics-grid">
        <SummaryCard
          label="Revenue MTD"
          value={summary ? phpFormat(summary.revenueMtdCentavos) : '—'}
          loading={loading}
        />
        <SummaryCard
          label="Outstanding"
          value={summary ? phpFormat(summary.outstandingCentavos) : '—'}
          loading={loading}
          trend={summary && summary.overdueCentavos > 0
            ? { direction: 'down', text: `${phpFormat(summary.overdueCentavos)} overdue` }
            : undefined}
        />
        <SummaryCard
          label="Paid This Month"
          value={summary ? `${summary.paidMtd} invoice${summary.paidMtd !== 1 ? 's' : ''}` : '—'}
          loading={loading}
        />
        <SummaryCard
          label="Active Clients"
          value={summary ? String(summary.clientCount) : '—'}
          loading={loading}
        />
      </div>

      <div className="grid-2" style={{ marginBottom: 12 }}>
        <div className="card">
          <div className="card-header">
            <span className="card-title">Revenue — last 12 months</span>
            <Link to="/reports" className="card-action">Full report →</Link>
          </div>
          {trend.length === 0 && !loading ? (
            <p style={{ color: 'var(--muted)', fontSize: 12, margin: '16px 0' }}>No revenue data yet.</p>
          ) : (
            <div className="bar-chart">
              {trend.map(({ month, revenueCentavos }) => {
                const pct = maxRevenue > 0 ? Math.max(4, Math.round((revenueCentavos / maxRevenue) * 100)) : 4
                const isCurrent = month === currentMonth
                return (
                  <div key={month} className="bar-wrap" title={`${shortMonthLabel(month)}: ${phpFormat(revenueCentavos)}`}>
                    <div
                      className="bar"
                      style={{
                        height: `${pct}%`,
                        background: isCurrent ? '#1A7A48' : revenueCentavos > 0 ? '#14408C' : '#D6E4F0',
                      }}
                    />
                    <span className="bar-label">{shortMonthLabel(month)}</span>
                  </div>
                )
              })}
            </div>
          )}
        </div>

        <div className="card">
          <div className="card-header">
            <span className="card-title">Quick actions</span>
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
            <Link to="/invoices" className="btn btn-secondary btn-sm">
              <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
              New invoice
            </Link>
            <Link to="/payments" className="btn btn-secondary btn-sm">
              <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><rect x="1" y="4" width="22" height="16" rx="2"/><line x1="1" y1="10" x2="23" y2="10"/></svg>
              Record payment
            </Link>
            <Link to="/accounting" className="btn btn-secondary btn-sm">
              <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><path d="M4 19.5A2.5 2.5 0 0 1 6.5 17H20"/><path d="M6.5 2H20v20H6.5A2.5 2.5 0 0 1 4 19.5v-15A2.5 2.5 0 0 1 6.5 2z"/></svg>
              Add journal entry
            </Link>
            <Link to="/reports" className="btn btn-secondary btn-sm">
              <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="18" y1="20" x2="18" y2="10"/><line x1="12" y1="20" x2="12" y2="4"/><line x1="6" y1="20" x2="6" y2="14"/></svg>
              View P&L report
            </Link>
          </div>
        </div>
      </div>

    </AppShell>
  )
}
