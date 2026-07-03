import { useEffect, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'
import { useToast } from '../../contexts/ToastContext'

// ── Types ──────────────────────────────────────────────────────────────────

interface TenantProfile {
  tenantId: string
  businessName: string
  ownerEmail: string | null
  isActive: boolean
  suspensionReason: string | null
  suspendedAt: string | null
  createdAt: string
  planTier: string | null
  payMongoSubscriptionId: string | null
  subscriptionStatus: string | null
  nextBillingDate: string | null
  nextBillingAmountPhp: number | null
  userCount: number
  seatLimit: number
  invoiceCount: number
}

interface PlanHistoryEntry {
  planTier: string
  startedAt: string
  endedAt: string | null
}

interface BillingTransaction {
  transactionId: string
  amountPhp: number
  status: string
  processedAt: string
  payMongoPaymentId: string | null
}

interface TenantUser {
  userId: string
  fullName: string
  email: string
  role: 'Owner' | 'Accountant' | 'Staff' | 'Viewer'
  isActive: boolean
  lastLoginAt: string | null
  createdAt: string
}

interface ProfileData {
  profile: TenantProfile
  planHistory: PlanHistoryEntry[]
  recentBilling: BillingTransaction[]
}

// ── Helpers ────────────────────────────────────────────────────────────────

const fmtDate = (iso: string) =>
  new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' })

const fmtDateTime = (iso: string) =>
  new Date(iso).toLocaleString('en-PH', {
    year: 'numeric', month: 'short', day: 'numeric',
    hour: '2-digit', minute: '2-digit',
  })

const fmtPeso = (n: number) =>
  '₱' + n.toLocaleString('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 })

const planLabel = (tier: string | null) => {
  if (!tier) return 'Free'
  return tier.charAt(0).toUpperCase() + tier.slice(1)
}

const txStatusClass = (status: string) => {
  switch (status.toLowerCase()) {
    case 'paid': return 'tp-tx-badge tp-tx-badge--paid'
    case 'pending': return 'tp-tx-badge tp-tx-badge--pending'
    case 'failed': return 'tp-tx-badge tp-tx-badge--failed'
    case 'refunded': return 'tp-tx-badge tp-tx-badge--refunded'
    default: return 'tp-tx-badge'
  }
}

// ── Sub-components ─────────────────────────────────────────────────────────

function MetricCard({ label, value, sub }: { label: string; value: React.ReactNode; sub?: string }) {
  return (
    <div className="tp-metric-card">
      <div className="tp-metric-label">{label}</div>
      <div className="tp-metric-value">{value}</div>
      {sub && <div className="tp-metric-sub">{sub}</div>}
    </div>
  )
}

function SuspensionBanner({ reason, since }: { reason: string | null; since: string | null }) {
  return (
    <div className="tp-suspension-banner">
      <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" className="tp-suspension-icon">
        <circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>
      </svg>
      <div>
        <div className="tp-suspension-title">Tenant Suspended</div>
        {reason && <div className="tp-suspension-reason">Reason: {reason}</div>}
        {since && <div className="tp-suspension-since">Suspended on {fmtDateTime(since)}</div>}
      </div>
    </div>
  )
}

function OverviewTab({ data, tenantId, session }: { data: ProfileData; tenantId: string; session: { access_token: string } | null }) {
  const { profile } = data
  const seatPct = profile.seatLimit > 0
    ? Math.round((profile.userCount / profile.seatLimit) * 100)
    : 0

  return (
    <div className="tp-tab-content">
      <div className="tp-metrics-grid">
        <MetricCard
          label="Current Plan"
          value={planLabel(profile.planTier)}
          sub={profile.subscriptionStatus ?? undefined}
        />
        <MetricCard
          label="Users"
          value={`${profile.userCount} / ${profile.seatLimit}`}
          sub={`${seatPct}% of seats used`}
        />
        <MetricCard
          label="Total Invoices"
          value={profile.invoiceCount.toLocaleString()}
        />
        <MetricCard
          label="Member Since"
          value={fmtDate(profile.createdAt)}
        />
      </div>

      <div className="tp-section">
        <div className="tp-section-title">Seat Usage</div>
        <div className="tp-seat-bar-wrap">
          <div className="tp-seat-bar">
            <div className="tp-seat-bar-fill" style={{ width: `${Math.min(seatPct, 100)}%` }} />
          </div>
          <span className="tp-seat-bar-label">{profile.userCount} of {profile.seatLimit} seats</span>
        </div>
      </div>

      <div className="tp-section">
        <div className="tp-section-title">Account Details</div>
        <div className="tp-detail-grid">
          <div className="tp-detail-row">
            <span className="tp-detail-key">Tenant ID</span>
            <span className="tp-detail-val tp-mono">{profile.tenantId}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Owner Email</span>
            <span className="tp-detail-val">{profile.ownerEmail ?? '—'}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Created</span>
            <span className="tp-detail-val">{fmtDate(profile.createdAt)}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Status</span>
            <span className="tp-detail-val">
              <span className={`admin-status-badge admin-status-badge--${profile.isActive ? 'active' : 'suspended'}`}>
                {profile.isActive ? 'Active' : 'Suspended'}
              </span>
            </span>
          </div>
        </div>
      </div>

      <ErrorsSection tenantId={tenantId} session={session} />
    </div>
  )
}

// ── Errors Section (Overview tab) ────────────────────────────────────────────

interface AppErrorEntry {
  id: string
  errorType: string
  source: string
  message: string
  stackTrace: string | null
  httpStatus: number | null
  occurredAt: string
}

interface ErrorsResponse {
  count: number
  errors: AppErrorEntry[]
}

function ErrorMessageCell({ message }: { message: string }) {
  const [expanded, setExpanded] = useState(false)
  const truncated = message.length > 80
  const shown = expanded || !truncated ? message : message.slice(0, 80) + '…'

  return (
    <span style={{ fontSize: 12 }}>
      {shown}
      {truncated && (
        <button
          onClick={() => setExpanded(x => !x)}
          style={{ marginLeft: 6, fontSize: 11, color: '#14408C', background: 'none', border: 'none', cursor: 'pointer', padding: 0 }}
        >
          {expanded ? 'less' : 'more'}
        </button>
      )}
    </span>
  )
}

function ErrorsTable({ errors }: { errors: AppErrorEntry[] }) {
  return (
    <div className="admin-table-wrap">
      <table className="admin-table">
        <thead>
          <tr>
            <th className="admin-table-th" style={{ width: 160 }}>Timestamp</th>
            <th className="admin-table-th" style={{ width: 120 }}>Type</th>
            <th className="admin-table-th" style={{ width: 160 }}>Source</th>
            <th className="admin-table-th">Message</th>
            <th className="admin-table-th" style={{ width: 70 }}>HTTP</th>
          </tr>
        </thead>
        <tbody>
          {errors.map(e => (
            <tr key={e.id} className="admin-table-row">
              <td className="admin-table-cell" style={{ fontSize: 12, color: '#64748b', whiteSpace: 'nowrap' }}>
                {fmtDateTime(e.occurredAt)}
              </td>
              <td className="admin-table-cell" style={{ fontSize: 12 }}>{e.errorType}</td>
              <td className="admin-table-cell" style={{ fontSize: 12, fontFamily: 'monospace' }}>{e.source}</td>
              <td className="admin-table-cell"><ErrorMessageCell message={e.message} /></td>
              <td className="admin-table-cell" style={{ fontSize: 12 }}>{e.httpStatus ?? '—'}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function ErrorsSection({ tenantId, session }: { tenantId: string; session: { access_token: string } | null }) {
  const [data, setData] = useState<ErrorsResponse | null>(null)
  const [loading, setLoading] = useState(true)
  const [showModal, setShowModal] = useState(false)

  useEffect(() => {
    setLoading(true)
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/errors?days=30`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(async res => {
        if (!res.ok) throw new Error('Failed to load errors.')
        return res.json() as Promise<ErrorsResponse>
      })
      .then(setData)
      .catch(() => setData(null))
      .finally(() => setLoading(false))
  }, [tenantId, session])

  const count = data?.count ?? 0
  const recent = (data?.errors ?? []).slice(0, 5)

  return (
    <div className="tp-section">
      <div className="tp-section-title" style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
        Errors (last 30 days)
        {!loading && (
          <span style={{
            fontSize: 11, fontWeight: 700, padding: '2px 8px', borderRadius: 12,
            background: count > 0 ? '#fee2e2' : '#dcfce7',
            color: count > 0 ? '#b91c1c' : '#15803d',
          }}>
            {count > 0 ? `${count} error${count === 1 ? '' : 's'}` : '✓ 0 errors'}
          </span>
        )}
      </div>

      {loading ? (
        <div className="tp-loading" style={{ paddingTop: '1rem' }}>
          <div className="admin-spinner" />
          <span>Loading errors…</span>
        </div>
      ) : recent.length === 0 ? (
        <div className="tp-empty">No errors in the last 30 days.</div>
      ) : (
        <>
          <ErrorsTable errors={recent} />
          <button
            onClick={() => setShowModal(true)}
            style={{ alignSelf: 'flex-start', fontSize: 12, color: '#14408C', background: 'none', border: 'none', cursor: 'pointer', padding: 0, fontWeight: 600 }}
          >
            View all errors →
          </button>
        </>
      )}

      {showModal && (
        <ErrorsLogModal tenantId={tenantId} session={session} onClose={() => setShowModal(false)} />
      )}
    </div>
  )
}

function ErrorsLogModal({ tenantId, session, onClose }: {
  tenantId: string
  session: { access_token: string } | null
  onClose: () => void
}) {
  const [days, setDays] = useState(30)
  const [filterType, setFilterType] = useState('')
  const [data, setData] = useState<ErrorsResponse | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    setLoading(true)
    setError(null)
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/errors?days=${days}`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(async res => {
        if (!res.ok) throw new Error('Failed to load errors.')
        return res.json() as Promise<ErrorsResponse>
      })
      .then(setData)
      .catch(e => setError(e.message))
      .finally(() => setLoading(false))
  }, [tenantId, session, days])

  const errorTypes = Array.from(new Set((data?.errors ?? []).map(e => e.errorType))).sort()
  const filtered = (data?.errors ?? []).filter(e => !filterType || e.errorType === filterType)

  const exportCsv = () => {
    const escape = (v: string) => `"${v.replace(/"/g, '""')}"`
    const header = 'Timestamp (UTC),Type,Source,Message,HTTP Status\n'
    const rows = filtered.map(e => [
      new Date(e.occurredAt).toISOString(),
      escape(e.errorType),
      escape(e.source),
      escape(e.message),
      e.httpStatus ?? '',
    ].join(','))
    const blob = new Blob([header + rows.join('\n')], { type: 'text/csv' })
    const url = URL.createObjectURL(blob)
    const a = document.createElement('a')
    a.href = url
    a.download = `errors-${tenantId}-${new Date().toISOString().slice(0, 10)}.csv`
    a.click()
    URL.revokeObjectURL(url)
  }

  return (
    <div className="admin-modal-overlay" onClick={onClose}>
      <div className="admin-modal" onClick={e => e.stopPropagation()} style={{ maxWidth: 820, width: '90%' }}>
        <div className="admin-modal-header">
          <div className="admin-modal-title">All Errors</div>
          <button className="admin-modal-close" onClick={onClose}>×</button>
        </div>

        <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'flex-end', padding: '12px 0' }}>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>Time Range</label>
            <select value={days} onChange={e => setDays(Number(e.target.value))} style={selectStyle}>
              <option value={7}>Last 7 days</option>
              <option value={30}>Last 30 days</option>
              <option value={90}>Last 90 days</option>
              <option value={365}>Last 365 days</option>
            </select>
          </div>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>Error Type</label>
            <select value={filterType} onChange={e => setFilterType(e.target.value)} style={selectStyle}>
              <option value="">All types</option>
              {errorTypes.map(t => <option key={t} value={t}>{t}</option>)}
            </select>
          </div>
          <div style={{ marginLeft: 'auto' }}>
            <button onClick={exportCsv} disabled={filtered.length === 0} style={btnExportStyle}>
              ↓ Export CSV
            </button>
          </div>
        </div>

        {loading ? (
          <div className="tp-loading" style={{ paddingTop: '1rem' }}>
            <div className="admin-spinner" />
            <span>Loading errors…</span>
          </div>
        ) : error ? (
          <div className="tp-error"><p>{error}</p></div>
        ) : filtered.length === 0 ? (
          <div className="tp-empty">No errors found for the selected filters.</div>
        ) : (
          <div style={{ maxHeight: 420, overflowY: 'auto' }}>
            <ErrorsTable errors={filtered} />
          </div>
        )}
      </div>
    </div>
  )
}

// ── Plan Override / Suspend / Reinstate Modals ────────────────────────────

const PLAN_TIERS = ['Starter', 'Pro', 'Business', 'Enterprise']

function OverridePlanModal({ tenantId, session, onClose, onSuccess }: {
  tenantId: string
  session: { access_token: string } | null
  onClose: () => void
  onSuccess: () => void
}) {
  const toast = useToast()
  const [newPlan, setNewPlan] = useState(PLAN_TIERS[0])
  const [expiresAt, setExpiresAt] = useState('')
  const [reason, setReason] = useState('')
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const reasonMissing = !reason.trim()

  const submit = async () => {
    if (reasonMissing) return
    setLoading(true)
    setError(null)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/plan-override`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${session?.access_token}` },
        body: JSON.stringify({
          new_plan: newPlan,
          expires_at: expiresAt || null,
          reason: reason.trim(),
        }),
      })
      if (!res.ok) {
        const body = await res.json().catch(() => ({}))
        throw new Error(body.error ?? 'Failed to override plan.')
      }
      toast.success('Plan override applied.')
      onSuccess()
      onClose()
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Failed to override plan.')
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="admin-modal-overlay" onClick={onClose}>
      <div className="admin-modal" onClick={e => e.stopPropagation()}>
        <div className="admin-modal-header">
          <div className="admin-modal-title">Override Plan</div>
          <button className="admin-modal-close" onClick={onClose}>×</button>
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: 12, padding: '12px 0' }}>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label style={{ fontSize: 12, color: '#64748b', fontWeight: 600 }}>New Plan</label>
            <select value={newPlan} onChange={e => setNewPlan(e.target.value)} style={selectStyle}>
              {PLAN_TIERS.map(t => <option key={t} value={t}>{t}</option>)}
            </select>
          </div>

          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label style={{ fontSize: 12, color: '#64748b', fontWeight: 600 }}>Expiry Date (optional)</label>
            <input type="date" value={expiresAt} onChange={e => setExpiresAt(e.target.value)} style={inputStyle} />
          </div>

          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label htmlFor="override-plan-reason" style={{ fontSize: 12, color: '#64748b', fontWeight: 600 }}>Reason (required)</label>
            <textarea
              id="override-plan-reason"
              value={reason}
              onChange={e => setReason(e.target.value)}
              rows={3}
              style={{ ...inputStyle, resize: 'vertical', fontFamily: 'inherit' }}
            />
            {reasonMissing && <div style={{ fontSize: 11, color: '#b91c1c' }}>A reason is required.</div>}
          </div>

          <div style={{ fontSize: 11, color: '#94a3b8' }}>
            This action will be logged against your admin account.
          </div>

          {error && <div className="tp-error" style={{ padding: 0 }}><p>{error}</p></div>}

          <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', paddingTop: 4 }}>
            <button onClick={onClose} style={btnSecondaryStyle} disabled={loading}>Cancel</button>
            <button onClick={submit} style={btnPrimaryStyle} disabled={loading || reasonMissing}>
              {loading ? 'Applying…' : 'Confirm'}
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}

function SuspendReinstateModal({ tenantId, session, mode, onClose, onSuccess }: {
  tenantId: string
  session: { access_token: string } | null
  mode: 'suspend' | 'reinstate'
  onClose: () => void
  onSuccess: () => void
}) {
  const toast = useToast()
  const [reason, setReason] = useState('')
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)

  const reasonMissing = mode === 'suspend' && !reason.trim()

  const submit = async () => {
    if (reasonMissing) return
    setLoading(true)
    setError(null)
    try {
      const path = mode === 'suspend' ? 'suspend' : 'reinstate'
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/${path}`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${session?.access_token}` },
        body: mode === 'suspend' ? JSON.stringify({ reason: reason.trim() }) : undefined,
      })
      if (!res.ok) {
        const body = await res.json().catch(() => ({}))
        throw new Error(body.error ?? `Failed to ${mode} tenant.`)
      }
      toast.success(mode === 'suspend' ? 'Tenant suspended.' : 'Tenant reinstated.')
      onSuccess()
      onClose()
    } catch (e) {
      setError(e instanceof Error ? e.message : `Failed to ${mode} tenant.`)
    } finally {
      setLoading(false)
    }
  }

  return (
    <div className="admin-modal-overlay" onClick={onClose}>
      <div className="admin-modal" onClick={e => e.stopPropagation()}>
        <div className="admin-modal-header">
          <div className="admin-modal-title">{mode === 'suspend' ? 'Suspend Account' : 'Reinstate Account'}</div>
          <button className="admin-modal-close" onClick={onClose}>×</button>
        </div>

        <div style={{ display: 'flex', flexDirection: 'column', gap: 12, padding: '12px 0' }}>
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
            <label htmlFor="suspend-reinstate-reason" style={{ fontSize: 12, color: '#64748b', fontWeight: 600 }}>
              Reason {mode === 'suspend' ? '(required)' : '(optional)'}
            </label>
            <textarea
              id="suspend-reinstate-reason"
              value={reason}
              onChange={e => setReason(e.target.value)}
              rows={3}
              style={{ ...inputStyle, resize: 'vertical', fontFamily: 'inherit' }}
            />
            {reasonMissing && <div style={{ fontSize: 11, color: '#b91c1c' }}>A reason is required.</div>}
          </div>

          <div style={{ fontSize: 11, color: '#94a3b8' }}>
            This action will be logged against your admin account.
          </div>

          {error && <div className="tp-error" style={{ padding: 0 }}><p>{error}</p></div>}

          <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', paddingTop: 4 }}>
            <button onClick={onClose} style={btnSecondaryStyle} disabled={loading}>Cancel</button>
            <button
              onClick={submit}
              style={mode === 'suspend' ? btnDangerStyle : btnPrimaryStyle}
              disabled={loading || reasonMissing}
            >
              {loading ? 'Working…' : 'Confirm'}
            </button>
          </div>
        </div>
      </div>
    </div>
  )
}

