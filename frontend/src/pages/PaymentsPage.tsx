import { Link } from 'react-router-dom'
import { AppShell } from '../components/layout/AppShell'

export function PaymentsPage() {
  return (
    <AppShell title="Payments" subtitle="GCash · Maya · Card · Bank transfer · June 2026">

      <div className="page-header">
        <div>
          <div className="page-title">Payments</div>
          <div className="page-subtitle">All payment transactions · June 2026</div>
        </div>
        <button className="btn btn-primary btn-sm">
          <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
          Record payment
        </button>
      </div>

      <div className="metrics-grid cols-3">
        <div className="metric-card">
          <div className="metric-label">Received this month</div>
          <div className="metric-value">₱298,750</div>
          <div className="metric-change up">↑ 8.1% vs last</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">Pending clearance</div>
          <div className="metric-value">₱42,500</div>
          <div className="metric-change flat">2 transactions</div>
        </div>
        <div className="metric-card">
          <div className="metric-label">FX received (PHP equiv.)</div>
          <div className="metric-value">₱74,586</div>
          <div className="metric-change flat" style={{ color: 'var(--premium-fg)' }}>USD + SGD invoices</div>
        </div>
      </div>

      <div className="grid-2" style={{ marginBottom: 14 }}>
        <div className="card">
          <div className="card-header"><span className="card-title">Payment methods — June 2026</span></div>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 8 }}>
            <div className="payment-method-card" style={{ background: 'var(--success-bg)' }}>
              <div className="payment-method-icon" style={{ background: '#C2E8D4' }}>
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="#0F5C33" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><rect x="5" y="2" width="14" height="20" rx="2"/><line x1="12" y1="18" x2="12.01" y2="18"/></svg>
              </div>
              <div>
                <div className="payment-method-name" style={{ color: 'var(--success-fg)' }}>GCash</div>
                <div className="payment-method-amount" style={{ color: '#1A7A48' }}>₱124,500 · 42%</div>
              </div>
            </div>
            <div className="payment-method-card" style={{ background: 'var(--info-bg)' }}>
              <div className="payment-method-icon" style={{ background: '#C5D9F2' }}>
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="#0C447C" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><rect x="5" y="2" width="14" height="20" rx="2"/><line x1="12" y1="18" x2="12.01" y2="18"/></svg>
              </div>
              <div>
                <div className="payment-method-name" style={{ color: 'var(--info-fg)' }}>Maya</div>
                <div className="payment-method-amount" style={{ color: '#14408C' }}>₱89,250 · 30%</div>
              </div>
            </div>
            <div className="payment-method-card" style={{ background: 'var(--warning-bg)' }}>
              <div className="payment-method-icon" style={{ background: '#F5DDB8' }}>
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="#7A4A08" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><rect x="1" y="4" width="22" height="16" rx="2"/><line x1="1" y1="10" x2="23" y2="10"/></svg>
              </div>
              <div>
                <div className="payment-method-name" style={{ color: 'var(--warning-fg)' }}>Card</div>
                <div className="payment-method-amount" style={{ color: '#BA7517' }}>₱55,000 · 18%</div>
              </div>
            </div>
            <div className="payment-method-card" style={{ background: '#F1EFE8' }}>
              <div className="payment-method-icon" style={{ background: '#E0DAD8' }}>
                <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="#444441" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round"><line x1="3" y1="22" x2="21" y2="22"/><line x1="6" y1="18" x2="6" y2="11"/><line x1="10" y1="18" x2="10" y2="11"/><line x1="14" y1="18" x2="14" y2="11"/><line x1="18" y1="18" x2="18" y2="11"/><polygon points="12 2 20 7 4 7"/></svg>
              </div>
              <div>
                <div className="payment-method-name" style={{ color: '#444441' }}>Bank transfer</div>
                <div className="payment-method-amount" style={{ color: '#5F5E5A' }}>₱30,000 · 10%</div>
              </div>
            </div>
          </div>
        </div>

        <div className="card">
          <div className="card-header"><span className="card-title">FX payments summary</span></div>
          <table className="data-table">
            <thead>
              <tr><th>Currency</th><th>Amount</th><th className="col-right">PHP equiv.</th></tr>
            </thead>
            <tbody>
              <tr><td>USD <span className="tag tag-fx">USD</span></td><td>$856.00</td><td className="col-right">₱47,936</td></tr>
              <tr><td>SGD <span className="tag tag-fx">SGD</span></td><td>S$650.00</td><td className="col-right">₱26,650</td></tr>
              <tr style={{ fontWeight: 600 }}><td colSpan={2} style={{ color: 'var(--navy)' }}>Total PHP equiv.</td><td className="col-right">₱74,586</td></tr>
            </tbody>
          </table>
          <div style={{ marginTop: 10, fontSize: 11, color: 'var(--muted)' }}>Exchange rates as of Jun 9, 2026 · <span style={{ color: 'var(--navy)', cursor: 'pointer' }}>Override rates</span></div>
        </div>
      </div>

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        <div style={{ padding: '14px 16px 10px' }}><span className="card-title">Transaction history</span></div>
        <div className="table-scroll">
        <table className="data-table">
          <thead>
            <tr><th>Date</th><th>Invoice</th><th>Client</th><th>Method</th><th className="col-right">Amount</th><th className="col-center">Status</th></tr>
          </thead>
          <tbody>
            <tr>
              <td>Jun 8, 2026</td>
              <td><Link to="/invoices" className="link">INV-043</Link></td>
              <td>Lim Enterprises</td><td>GCash</td>
              <td className="col-right amount-primary">₱15,800</td>
              <td className="col-center"><span className="tag tag-paid">Cleared</span></td>
            </tr>
            <tr>
              <td>Jun 7, 2026</td>
              <td><Link to="/invoices" className="link">INV-041</Link></td>
              <td>Reyes Corp</td>
              <td>Bank transfer <span className="tag tag-fx">USD</span></td>
              <td className="col-right"><span className="amount-primary">$856.00</span><span className="amount-secondary">≈ ₱47,936</span></td>
              <td className="col-center"><span className="tag tag-paid">Cleared</span></td>
            </tr>
            <tr>
              <td>Jun 5, 2026</td>
              <td><Link to="/invoices" className="link">INV-039</Link></td>
              <td>Morales &amp; Co.</td>
              <td>Bank transfer <span className="tag tag-fx">SGD</span></td>
              <td className="col-right"><span className="amount-primary">S$650.00</span><span className="amount-secondary">≈ ₱26,650</span></td>
              <td className="col-center"><span className="tag tag-paid">Cleared</span></td>
            </tr>
            <tr>
              <td>Jun 3, 2026</td>
              <td><Link to="/invoices" className="link">INV-038</Link></td>
              <td>Santos Trading</td><td>Maya</td>
              <td className="col-right amount-primary">₱89,250</td>
              <td className="col-center"><span className="tag tag-pending">Pending</span></td>
            </tr>
          </tbody>
        </table>
        </div>
      </div>

    </AppShell>
  )
}
