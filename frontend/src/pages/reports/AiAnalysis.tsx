import { AppShell } from '../../components/layout/AppShell'

/** Placeholder until CRVA-98 ships; /reports/ai no longer renders the Reports hub. */
export function AiAnalysisPage() {
  return (
    <AppShell title="AI Analysis" subtitle="Ask questions about your financials">
      <div className="card" style={{ textAlign: 'center', padding: 40 }}>
        <div className="card-title" style={{ marginBottom: 8 }}>AI Analysis — coming soon</div>
        <div style={{ color: 'var(--muted)', fontSize: 13 }}>
          We are building a Pro assistant that answers questions about your own financial data.
        </div>
      </div>
    </AppShell>
  )
}
