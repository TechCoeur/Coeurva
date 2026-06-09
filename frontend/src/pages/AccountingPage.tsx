import { AppShell } from '../components/layout/AppShell'

const entries = [
  { date: 'Jun 8, 2026', ref: 'JE-2026-089', desc: 'Revenue recognition — Lim Enterprises INV-043', debit: '₱15,800', credit: '', account: 'Accounts Receivable' },
  { date: 'Jun 8, 2026', ref: 'JE-2026-089', desc: 'Revenue recognition — Lim Enterprises INV-043', debit: '', credit: '₱15,800', account: 'Service Revenue' },
  { date: 'Jun 7, 2026', ref: 'JE-2026-088', desc: 'Payment received — Reyes Corp (USD wire)', debit: '₱47,936', credit: '', account: 'Cash & Bank' },
  { date: 'Jun 7, 2026', ref: 'JE-2026-088', desc: 'FX gain on USD settlement', debit: '', credit: '₱936', account: 'FX Gain/Loss' },
  { date: 'Jun 5, 2026', ref: 'JE-2026-087', desc: 'Operating expense — Cloud services', debit: '₱8,400', credit: '', account: 'IT Expenses' },
  { date: 'Jun 5, 2026', ref: 'JE-2026-087', desc: 'Operating expense — Cloud services', debit: '', credit: '₱8,400', account: 'Accounts Payable' },
]

export function AccountingPage() {
  return (
    <AppShell title="Accounting" subtitle="General ledger · June 2026">

      <div className="page-header">
        <div>
          <div className="page-title">General Ledger</div>
          <div className="page-subtitle">June 2026 · Double-entry bookkeeping</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <button className="btn btn-secondary btn-sm">Export CSV</button>
          <button className="btn btn-primary btn-sm">
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
            Add journal entry
          </button>
        </div>
      </div>

      <div className="metrics-grid">
        <div className="metric-card">
          <div className="metric-label">Total Revenue (MTD)</div>
          <div className="metric-value">₱298,750</div>
          <div className="metric-change up">↑ 8.1% vs last</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Total Expenses (MTD)</div>
          <div className="metric-value">₱112,340</div>
          <div className="metric-change down">↑ 3.2% vs last</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Net Income (MTD)</div>
          <div className="metric-value">₱186,410</div>
          <div className="metric-change up">↑ 11.4% vs last</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Journal entries</div>
          <div className="metric-value">142</div>
          <div className="metric-change flat">June 2026</div>
        </div>
      </div>

      <div className="filter-bar">
        <button className="filter-btn active">All entries</button>
        <button className="filter-btn">Revenue</button>
        <button className="filter-btn">Expenses</button>
        <button className="filter-btn">Assets</button>
        <button className="filter-btn">Liabilities</button>
        <div className="filter-spacer" />
        <input className="search-input" type="text" placeholder="Search ledger..." />
      </div>

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        <div className="table-scroll">
        <table className="data-table">
          <thead>
            <tr>
              <th>Date</th>
              <th>Reference</th>
              <th>Description</th>
              <th>Account</th>
              <th className="col-right">Debit</th>
              <th className="col-right">Credit</th>
            </tr>
          </thead>
          <tbody>
            {entries.map((e, i) => (
              <tr key={i}>
                <td style={{ whiteSpace: 'nowrap' }}>{e.date}</td>
                <td><a href="#" className="link">{e.ref}</a></td>
                <td style={{ maxWidth: 300 }}>{e.desc}</td>
                <td style={{ color: 'var(--muted)', fontSize: 11 }}>{e.account}</td>
                <td className="col-right"><span className="amount-primary" style={{ color: e.debit ? 'var(--navy)' : 'transparent' }}>{e.debit || '—'}</span></td>
                <td className="col-right"><span className="amount-primary" style={{ color: e.credit ? 'var(--green)' : 'transparent' }}>{e.credit || '—'}</span></td>
              </tr>
            ))}
          </tbody>
        </table>
        </div>
      </div>

    </AppShell>
  )
}