function SubscriptionTab({ data }: { data: ProfileData }) {
  const { profile, planHistory, recentBilling } = data

  return (
    <div className="tp-tab-content">
      <div className="tp-section">
        <div className="tp-section-title">Current Subscription</div>
        <div className="tp-detail-grid">
          <div className="tp-detail-row">
            <span className="tp-detail-key">Plan</span>
            <span className="tp-detail-val">{planLabel(profile.planTier)}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Status</span>
            <span className="tp-detail-val">{profile.subscriptionStatus ?? '—'}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">PayMongo Subscription ID</span>
            <span className="tp-detail-val tp-mono">{profile.payMongoSubscriptionId ?? '—'}</span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Next Billing Date</span>
            <span className="tp-detail-val">
              {profile.nextBillingDate ? fmtDate(profile.nextBillingDate) : '—'}
            </span>
          </div>
          <div className="tp-detail-row">
            <span className="tp-detail-key">Next Billing Amount</span>
            <span className="tp-detail-val">
              {profile.nextBillingAmountPhp != null ? fmtPeso(profile.nextBillingAmountPhp) : '—'}
            </span>
          </div>
        </div>
      </div>

      {planHistory.length > 0 && (
        <div className="tp-section">
          <div className="tp-section-title">Plan History</div>
          <div className="admin-table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th className="admin-table-th">Plan</th>
                  <th className="admin-table-th">Started</th>
                  <th className="admin-table-th">Ended</th>
                </tr>
              </thead>
              <tbody>
                {planHistory.map((h, i) => (
                  <tr key={i} className="admin-table-row">
                    <td className="admin-table-cell admin-table-cell--name">{planLabel(h.planTier)}</td>
                    <td className="admin-table-cell">{fmtDate(h.startedAt)}</td>
                    <td className="admin-table-cell">{h.endedAt ? fmtDate(h.endedAt) : <span className="tp-current-badge">Current</span>}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}

      <div className="tp-section">
        <div className="tp-section-title">Recent Billing (last 12)</div>
        {recentBilling.length === 0 ? (
          <div className="tp-empty">No billing transactions on record.</div>
        ) : (
          <div className="admin-table-wrap">
            <table className="admin-table">
              <thead>
                <tr>
                  <th className="admin-table-th">Transaction ID</th>
                  <th className="admin-table-th">PayMongo ID</th>
                  <th className="admin-table-th">Amount</th>
                  <th className="admin-table-th">Status</th>
                  <th className="admin-table-th">Processed</th>
                </tr>
              </thead>
              <tbody>
                {recentBilling.map(tx => (
                  <tr key={tx.transactionId} className="admin-table-row">
                    <td className="admin-table-cell admin-table-cell--id tp-mono">{tx.transactionId.slice(0, 8)}…</td>
                    <td className="admin-table-cell tp-mono">{tx.payMongoPaymentId ?? '—'}</td>
                    <td className="admin-table-cell">{fmtPeso(tx.amountPhp)}</td>
                    <td className="admin-table-cell"><span className={txStatusClass(tx.status)}>{tx.status}</span></td>
                    <td className="admin-table-cell">{fmtDateTime(tx.processedAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
    </div>
  )
}

// Note: user management actions (deactivation, role changes) are intentionally absent from
// admin portal v1 — tenant owners manage their own users. Admin portal is investigative only.
function UsersTab({ tenantId, session }: { tenantId: string; session: { access_token: string } | null }) {
  const [users, setUsers] = useState<TenantUser[]>([])
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    setLoading(true)
    setError(null)
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/users`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(async res => {
        if (!res.ok) throw new Error('Failed to load users.')
        return res.json() as Promise<TenantUser[]>
      })
      .then(setUsers)
      .catch(e => setError(e.message))
      .finally(() => setLoading(false))
  }, [tenantId, session])

  const roleBadgeStyle = (role: TenantUser['role']): React.CSSProperties => {
    switch (role) {
      case 'Owner':      return { backgroundColor: '#14408C', color: '#fff' }
      case 'Accountant': return { backgroundColor: '#1A7A48', color: '#fff' }
      case 'Staff':      return { backgroundColor: '#6b7280', color: '#fff' }
      case 'Viewer':     return { backgroundColor: '#e5e7eb', color: '#374151' }
    }
  }

  if (loading) {
    return (
      <div className="tp-tab-content">
        <div className="tp-loading" style={{ paddingTop: '2rem' }}>
          <div className="admin-spinner" />
          <span>Loading users…</span>
        </div>
      </div>
    )
  }

  if (error) {
    return (
      <div className="tp-tab-content">
        <div className="tp-error"><p>{error}</p></div>
      </div>
    )
  }

  if (users.length === 0) {
    return (
      <div className="tp-tab-content">
        <div className="tp-empty tp-empty--centered">
          <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" style={{ opacity: 0.3 }}>
            <path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/>
            <path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>
          </svg>
          <p>No users found for this tenant.</p>
        </div>
      </div>
    )
  }

  return (
    <div className="tp-tab-content">
      <div className="admin-table-wrap">
        <table className="admin-table">
          <thead>
            <tr>
              <th className="admin-table-th">Name</th>
              <th className="admin-table-th">Email</th>
              <th className="admin-table-th">Role</th>
              <th className="admin-table-th">Status</th>
              <th className="admin-table-th">Last Login</th>
              <th className="admin-table-th">Member Since</th>
            </tr>
          </thead>
          <tbody>
            {users.map(u => (
              <tr key={u.userId} className="admin-table-row">
                <td className="admin-table-cell admin-table-cell--name">{u.fullName}</td>
                <td className="admin-table-cell">{u.email}</td>
                <td className="admin-table-cell">
                  <span
                    className="tp-role-badge"
                    style={roleBadgeStyle(u.role)}
                  >
                    {u.role}
                  </span>
                </td>
                <td className="admin-table-cell">
                  <span className={`admin-status-badge admin-status-badge--${u.isActive ? 'active' : 'suspended'}`}>
                    {u.isActive ? 'Active' : 'Inactive'}
                  </span>
                </td>
                <td className="admin-table-cell">
                  {u.lastLoginAt ? fmtDateTime(u.lastLoginAt) : '—'}
                </td>
                <td className="admin-table-cell">{fmtDate(u.createdAt)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  )
}

// ── Activity Tab ───────────────────────────────────────────────────────────

interface ActivityEntry {
  id: string
  subAccountId: string | null
  userId: string | null
  action: string
  entityType: string
  entityId: string
  beforeSnapshot: string | null
  afterSnapshot: string | null
  ipAddress: string | null
  createdAt: string
  performerName: string | null
  performerEmail: string | null
}

interface ActivityPage {
  totalCount: number
  page: number
  pageSize: number
  entries: ActivityEntry[]
}

const ACTION_TYPES = ['', 'INSERT', 'UPDATE', 'SOFT_DELETE']
const ENTITY_TYPES = ['', 'Invoice', 'Payment', 'JournalEntry', 'JournalEntryLine', 'ChartOfAccount', 'SubAccount', 'TenantUser', 'Tenant']

const actionBadgeStyle = (action: string): React.CSSProperties => {
  switch (action) {
    case 'INSERT':      return { backgroundColor: '#dcfce7', color: '#15803d' }
    case 'UPDATE':      return { backgroundColor: '#dbeafe', color: '#1d4ed8' }
    case 'SOFT_DELETE': return { backgroundColor: '#fee2e2', color: '#b91c1c' }
    default:            return { backgroundColor: '#f1f5f9', color: '#475569' }
  }
}

const actionLabel = (action: string) =>
  action === 'SOFT_DELETE' ? 'Delete' : action.charAt(0) + action.slice(1).toLowerCase()

function JsonViewer({ label, json }: { label: string; json: string | null }) {
  const [open, setOpen] = useState(false)
  if (!json) return <span style={{ color: '#cbd5e1' }}>—</span>

  let formatted = json
  try { formatted = JSON.stringify(JSON.parse(json), null, 2) } catch { /* keep raw */ }

  return (
    <div>
      <button
        onClick={() => setOpen(o => !o)}
        style={{
          fontSize: 11, padding: '2px 8px', borderRadius: 4, border: '1px solid #e2e8f0',
          background: '#f8fafc', cursor: 'pointer', color: '#475569',
        }}
      >
        {open ? '▲' : '▼'} {label}
      </button>
      {open && (
        <pre style={{
          marginTop: 6, padding: '8px 10px', borderRadius: 6, background: '#1e293b',
          color: '#e2e8f0', fontSize: 11, overflowX: 'auto', maxHeight: 200, whiteSpace: 'pre-wrap',
          wordBreak: 'break-all',
        }}>
          {formatted}
        </pre>
      )}
    </div>
  )
}

function CopyButton({ text }: { text: string }) {
  const [copied, setCopied] = useState(false)
  const copy = () => {
    navigator.clipboard.writeText(text)
    setCopied(true)
    setTimeout(() => setCopied(false), 1500)
  }
  return (
    <button
      onClick={copy}
      title="Copy"
      style={{
        padding: '1px 5px', fontSize: 10, borderRadius: 3, border: '1px solid #e2e8f0',
        background: '#f8fafc', cursor: 'pointer', color: '#94a3b8', flexShrink: 0,
      }}
    >
      {copied ? '✓' : 'copy'}
    </button>
  )
}

const fmtPHTime = (iso: string) =>
  new Date(iso).toLocaleString('en-PH', {
    timeZone: 'Asia/Manila',
    year: 'numeric', month: 'short', day: 'numeric',
    hour: '2-digit', minute: '2-digit', second: '2-digit',
  })

function ActivityTab({ tenantId, session }: { tenantId: string; session: { access_token: string } | null }) {
  const [data, setData] = useState<ActivityPage | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [exporting, setExporting] = useState(false)

  const [filterAction, setFilterAction] = useState('')
  const [filterEntityType, setFilterEntityType] = useState('')
  const [filterFrom, setFilterFrom] = useState('')
  const [filterTo, setFilterTo] = useState('')
  const [page, setPage] = useState(1)

  const pageSize = 50

  const buildParams = (pg: number) => {
    const p = new URLSearchParams()
    if (filterAction) p.set('action', filterAction)
    if (filterEntityType) p.set('entityType', filterEntityType)
    if (filterFrom) p.set('fromDate', filterFrom)
    if (filterTo) p.set('toDate', filterTo)
    p.set('page', String(pg))
    p.set('pageSize', String(pageSize))
    return p.toString()
  }

  const load = (pg: number) => {
    setLoading(true)
    setError(null)
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/activity?${buildParams(pg)}`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(async res => {
        if (!res.ok) throw new Error('Failed to load activity log.')
        return res.json() as Promise<ActivityPage>
      })
      .then(setData)
      .catch(e => setError(e.message))
      .finally(() => setLoading(false))
  }

  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { load(page) }, [tenantId, session, page, filterAction, filterEntityType, filterFrom, filterTo])

  const applyFilters = () => { setPage(1); load(1) }

  const resetFilters = () => {
    setFilterAction('')
    setFilterEntityType('')
    setFilterFrom('')
    setFilterTo('')
    setPage(1)
  }

  const exportCsv = async () => {
    setExporting(true)
    try {
      const p = new URLSearchParams()
      if (filterAction) p.set('action', filterAction)
      if (filterEntityType) p.set('entityType', filterEntityType)
      if (filterFrom) p.set('fromDate', filterFrom)
      if (filterTo) p.set('toDate', filterTo)
      const res = await fetch(
        `${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/activity/export?${p}`,
        { headers: { Authorization: `Bearer ${session?.access_token}` } },
      )
      if (!res.ok) throw new Error('Export failed.')
      const blob = await res.blob()
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = `activity-${tenantId}-${new Date().toISOString().slice(0, 10)}.csv`
      a.click()
      URL.revokeObjectURL(url)
    } catch { /* silently fail — user sees no download */ }
    finally { setExporting(false) }
  }

  const totalPages = data ? Math.ceil(data.totalCount / pageSize) : 1

  return (
    <div className="tp-tab-content">
      {/* Filter bar */}
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'flex-end' }}>
        <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
          <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>Action</label>
          <select
            value={filterAction}
            onChange={e => setFilterAction(e.target.value)}
            style={selectStyle}
          >
            {ACTION_TYPES.map(a => <option key={a} value={a}>{a || 'All actions'}</option>)}
          </select>
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
          <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>Entity Type</label>
          <select
            value={filterEntityType}
            onChange={e => setFilterEntityType(e.target.value)}
            style={selectStyle}
          >
            {ENTITY_TYPES.map(e => <option key={e} value={e}>{e || 'All types'}</option>)}
          </select>
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
          <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>From</label>
          <input type="date" value={filterFrom} onChange={e => setFilterFrom(e.target.value)} style={inputStyle} />
        </div>
        <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
          <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>To</label>
          <input type="date" value={filterTo} onChange={e => setFilterTo(e.target.value)} style={inputStyle} />
        </div>
        <button onClick={applyFilters} style={btnPrimaryStyle}>Apply</button>
        <button onClick={resetFilters} style={btnSecondaryStyle}>Reset</button>
        <div style={{ marginLeft: 'auto' }}>
          <button onClick={exportCsv} disabled={exporting} style={btnExportStyle}>
            {exporting ? 'Exporting…' : '↓ Export CSV'}
          </button>
        </div>
      </div>

      {/* Result count */}
      {data && (
        <div style={{ fontSize: 12, color: '#94a3b8' }}>
          {data.totalCount.toLocaleString()} {data.totalCount === 1 ? 'entry' : 'entries'}
          {data.totalCount > pageSize && ` · page ${page} of ${totalPages}`}
        </div>
      )}

      {/* Table */}
      {loading ? (
        <div className="tp-loading" style={{ paddingTop: '1.5rem' }}>
          <div className="admin-spinner" />
          <span>Loading activity…</span>
        </div>
      ) : error ? (
        <div className="tp-error"><p>{error}</p></div>
      ) : !data || data.entries.length === 0 ? (
        <div className="tp-empty tp-empty--centered">
          <svg width="32" height="32" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" style={{ opacity: 0.3 }}>
            <polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>
          </svg>
          <p>No activity found for the selected filters.</p>
        </div>
      ) : (
        <div className="admin-table-wrap">
          <table className="admin-table">
            <thead>
              <tr>
                <th className="admin-table-th" style={{ width: 160 }}>Timestamp (PH)</th>
                <th className="admin-table-th" style={{ width: 80 }}>Action</th>
                <th className="admin-table-th" style={{ width: 120 }}>Entity Type</th>
                <th className="admin-table-th" style={{ width: 120 }}>Entity ID</th>
                <th className="admin-table-th">Performed By</th>
                <th className="admin-table-th" style={{ width: 160 }}>Changes</th>
              </tr>
            </thead>
            <tbody>
              {data.entries.map(e => (
                <tr key={e.id} className="admin-table-row">
                  <td className="admin-table-cell" style={{ fontSize: 12, color: '#64748b', whiteSpace: 'nowrap' }}>
                    {fmtPHTime(e.createdAt)}
                  </td>
                  <td className="admin-table-cell">
                    <span style={{ ...actionBadgeStyle(e.action), padding: '2px 8px', borderRadius: 12, fontSize: 11, fontWeight: 600, whiteSpace: 'nowrap' }}>
                      {actionLabel(e.action)}
                    </span>
                  </td>
                  <td className="admin-table-cell" style={{ fontSize: 12 }}>{e.entityType}</td>
                  <td className="admin-table-cell">
                    <div style={{ display: 'flex', alignItems: 'center', gap: 4, fontFamily: 'monospace', fontSize: 11, color: '#64748b' }}>
                      <span title={e.entityId}>{e.entityId.slice(0, 8)}…</span>
                      <CopyButton text={e.entityId} />
                    </div>
                  </td>
                  <td className="admin-table-cell">
                    {e.performerName ? (
                      <div>
                        <div style={{ fontWeight: 500, fontSize: 13 }}>{e.performerName}</div>
                        <div style={{ fontSize: 11, color: '#94a3b8' }}>{e.performerEmail}</div>
                      </div>
                    ) : e.userId ? (
                      <div style={{ fontFamily: 'monospace', fontSize: 11, color: '#94a3b8' }}>{e.userId.slice(0, 8)}…</div>
                    ) : (
                      <span style={{ color: '#cbd5e1' }}>System</span>
                    )}
                  </td>
                  <td className="admin-table-cell">
                    <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
                      <JsonViewer label="Before" json={e.beforeSnapshot} />
                      <JsonViewer label="After" json={e.afterSnapshot} />
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {/* Pagination */}
      {data && totalPages > 1 && (
        <div style={{ display: 'flex', justifyContent: 'center', gap: 8, paddingTop: 4 }}>
          <button
            disabled={page <= 1}
            onClick={() => setPage(p => p - 1)}
            style={btnSecondaryStyle}
          >
            ← Prev
          </button>
          <span style={{ fontSize: 13, color: '#64748b', lineHeight: '30px' }}>
            {page} / {totalPages}
          </span>
          <button
            disabled={page >= totalPages}
            onClick={() => setPage(p => p + 1)}
            style={btnSecondaryStyle}
          >
            Next →
          </button>
        </div>
      )}
    </div>
  )
}

const selectStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 10px', borderRadius: 6, border: '1px solid #e2e8f0',
  background: '#fff', color: '#1C1C2A', cursor: 'pointer', minWidth: 130,
}
const inputStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 10px', borderRadius: 6, border: '1px solid #e2e8f0',
  background: '#fff', color: '#1C1C2A',
}
const btnPrimaryStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 14px', borderRadius: 6, border: 'none',
  background: '#14408C', color: '#fff', cursor: 'pointer', fontWeight: 600,
  alignSelf: 'flex-end',
}
const btnSecondaryStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 14px', borderRadius: 6, border: '1px solid #e2e8f0',
  background: '#fff', color: '#475569', cursor: 'pointer', alignSelf: 'flex-end',
}
const btnExportStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 14px', borderRadius: 6, border: '1px solid #1A7A48',
  background: '#fff', color: '#1A7A48', cursor: 'pointer', fontWeight: 600, alignSelf: 'flex-end',
}
const btnDangerStyle: React.CSSProperties = {
  fontSize: 13, padding: '6px 14px', borderRadius: 6, border: 'none',
  background: '#b91c1c', color: '#fff', cursor: 'pointer', fontWeight: 600,
  alignSelf: 'flex-end',
}

// ── Chain Integrity Verification Tab ─────────────────────────────────────

type ChainEntity = 'Invoice' | 'JournalEntry'
type ChainRecordStatus = 'ok' | 'broken' | 'downstream_broken'

interface ChainRecordEntry {
  recordId: string
  sequenceNumber: string
  sequencePosition: number
  status: ChainRecordStatus
  storedHash: string | null
}

interface ChainVerificationResult {
  entity: string
  total: number
  verified: number
  broken: number
  firstBrokenAt: number
  brokenReason: string | null
  results: ChainRecordEntry[]
}

const chainStatusIcon = (status: ChainRecordStatus) => {
  switch (status) {
    case 'ok': return '✓'
    case 'broken': return '✗'
    default: return '—'
  }
}

const chainStatusMessage = (r: ChainRecordEntry, firstBrokenAt: number) => {
  switch (r.status) {
    case 'ok': return 'Hash verified'
    case 'broken': return 'Hash mismatch — record may have been modified'
    default: return `Chain broken from #${firstBrokenAt}`
  }
}

const truncateHash = (hash: string | null) =>
  hash ? `${hash.slice(0, 10)}…${hash.slice(-6)}` : '—'

function ChainVerifyTab({ tenantId, session }: { tenantId: string; session: { access_token: string } | null }) {
  const [entity, setEntity] = useState<ChainEntity>('Invoice')
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [result, setResult] = useState<ChainVerificationResult | null>(null)

  const runVerification = async () => {
    setLoading(true)
    setError(null)
    try {
      const res = await fetch(
        `${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}/verify-chain?entity=${entity}`,
        { headers: { Authorization: `Bearer ${session?.access_token}` } },
      )
      if (!res.ok) throw new Error('Failed to run chain verification.')
      setResult(await res.json() as ChainVerificationResult)
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Failed to run chain verification.')
      setResult(null)
    } finally {
      setLoading(false)
    }
  }

  const brokenRecord = result?.results.find(r => r.sequencePosition === result.firstBrokenAt)

  return (
    <div className="tp-tab-content">
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, alignItems: 'flex-end' }}>
        <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
          <label style={{ fontSize: 11, color: '#64748b', fontWeight: 600 }}>Entity</label>
          <select
            value={entity}
            onChange={e => { setEntity(e.target.value as ChainEntity); setResult(null) }}
            style={selectStyle}
          >
            <option value="Invoice">Invoices</option>
            <option value="JournalEntry">Journal Entries</option>
          </select>
        </div>
        <button onClick={runVerification} disabled={loading} style={btnPrimaryStyle}>
          {loading ? 'Verifying…' : 'Run Verification'}
        </button>
      </div>

      {loading && (
        <div className="tp-loading" style={{ paddingTop: '1rem' }}>
          <div className="admin-spinner" />
          <span>Verifying chain…</span>
        </div>
      )}

      {error && <div className="tp-error"><p>{error}</p></div>}

      {!loading && result && (
        <>
          <div className="tp-metrics-grid">
            <MetricCard label="Verified" value={result.verified.toLocaleString()} />
            <MetricCard
              label="Broken"
              value={
                <span style={{ color: result.broken > 0 ? '#b91c1c' : undefined }}>
                  {result.broken.toLocaleString()}
                </span>
              }
            />
            <MetricCard label="Total" value={result.total.toLocaleString()} />
          </div>

          {result.broken > 0 ? (
            <div className="tp-chain-warning-banner">
              ⚠ Chain broken at {brokenRecord?.sequenceNumber ?? `position ${result.firstBrokenAt}`} — tampering detected
              <div style={{ fontWeight: 700, marginTop: 4 }}>
                {result.broken.toLocaleString()} broken record{result.broken === 1 ? '' : 's'} — tampering detected
              </div>
            </div>
          ) : (
            <div className="tp-chain-clean-banner">
              {result.verified.toLocaleString()} records verified — chain intact
            </div>
          )}

          {result.results.length === 0 ? (
            <div className="tp-empty">No records found for this entity.</div>
          ) : (
            <div className="tp-chain-results">
              {result.results.map(r => (
                <div
                  key={r.recordId}
                  className={`tp-chain-row${r.status !== 'ok' ? ' tp-chain-row--broken' : ''}`}
                >
                  <span className="tp-chain-row-icon">{chainStatusIcon(r.status)}</span>
                  <span className="tp-mono tp-chain-row-id" title={r.recordId}>{r.sequenceNumber}</span>
                  <span className="tp-chain-row-msg">{chainStatusMessage(r, result.firstBrokenAt)}</span>
                  <span className="tp-mono tp-chain-row-hash">{truncateHash(r.storedHash)}</span>
                </div>
              ))}
            </div>
          )}
        </>
      )}
    </div>
  )
}

// ── Page ───────────────────────────────────────────────────────────────────

type Tab = 'overview' | 'subscription' | 'users' | 'activity' | 'chain-verify'

export function TenantProfilePage() {
  const { tenantId } = useParams<{ tenantId: string }>()
  const { session } = useAdminAuth()
  const navigate = useNavigate()
  const [data, setData] = useState<ProfileData | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const [tab, setTab] = useState<Tab>('overview')
  const [modal, setModal] = useState<'override' | 'suspend' | 'reinstate' | null>(null)

  const loadProfile = () => {
    if (!tenantId) return
    setLoading(true)
    setError(null)

    fetch(`${import.meta.env.VITE_API_URL}/api/admin/tenants/${tenantId}`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(async res => {
        if (res.status === 404) throw new Error('Tenant not found.')
        if (!res.ok) throw new Error('Failed to load tenant profile.')
        return res.json() as Promise<ProfileData>
      })
      .then(setData)
      .catch(e => setError(e.message))
      .finally(() => setLoading(false))
  }

  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(loadProfile, [tenantId, session])

  if (loading) {
    return (
      <div className="tp-loading">
        <div className="admin-spinner" />
        <span>Loading tenant profile…</span>
      </div>
    )
  }

  if (error || !data) {
    return (
      <div className="tp-error">
        <p>{error ?? 'Something went wrong.'}</p>
        <button className="tp-back-btn" onClick={() => navigate('/admin/tenants')}>← Back to Tenants</button>
      </div>
    )
  }

  const { profile } = data
  const tabs: { id: Tab; label: string }[] = [
    { id: 'overview', label: 'Overview' },
    { id: 'subscription', label: 'Subscription' },
    { id: 'users', label: `Users (${profile.userCount})` },
    { id: 'activity', label: 'Activity' },
    { id: 'chain-verify', label: 'Chain Integrity' },
  ]

  return (
    <div className="tp-page">
      {/* Back */}
      <button className="tp-back-btn" onClick={() => navigate('/admin/tenants')}>
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
          <polyline points="15 18 9 12 15 6"/>
        </svg>
        Back to Tenants
      </button>

      {/* Suspension banner */}
      {!profile.isActive && (
        <SuspensionBanner reason={profile.suspensionReason} since={profile.suspendedAt} />
      )}

      {/* Header */}
      <div className="tp-header">
        <div className="tp-header-main">
          <h1 className="tp-business-name">{profile.businessName}</h1>
          <div className="tp-header-meta">
            <span className="tp-id-badge" title={profile.tenantId}>
              ID: {profile.tenantId.slice(0, 8)}…
            </span>
            <span className={`admin-status-badge admin-status-badge--${profile.isActive ? 'active' : 'suspended'}`}>
              {profile.isActive ? 'Active' : 'Suspended'}
            </span>
            {profile.planTier && (
              <span className="tp-plan-badge">{planLabel(profile.planTier)}</span>
            )}
          </div>
        </div>
        <div className="tp-header-actions" style={{ display: 'flex', gap: 8 }}>
          <button style={btnSecondaryStyle} onClick={() => setModal('override')}>Override Plan</button>
          {profile.isActive ? (
            <button style={btnDangerStyle} onClick={() => setModal('suspend')}>Suspend Account</button>
          ) : (
            <button style={btnPrimaryStyle} onClick={() => setModal('reinstate')}>Reinstate Account</button>
          )}
        </div>
        <div className="tp-header-date">
          Member since {fmtDate(profile.createdAt)}
        </div>
      </div>

      {modal === 'override' && (
        <OverridePlanModal
          tenantId={profile.tenantId}
          session={session}
          onClose={() => setModal(null)}
          onSuccess={loadProfile}
        />
      )}
      {(modal === 'suspend' || modal === 'reinstate') && (
        <SuspendReinstateModal
          tenantId={profile.tenantId}
          session={session}
          mode={modal}
          onClose={() => setModal(null)}
          onSuccess={loadProfile}
        />
      )}

      {/* Tabs */}
      <div className="tp-tabs">
        {tabs.map(t => (
          <button
            key={t.id}
            className={`tp-tab${tab === t.id ? ' tp-tab--active' : ''}`}
            onClick={() => setTab(t.id)}
          >
            {t.label}
          </button>
        ))}
      </div>

      {/* Tab content */}
      {tab === 'overview' && <OverviewTab data={data} tenantId={profile.tenantId} session={session} />}
      {tab === 'subscription' && <SubscriptionTab data={data} />}
      {tab === 'users' && <UsersTab tenantId={profile.tenantId} session={session} />}
      {tab === 'activity' && <ActivityTab tenantId={profile.tenantId} session={session} />}
      {tab === 'chain-verify' && <ChainVerifyTab tenantId={profile.tenantId} session={session} />}
    </div>
  )
}
