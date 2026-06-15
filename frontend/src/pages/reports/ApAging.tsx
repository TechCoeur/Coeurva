import { AppShell } from '../../components/layout/AppShell'

export function ApAgingPage() {
  return (
    <AppShell title="AP Aging" subtitle="Accounts payable aging report">
      <div className="page-header">
        <div>
          <div className="page-title">AP Aging</div>
          <div className="page-subtitle">Accounts payable by age</div>
        </div>
      </div>

      <div className="card" style={{ padding: 40, textAlign: 'center' }}>
        <div style={{ fontSize: 32, marginBottom: 12 }}>🧾</div>
        <div style={{ fontWeight: 600, fontSize: 15, color: 'var(--navy)', marginBottom: 8 }}>
          Vendor Bills — Coming Soon
        </div>
        <div style={{ color: 'var(--muted)', fontSize: 13, maxWidth: 360, margin: '0 auto' }}>
          AP aging tracking for vendor bills will be available in a future release.
        </div>
      </div>
    </AppShell>
  )
}
