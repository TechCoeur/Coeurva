import { AppShell } from '../components/layout/AppShell'
import { usePermissions } from '../hooks/usePermissions'

const invoices = [
  { id: 'INV-2026-043', client: 'Lim Enterprises', issued: 'Jun 8, 2026', due: 'Jun 22, 2026', amount: '₱15,800', status: 'paid' },
  { id: 'INV-2026-042', client: 'Santos Trading', issued: 'Jun 5, 2026', due: 'Jun 19, 2026', amount: '₱22,500', status: 'pending' },
  { id: 'INV-2026-041', client: 'Reyes Corp', issued: 'Jun 3, 2026', due: 'Jun 17, 2026', amount: '$856.00', status: 'paid', fx: 'USD', fxSub: '≈ ₱47,936' },
  { id: 'INV-2026-040', client: 'Dela Cruz Inc.', issued: 'May 28, 2026', due: 'Jun 11, 2026', amount: '₱61,200', status: 'overdue' },
  { id: 'INV-2026-039', client: 'Morales & Co.', issued: 'May 25, 2026', due: 'Jun 8, 2026', amount: 'S$650.00', status: 'paid', fx: 'SGD', fxSub: '≈ ₱26,650' },
  { id: 'INV-2026-038', client: 'Bautista Retail', issued: 'May 20, 2026', due: 'Jun 3, 2026', amount: '₱38,900', status: 'overdue' },
  { id: 'INV-2026-037', client: 'Cruz Ventures', issued: 'May 15, 2026', due: 'May 29, 2026', amount: '₱12,400', status: 'paid' },
]

function StatusTag({ status }: { status: string }) {
  const map: Record<string, string> = { paid: 'tag-paid', pending: 'tag-pending', overdue: 'tag-overdue', draft: 'tag-draft' }
  return <span className={`tag ${map[status] ?? 'tag-draft'}`}>{status.charAt(0).toUpperCase() + status.slice(1)}</span>
}

export function InvoicesPage() {
  const { can } = usePermissions()

  return (
    <AppShell title="Invoices" subtitle="All invoices · June 2026">

      <div className="page-header">
        <div>
          <div className="page-title">Invoices</div>
          <div className="page-subtitle">35 total · 4 pending · 3 overdue</div>
        </div>
        {can('create:invoice') && (
          <button className="btn btn-primary btn-sm">
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
            New invoice
          </button>
        )}
      </div>

      <div className="metrics-grid cols-3">
        <div className="metric-card">
          <div className="metric-label">Total invoiced (YTD)</div>
          <div className="metric-value">₱1,240,500</div>
          <div className="metric-change up">↑ 22% vs last year</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Outstanding</div>
          <div className="metric-value">₱134,200</div>
          <div className="metric-change down">3 overdue · 4 pending</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Avg payment time</div>
          <div className="metric-value">8.4 days</div>
          <div className="metric-change up">↓ 1.2 days vs last month</div>
        </div>
      </div>

      <div className="filter-bar">
        <button className="filter-btn active">All (35)</button>
        <button className="filter-btn">Draft (2)</button>
        <button className="filter-btn">Sent (5)</button>
        <button className="filter-btn pending">Pending (4)</button>
        <button className="filter-btn overdue">Overdue (3)</button>
        <button className="filter-btn paid">Paid (21)</button>
        <div className="filter-spacer" />
        <input className="search-input" type="text" placeholder="Search invoices..." />
      </div>

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        <div className="table-scroll">
        <table className="data-table">
          <thead>
            <tr>
              <th>Invoice #</th>
              <th>Client</th>
              <th>Issue date</th>
              <th>Due date</th>
              <th className="col-right">Amount</th>
              <th className="col-center">Status</th>
              <th className="col-center">Actions</th>
            </tr>
          </thead>
          <tbody>
            {invoices.map(inv => (
              <tr key={inv.id}>
                <td><a href="#" className="link">{inv.id}</a></td>
                <td>{inv.client} {inv.fx && <span className="tag tag-fx">{inv.fx}</span>}</td>
                <td>{inv.issued}</td>
                <td>{inv.due}</td>
                <td className="col-right">
                  <span className="amount-primary">{inv.amount}</span>
                  {inv.fxSub && <span className="amount-secondary">{inv.fxSub}</span>}
                </td>
                <td className="col-center"><StatusTag status={inv.status} /></td>
                <td className="col-center">
                  {inv.status === 'overdue' || inv.status === 'pending'
                    ? <button className="btn btn-secondary btn-sm" style={inv.status === 'overdue' ? { color: 'var(--danger-fg)', borderColor: 'var(--danger-bd)' } : {}}>Remind</button>
                    : <button className="btn btn-ghost btn-sm">View</button>}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        </div>
      </div>

    </AppShell>
  )
}
