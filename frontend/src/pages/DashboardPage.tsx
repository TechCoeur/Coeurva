import { useEffect, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { AppShell } from '../components/layout/AppShell'
import { supabase } from '../lib/supabase'

export function DashboardPage() {
  const navigate = useNavigate()
  const [checking, setChecking] = useState(true)

  useEffect(() => {
    supabase.auth.getSession().then(({ data }) => {
      if (!data.session) navigate('/login', { replace: true })
      else setChecking(false)
    })
  }, [navigate])

  if (checking) return null

  return (
    <AppShell title="Good morning, Jeanne 👋" subtitle="June 2026 · TechCoeur HQ">

      <div className="page-header">
        <div>
          <div className="page-title">Overview</div>
          <div className="page-subtitle">June 2026 · All figures in PHP</div>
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

      <div className="alert alert-warning">
        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
          <path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/>
          <line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>
        </svg>
        3 overdue invoices totalling ₱97,400 — <Link to="/invoices" style={{ textDecoration: 'underline' }}>view and send reminders</Link>
      </div>

      <div className="metrics-grid">
        <div className="metric-card">
          <div className="metric-label">Total Revenue</div>
          <div className="metric-value">₱842,500</div>
          <div className="metric-change up">↑ 12.4% this month</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Outstanding</div>
          <div className="metric-value">₱134,200</div>
          <div className="metric-change down">3 overdue invoices</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Paid This Month</div>
          <div className="metric-value">₱298,750</div>
          <div className="metric-change up">↑ 8.1% vs last month</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Active Clients</div>
          <div className="metric-value">47</div>
          <div className="metric-change up">↑ 3 new this month</div>
        </div>
      </div>

      <div className="grid-2" style={{ marginBottom: 12 }}>
        <div className="card">
          <div className="card-header">
            <span className="card-title">Revenue overview — 2026</span>
            <Link to="/reports" className="card-action">Full report →</Link>
          </div>
          <div className="bar-chart">
            {[
              { label: 'Jan', h: '42%', c: '#D6E4F0' },
              { label: 'Feb', h: '58%', c: '#A8C8E8' },
              { label: 'Mar', h: '48%', c: '#A8C8E8' },
              { label: 'Apr', h: '72%', c: '#14408C' },
              { label: 'May', h: '65%', c: '#14408C' },
              { label: 'Jun', h: '92%', c: '#1A7A48' },
            ].map(({ label, h, c }) => (
              <div key={label} className="bar-wrap">
                <div className="bar" style={{ height: h, background: c }} />
                <span className="bar-label">{label}</span>
              </div>
            ))}
          </div>
        </div>

        <div className="card">
          <div className="card-header">
            <span className="card-title">Recent invoices</span>
            <Link to="/invoices" className="card-action">View all →</Link>
          </div>
          <table className="data-table">
            <tbody>
              <tr>
                <td><div style={{ fontWeight: 600, fontSize: 12 }}>Reyes Corp</div><div style={{ fontSize: 10, color: 'var(--muted)' }}>INV-2026-041 <span className="tag tag-fx">USD</span></div></td>
                <td className="col-right"><div className="amount-primary">$856</div><div className="amount-secondary">≈ ₱47,936</div></td>
                <td className="col-center"><span className="tag tag-paid">Paid</span></td>
              </tr>
              <tr>
                <td><div style={{ fontWeight: 600, fontSize: 12 }}>Santos Trading</div><div style={{ fontSize: 10, color: 'var(--muted)' }}>INV-2026-042</div></td>
                <td className="col-right"><div className="amount-primary">₱22,500</div></td>
                <td className="col-center"><span className="tag tag-pending">Pending</span></td>
              </tr>
              <tr>
                <td><div style={{ fontWeight: 600, fontSize: 12 }}>Dela Cruz Inc.</div><div style={{ fontSize: 10, color: 'var(--muted)' }}>INV-2026-040</div></td>
                <td className="col-right"><div className="amount-primary">₱61,200</div></td>
                <td className="col-center"><span className="tag tag-overdue">Overdue</span></td>
              </tr>
              <tr>
                <td><div style={{ fontWeight: 600, fontSize: 12 }}>Lim Enterprises</div><div style={{ fontSize: 10, color: 'var(--muted)' }}>INV-2026-043</div></td>
                <td className="col-right"><div className="amount-primary">₱15,800</div></td>
                <td className="col-center"><span className="tag tag-paid">Paid</span></td>
              </tr>
            </tbody>
          </table>
        </div>
      </div>

      <div className="card">
        <div className="card-title" style={{ marginBottom: 12 }}>Quick actions</div>
        <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap' }}>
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

    </AppShell>
  )
}
