import { useCallback, useEffect, useState } from 'react'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { useToast } from '../../contexts/ToastContext'
import { usePermissions } from '../../hooks/usePermissions'

interface Plan { tier: string; name: string; priceMonthlyPhp: number | null; features: string[] }
interface Subscription {
  planTier: string; effectiveTier: string; status: string; renewsAt: string | null; cancelAtPeriodEnd: boolean
  nextAmountPhp: number | null; pastDueSince: string | null; graceEndsAt: string | null; gated: boolean
  override: { tier: string; expiresAt: string | null } | null; providerConfigured: boolean; plans: Plan[]
}

const date = (iso: string | null) => (iso ? new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' }) : '—')
const errorOf = (err: unknown, fallback: string) => (err as { response?: { data?: { error?: string } } }).response?.data?.error ?? fallback

export function BillingPage() {
  const toast = useToast()
  const { can } = usePermissions()
  const isOwner = can('manage:billing')
  const [sub, setSub] = useState<Subscription | null>(null)
  const [loadError, setLoadError] = useState(false)
  const [busy, setBusy] = useState(false)

  const load = useCallback(() => {
    setLoadError(false)
    apiClient.get<Subscription>('/api/billing/subscription').then(r => setSub(r.data)).catch(() => setLoadError(true))
  }, [])
  useEffect(() => { load() }, [load])

  async function run(fn: () => Promise<unknown>, ok: string) {
    setBusy(true)
    try { await fn(); toast.success(ok); load() }
    catch (err) { toast.error(errorOf(err, 'Something went wrong. Please try again.')) }
    finally { setBusy(false) }
  }

  const header = <div className="page-header"><div><div className="page-title">Billing</div><div className="page-subtitle">Your plan and subscription</div></div></div>

  if (loadError) return <AppShell title="Billing" subtitle="">{header}<div className="alert alert-danger" role="alert">Could not load billing. <button className="btn btn-ghost btn-sm" onClick={load}>Retry</button></div></AppShell>
  if (!sub) return <AppShell title="Billing" subtitle="">{header}<div aria-busy="true">Loading…</div></AppShell>

  const current = sub.plans.find(p => p.tier === sub.effectiveTier)
  const paid = sub.planTier !== 'free' && sub.status !== 'cancelled'

  return (
    <AppShell title="Billing" subtitle="Your plan and subscription">
      {header}

      {sub.status === 'past_due' && (
        <div className="alert alert-danger" role="alert" style={{ marginBottom: 12 }}>
          Your last payment failed. {sub.gated ? 'Paid features are paused until payment is updated. Your data is safe.' : `Update your payment method before ${date(sub.graceEndsAt)} to keep paid features.`}
        </div>
      )}
      {sub.cancelAtPeriodEnd && <div className="alert alert-warning" role="status" style={{ marginBottom: 12 }}>Your plan ends on {date(sub.renewsAt)}. You keep full access until then.</div>}

      <div className="card" style={{ marginBottom: 12 }}>
        <div className="card-title">Current plan</div>
        <div style={{ fontSize: 22, fontWeight: 700 }} data-testid="current-plan">{current?.name ?? sub.effectiveTier}</div>
        {sub.override && <span className="badge badge-info" data-testid="override-badge">Set by TechCoeur{sub.override.expiresAt ? ` until ${date(sub.override.expiresAt)}` : ''}</span>}
        <div style={{ fontSize: 13, color: 'var(--muted)', marginTop: 4 }}>
          Status: {sub.status.replace('_', ' ')}{paid && sub.renewsAt ? ` · ${sub.cancelAtPeriodEnd ? 'Ends' : 'Renews'} ${date(sub.renewsAt)}` : ''}
        </div>
        {isOwner && paid && (
          <div style={{ marginTop: 8 }}>
            {sub.cancelAtPeriodEnd
              ? <button className="btn btn-primary btn-sm" disabled={busy} onClick={() => run(() => apiClient.post('/api/billing/reactivate'), 'Subscription reactivated.')}>Keep my plan</button>
              : <button className="btn btn-ghost btn-sm" disabled={busy} onClick={() => { if (window.confirm('Cancel at the end of the billing period? You keep access until then.')) void run(() => apiClient.post('/api/billing/cancel'), 'Cancellation scheduled.') }}>Cancel plan</button>}
          </div>
        )}
      </div>

      <div className="card">
        <div className="card-title">Plans</div>
        {!isOwner && <div style={{ fontSize: 12, color: 'var(--muted)', marginBottom: 8 }}>Only an owner can change the plan.</div>}
        {!sub.providerConfigured && <div className="alert alert-info" style={{ marginBottom: 8 }}>Online upgrades aren't available yet. Contact support to change your plan.</div>}
        <div style={{ display: 'grid', gridTemplateColumns: 'repeat(auto-fit, minmax(190px, 1fr))', gap: 12 }}>
          {sub.plans.map(p => (
            <div key={p.tier} className="card" style={{ border: p.tier === sub.effectiveTier ? '2px solid var(--navy)' : undefined }}>
              <div style={{ fontWeight: 600 }}>{p.name}</div>
              <div style={{ fontSize: 13 }}>{p.priceMonthlyPhp === null ? 'Pricing coming soon' : p.priceMonthlyPhp === 0 ? 'Free' : `₱${p.priceMonthlyPhp.toLocaleString()}/mo`}</div>
              <ul style={{ fontSize: 12, paddingLeft: 16 }}>{p.features.map(f => <li key={f}>{f}</li>)}</ul>
              {p.tier === sub.effectiveTier
                ? <span className="badge badge-success">Current</span>
                : isOwner && p.tier !== 'free' && <button className="btn btn-primary btn-sm" disabled={busy || !sub.providerConfigured} onClick={() => run(() => apiClient.post('/api/billing/checkout', { planTier: p.tier }), 'Redirecting to checkout…')}>Choose {p.name}</button>}
            </div>
          ))}
        </div>
      </div>
    </AppShell>
  )
}
