import { AppShell } from '../components/layout/AppShell'

const reportTypes = [
  {
    title: 'Profit & Loss',
    sub: 'Income, expenses, net income',
    icon: <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="#0C447C" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><line x1="18" y1="20" x2="18" y2="10"/><line x1="12" y1="20" x2="12" y2="4"/><line x1="6" y1="20" x2="6" y2="14"/></svg>,
    iconBg: 'var(--info-bg)',
    active: true,
  },
  {
    title: 'Balance Sheet',
    sub: 'Assets, liabilities, equity',
    icon: <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="#0F5C33" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><path d="M4 19.5A2.5 2.5 0 0 1 6.5 17H20"/><path d="M6.5 2H20v20H6.5A2.5 2.5 0 0 1 4 19.5v-15A2.5 2.5 0 0 1 6.5 2z"/></svg>,
    iconBg: 'var(--success-bg)',
  },
  {
    title: 'Cash Flow',
    sub: 'Operating, investing, financing',
    icon: <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="#7A4A08" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><polyline points="23 6 13.5 15.5 8.5 10.5 1 18"/><polyline points="17 6 23 6 23 12"/></svg>,
    iconBg: 'var(--warning-bg)',
  },
  {
    title: 'BIR Tax Report',
    sub: 'VAT, income tax summaries',
    icon: <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="#3C3489" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/></svg>,
    iconBg: 'var(--premium-bg)',
  },
]

export function ReportsPage() {
  return (
    <AppShell title="Financial Reports" subtitle="June 2026 · All figures in PHP">

      <div className="page-header">
        <div>
          <div className="page-title">Financial Reports</div>
          <div className="page-subtitle">Period: June 2026 · TechCoeur HQ</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn btn-ghost btn-sm">
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/></svg>
            Export PDF
          </button>
          <button className="btn btn-secondary btn-sm">Change period</button>
        </div>
      </div>

      <div className="grid-4" style={{ marginBottom: 16 }}>
        {reportTypes.map(r => (
          <div key={r.title} className={`report-card${r.active ? ' active' : ''}`}>
            <div className="report-icon" style={{ background: r.iconBg }}>{r.icon}</div>
            <div>
              <div className="report-title">{r.title}</div>
              <div className="report-sub">{r.sub}</div>
            </div>
          </div>
        ))}
      </div>

      {/* P&L Detail */}
      <div className="grid-2" style={{ marginBottom: 12 }}>
        <div className="card">
          <div className="card-header">
            <span className="card-title">Profit & Loss — June 2026</span>
            <button className="card-action">Export →</button>
          </div>
          <div className="table-scroll">
          <table className="data-table">
            <thead><tr><th>Category</th><th className="col-right">Amount</th><th className="col-right">vs Last Month</th></tr></thead>
            <tbody>
              <tr><td style={{ fontWeight: 600, color: 'var(--navy)' }}>Total Revenue</td><td className="col-right amount-primary">₱298,750</td><td className="col-right" style={{ color: 'var(--green)', fontSize: 11 }}>↑ 8.1%</td></tr>
              <tr><td style={{ paddingLeft: 24, color: 'var(--muted)' }}>Service revenue</td><td className="col-right">₱224,164</td><td className="col-right" style={{ color: 'var(--green)', fontSize: 11 }}>↑ 6.3%</td></tr>
              <tr><td style={{ paddingLeft: 24, color: 'var(--muted)' }}>Product sales</td><td className="col-right">₱74,586</td><td className="col-right" style={{ color: 'var(--green)', fontSize: 11 }}>↑ 14.2%</td></tr>
              <tr><td style={{ fontWeight: 600, color: 'var(--danger-fg)' }}>Total Expenses</td><td className="col-right amount-primary">₱112,340</td><td className="col-right" style={{ color: 'var(--danger-fg)', fontSize: 11 }}>↑ 3.2%</td></tr>
              <tr><td style={{ paddingLeft: 24, color: 'var(--muted)' }}>Payroll</td><td className="col-right">₱68,000</td><td className="col-right" style={{ color: 'var(--muted)', fontSize: 11 }}>—</td></tr>
              <tr><td style={{ paddingLeft: 24, color: 'var(--muted)' }}>IT & cloud</td><td className="col-right">₱28,340</td><td className="col-right" style={{ color: 'var(--danger-fg)', fontSize: 11 }}>↑ 12%</td></tr>
              <tr><td style={{ paddingLeft: 24, color: 'var(--muted)' }}>Other</td><td className="col-right">₱16,000</td><td className="col-right" style={{ color: 'var(--muted)', fontSize: 11 }}>—</td></tr>
              <tr style={{ background: 'var(--info-bg)' }}><td style={{ fontWeight: 600, color: 'var(--navy)' }}>Net Income</td><td className="col-right amount-primary" style={{ color: 'var(--navy)' }}>₱186,410</td><td className="col-right" style={{ color: 'var(--green)', fontSize: 11, fontWeight: 600 }}>↑ 11.4%</td></tr>
            </tbody>
          </table>
          </div>
        </div>

        <div className="card">
          <div className="card-header">
            <span className="card-title">Revenue trend — 2026</span>
          </div>
          <div className="bar-chart" style={{ height: 120 }}>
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

          <div style={{ marginTop: 16, borderTop: '0.5px solid var(--border)', paddingTop: 14 }}>
            <div className="card-title" style={{ marginBottom: 10 }}>Key ratios</div>
            {[
              { label: 'Gross margin', value: '62.4%', change: 'up' },
              { label: 'Net margin', value: '37.6%', change: 'up' },
              { label: 'Expense ratio', value: '37.6%', change: 'flat' },
            ].map(r => (
              <div key={r.label} style={{ display: 'flex', justifyContent: 'space-between', marginBottom: 8, fontSize: 12 }}>
                <span style={{ color: 'var(--muted)' }}>{r.label}</span>
                <span style={{ fontWeight: 600 }}>{r.value}</span>
              </div>
            ))}
          </div>
        </div>
      </div>

      {/* AI Panel */}
      <div className="ai-panel">
        <div className="ai-panel-header">
          <div>
            <div className="ai-panel-title">AI Analysis</div>
            <div className="ai-panel-sub">Ask questions about your financials · Powered by Claude</div>
          </div>
          <span className="tag tag-pro">Pro</span>
        </div>
        <div className="ai-input-area">
          Ask anything — "What drove the expense increase in June?" or "When will I hit ₱500k revenue?"
        </div>
      </div>

    </AppShell>
  )
}
