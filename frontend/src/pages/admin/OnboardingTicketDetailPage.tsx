import { useEffect, useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'

const PLANS = ['starter', 'pro', 'business', 'enterprise']
const PLAN_LABELS: Record<string, string> = {
  starter: 'Starter (Free)', pro: 'Pro', business: 'Business', enterprise: 'Enterprise',
}

interface TicketDetail {
  ticketId: string
  tenantId: string
  businessName: string
  fullName: string
  phone: string | null
  ownerEmail: string
  assignedToEmail: string
  message: string | null
  requestedEmail: string | null
  status: string
  planTier: string
  createdAt: string
  resolvedAt: string | null
}

export function OnboardingTicketDetailPage() {
  const { ticketId } = useParams<{ ticketId: string }>()
  const { session }  = useAdminAuth()
  const navigate     = useNavigate()

  const [ticket,      setTicket]      = useState<TicketDetail | null>(null)
  const [loading,     setLoading]     = useState(true)
  const [submitting,  setSubmitting]  = useState(false)
  const [error,       setError]       = useState<string | null>(null)
  const [done,        setDone]        = useState(false)

  // Editable fields
  const [firstName,    setFirstName]    = useState('')
  const [lastName,     setLastName]     = useState('')
  const [phone,        setPhone]        = useState('')
  const [businessName, setBusinessName] = useState('')
  const [planTier,     setPlanTier]     = useState('free')

  useEffect(() => {
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/onboarding-tickets/${ticketId}`, {
      headers: { Authorization: `Bearer ${session?.access_token}` },
    })
      .then(r => r.ok ? r.json() : null)
      .then(d => {
        if (!d) return
        setTicket(d)
        const parts = (d.fullName ?? '').split(' ')
        setFirstName(parts[0] ?? '')
        setLastName(parts.slice(1).join(' ') ?? '')
        setPhone(d.phone ?? '')
        setBusinessName(d.businessName)
        setPlanTier(d.planTier ?? 'free')
      })
      .finally(() => setLoading(false))
  }, [ticketId, session])

  const handleResolve = async (e: React.FormEvent) => {
    e.preventDefault()
    setError(null)
    setSubmitting(true)
    try {
      const res = await fetch(
        `${import.meta.env.VITE_API_URL}/api/admin/onboarding-tickets/${ticketId}/resolve`,
        {
          method: 'POST',
          headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${session?.access_token}` },
          body: JSON.stringify({
            firstName:    firstName.trim(),
            lastName:     lastName.trim(),
            phone:        phone.trim() || null,
            businessName: businessName.trim(),
            planTier,
          }),
        }
      )
      if (!res.ok) {
        const d = await res.json().catch(() => ({}))
        setError(d.error ?? 'Failed to resolve ticket. Please try again.')
        return
      }
      setDone(true)
    } catch {
      setError('Network error. Please try again.')
    } finally {
      setSubmitting(false)
    }
  }

  const fmt = (iso: string) =>
    new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })

  if (loading) return (
    <div style={{ padding: 40, textAlign: 'center', color: '#94a3b8' }}>Loading ticket…</div>
  )

  if (!ticket) return (
    <div style={{ padding: 40, textAlign: 'center', color: '#94a3b8' }}>Ticket not found.</div>
  )

  return (
    <div style={{ maxWidth: 680 }}>
      <button className="admin-back-btn" onClick={() => navigate('/admin/onboarding-tickets')}>
        <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
          <polyline points="15 18 9 12 15 6"/>
        </svg>
        Back to tickets
      </button>

      <div style={{ display: 'flex', alignItems: 'center', gap: 12, marginBottom: 6, marginTop: 16 }}>
        <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand']">{ticket.businessName}</h1>
        <span className={`admin-status-badge admin-status-badge--${ticket.status === 'open' ? 'active' : 'resolved'}`}>
          {ticket.status === 'open' ? 'Open' : 'Resolved'}
        </span>
      </div>
      <p className="text-sm text-slate-500" style={{ marginBottom: 24 }}>
        Reported {fmt(ticket.createdAt)} · Assigned to {ticket.assignedToEmail}
      </p>

      {/* Tenant's note */}
      {ticket.message && (
        <div className="admin-ticket-note">
          <p className="admin-ticket-note-label">Tenant's note</p>
          <p className="admin-ticket-note-body">{ticket.message}</p>
        </div>
      )}

      {done ? (
        <div className="admin-ticket-resolved">
          <div className="admin-modal-success-icon" style={{ width: 44, height: 44 }}>
            <svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
              <polyline points="20 6 9 17 4 12"/>
            </svg>
          </div>
          <div>
            <p style={{ fontWeight: 700, color: '#1C2A4A', margin: '0 0 4px' }}>Ticket resolved</p>
            <p style={{ fontSize: 13, color: '#64748b', margin: 0 }}>
              The tenant's account has been updated and a new welcome email has been sent.
            </p>
          </div>
        </div>
      ) : (
        <form onSubmit={handleResolve} noValidate>
          <div className="admin-section-header" style={{ marginBottom: 16 }}>
            <span className="admin-section-title">Update Account Details</span>
          </div>
          <p style={{ fontSize: 13, color: '#64748b', marginBottom: 20, lineHeight: 1.5 }}>
            Correct any details below, then click <strong>Resolve &amp; Resend Email</strong>. The tenant will receive a new welcome email with updated information and fresh action links.
          </p>

          <div className="admin-modal-row">
            <div className="admin-modal-field">
              <label className="admin-modal-label" htmlFor="td-first">First name</label>
              <input id="td-first" className="admin-modal-input" value={firstName} onChange={e => setFirstName(e.target.value)} required />
            </div>
            <div className="admin-modal-field">
              <label className="admin-modal-label" htmlFor="td-last">Last name</label>
              <input id="td-last" className="admin-modal-input" value={lastName} onChange={e => setLastName(e.target.value)} required />
            </div>
          </div>

          {ticket.requestedEmail && (
            <div style={{ background: '#EFF6FF', border: '1px solid #BFDBFE', borderRadius: 8, padding: '12px 16px', marginBottom: 4 }}>
              <div style={{ fontSize: 11, fontWeight: 700, color: '#1D4ED8', textTransform: 'uppercase', letterSpacing: '0.06em', marginBottom: 4 }}>
                Requested Email Change
              </div>
              <div style={{ fontSize: 14, fontWeight: 600, color: '#1E40AF' }}>{ticket.requestedEmail}</div>
              <div style={{ fontSize: 12, color: '#3B82F6', marginTop: 2 }}>
                Tenant wants to use this instead of <span style={{ textDecoration: 'line-through' }}>{ticket.ownerEmail}</span>. Update in Supabase Auth, then resolve.
              </div>
            </div>
          )}

          <div className="admin-modal-field">
            <label className="admin-modal-label">Current email address</label>
            <input className="admin-modal-input" value={ticket.ownerEmail} disabled style={{ background: '#f8fafc', color: '#94a3b8' }} />
            <span style={{ fontSize: 11, color: '#94a3b8', marginTop: 2 }}>Update the email in Supabase Auth if a change was requested above.</span>
          </div>

          <div className="admin-modal-field">
            <label className="admin-modal-label" htmlFor="td-phone">Contact number</label>
            <input id="td-phone" className="admin-modal-input" type="tel" value={phone} onChange={e => setPhone(e.target.value)} placeholder="e.g. +63 917 123 4567" />
          </div>

          <div className="admin-modal-field">
            <label className="admin-modal-label" htmlFor="td-biz">Business name</label>
            <input id="td-biz" className="admin-modal-input" value={businessName} onChange={e => setBusinessName(e.target.value)} required />
          </div>

          <div className="admin-modal-field">
            <label className="admin-modal-label" htmlFor="td-plan">Plan</label>
            <select id="td-plan" className="admin-modal-input admin-modal-select" value={planTier} onChange={e => setPlanTier(e.target.value)}>
              {PLANS.map(p => <option key={p} value={p}>{PLAN_LABELS[p]}</option>)}
            </select>
          </div>

          {error && <p className="admin-modal-error" role="alert">{error}</p>}

          <div className="admin-modal-actions" style={{ marginTop: 24 }}>
            <button type="button" className="admin-modal-btn admin-modal-btn--ghost" onClick={() => navigate('/admin/onboarding-tickets')} disabled={submitting}>
              Cancel
            </button>
            <button
              type="submit"
              className="admin-modal-btn admin-modal-btn--primary"
              disabled={submitting || !firstName.trim() || !lastName.trim() || !businessName.trim()}
            >
              {submitting ? 'Resolving…' : 'Resolve & Resend Email'}
            </button>
          </div>
        </form>
      )}
    </div>
  )
}
