import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { supabase } from '../lib/supabase'

const apiUrl = import.meta.env.VITE_API_URL as string

const BUSINESS_TYPES = [
  'Sole Proprietor',
  'One Person Corporation (OPC)',
  'Partnership',
  'Corporation',
  'Cooperative',
  'Freelancer / Self-Employed',
  'Non-Profit / NGO',
]

const CURRENCIES = [
  { code: 'PHP', label: '₱ Philippine Peso' },
  { code: 'USD', label: '$ US Dollar' },
  { code: 'SGD', label: 'S$ Singapore Dollar' },
  { code: 'AUD', label: 'A$ Australian Dollar' },
  { code: 'EUR', label: '€ Euro' },
  { code: 'GBP', label: '£ British Pound' },
]

const TIMEZONES = [
  { value: 'Asia/Manila',    label: 'Manila (PHT, UTC+8)' },
  { value: 'Asia/Singapore', label: 'Singapore (SGT, UTC+8)' },
  { value: 'Asia/Hong_Kong', label: 'Hong Kong (HKT, UTC+8)' },
  { value: 'Asia/Tokyo',     label: 'Tokyo (JST, UTC+9)' },
  { value: 'Asia/Dubai',     label: 'Dubai (GST, UTC+4)' },
  { value: 'Europe/London',  label: 'London (GMT/BST)' },
  { value: 'America/New_York',    label: 'New York (ET)' },
  { value: 'America/Los_Angeles', label: 'Los Angeles (PT)' },
  { value: 'Australia/Sydney',    label: 'Sydney (AEST, UTC+10/11)' },
]

const ROLES = ['Owner', 'Accountant', 'Staff', 'Viewer']

interface InviteRow { email: string; role: string }

interface WizardData {
  businessName: string
  businessType: string
  currency: string
  timezone: string
  invites: InviteRow[]
}

type Step = 1 | 2 | 3 | 4

export function OnboardingPage() {
  const navigate = useNavigate()
  const [step, setStep]     = useState<Step>(1)
  const [saving, setSaving] = useState(false)
  const [error, setError]   = useState<string | null>(null)
  const [token, setToken]   = useState<string | null>(null)

  const [data, setData] = useState<WizardData>({
    businessName: '',
    businessType: '',
    currency:     'PHP',
    timezone:     'Asia/Manila',
    invites:      [{ email: '', role: 'Staff' }],
  })

  useEffect(() => {
    supabase.auth.getSession().then(({ data: s }) => {
      if (!s.session) { navigate('/login', { replace: true }); return }
      setToken(s.session.access_token)
      const name =
        s.session.user.user_metadata?.full_name ??
        s.session.user.user_metadata?.name ??
        ''
      setData(d => ({ ...d, businessName: name }))
    })
  }, [navigate])

  const patch = <K extends keyof WizardData>(key: K, value: WizardData[K]) =>
    setData(d => ({ ...d, [key]: value }))

  const patchInvite = (i: number, field: keyof InviteRow, value: string) =>
    setData(d => {
      const invites = [...d.invites]
      invites[i] = { ...invites[i], [field]: value }
      return { ...d, invites }
    })

  const addInvite = () =>
    setData(d => ({ ...d, invites: [...d.invites, { email: '', role: 'Staff' }] }))

  const removeInvite = (i: number) =>
    setData(d => ({ ...d, invites: d.invites.filter((_, idx) => idx !== i) }))

  const goNext = () => setStep(s => (s + 1) as Step)

  const save = async () => {
    if (!token) return
    setSaving(true)
    setError(null)

    try {
      const headers = {
        'Authorization': `Bearer ${token}`,
        'Content-Type': 'application/json',
      }

      const patchRes = await fetch(`${apiUrl}/api/onboarding/tenant`, {
        method: 'PATCH',
        headers,
        body: JSON.stringify({
          businessName: data.businessName,
          businessType: data.businessType || null,
          currency:     data.currency,
          timezone:     data.timezone,
        }),
      })
      if (!patchRes.ok) throw new Error(`Failed to save business info (${patchRes.status})`)

      const validInvites = data.invites.filter(i => i.email.trim())
      if (validInvites.length > 0) {
        const inviteRes = await fetch(`${apiUrl}/api/onboarding/invites`, {
          method: 'POST',
          headers,
          body: JSON.stringify({ invites: validInvites }),
        })
        if (!inviteRes.ok) throw new Error(`Failed to save invites (${inviteRes.status})`)
      }

      goNext() // → step 4
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Something went wrong. Please try again.')
    } finally {
      setSaving(false)
    }
  }

  const step1Valid = data.businessName.trim().length > 0
  const step2Valid = data.currency && data.timezone

  return (
    <div style={{ minHeight: '100vh', width: '100%', background: '#F7F4F2', display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', padding: '24px 16px' }}>
      {/* Progress bar */}
      <div style={{ width: '100%', maxWidth: 480, marginBottom: 28 }}>
        <StepIndicator current={step} />
      </div>

      <div className="auth-card" style={{ maxWidth: 480 }}>
        {step === 1 && (
          <Step1
            name={data.businessName}
            type={data.businessType}
            onName={v => patch('businessName', v)}
            onType={v => patch('businessType', v)}
            onNext={goNext}
            disabled={!step1Valid}
          />
        )}
        {step === 2 && (
          <Step2
            currency={data.currency}
            timezone={data.timezone}
            onCurrency={v => patch('currency', v)}
            onTimezone={v => patch('timezone', v)}
            onBack={() => setStep(1)}
            onNext={goNext}
            disabled={!step2Valid}
          />
        )}
        {step === 3 && (
          <Step3
            invites={data.invites}
            onPatch={patchInvite}
            onAdd={addInvite}
            onRemove={removeInvite}
            onBack={() => setStep(2)}
            onSave={save}
            saving={saving}
            error={error}
          />
        )}
        {step === 4 && (
          <Step4
            data={data}
            onDashboard={() => navigate('/dashboard', { replace: true })}
          />
        )}
      </div>
    </div>
  )
}

// ── Step indicator ───────────────────────────────────────────────────────────

function StepIndicator({ current }: { current: Step }) {
  const labels = ['Business info', 'Currency', 'Team', 'All set']
  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 0 }}>
      {labels.map((label, i) => {
        const n = (i + 1) as Step
        const done    = current > n
        const active  = current === n
        const color   = done || active ? '#14408C' : '#C8C2BE'
        const textCol = active ? '#14408C' : done ? '#8A8480' : '#C8C2BE'
        return (
          <div key={n} style={{ display: 'flex', alignItems: 'center', flex: n < 4 ? 1 : 'none' }}>
            <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 4 }}>
              <div style={{
                width: 28, height: 28, borderRadius: '50%',
                background: done ? '#14408C' : active ? '#EAF0FB' : '#F0ECE9',
                border: `2px solid ${color}`,
                display: 'flex', alignItems: 'center', justifyContent: 'center',
                fontSize: 11, fontWeight: 700, color: done ? '#fff' : color,
                flexShrink: 0,
              }}>
                {done ? '✓' : n}
              </div>
              <span style={{ fontSize: 10, fontWeight: active ? 600 : 400, color: textCol, whiteSpace: 'nowrap' }}>
                {label}
              </span>
            </div>
            {n < 4 && (
              <div style={{ flex: 1, height: 2, background: done ? '#14408C' : '#E0DAD8', margin: '0 6px', marginBottom: 16 }} />
            )}
          </div>
        )
      })}
    </div>
  )
}

// ── Step 1: Business info ────────────────────────────────────────────────────

function Step1({ name, type, onName, onType, onNext, disabled }: {
  name: string; type: string
  onName: (v: string) => void; onType: (v: string) => void
  onNext: () => void; disabled: boolean
}) {
  return (
    <>
      <div className="auth-card-title">Tell us about your business</div>
      <div className="auth-card-sub">This helps us personalise Coeurva for you.</div>

      <div className="form-group">
        <label className="form-label" htmlFor="biz-name">Business name</label>
        <input
          id="biz-name"
          className="form-input"
          value={name}
          onChange={e => onName(e.target.value)}
          placeholder="e.g. Sunrise Trading Co."
          autoFocus
        />
      </div>

      <div className="form-group">
        <label className="form-label" htmlFor="biz-type">Business type</label>
        <select
          id="biz-type"
          className="form-input"
          value={type}
          onChange={e => onType(e.target.value)}
          style={{ cursor: 'pointer' }}
        >
          <option value="">Select a type…</option>
          {BUSINESS_TYPES.map(t => <option key={t} value={t}>{t}</option>)}
        </select>
      </div>

      <button className="auth-submit" onClick={onNext} disabled={disabled} style={{ marginTop: 8 }}>
        Continue
      </button>
    </>
  )
}

// ── Step 2: Currency & timezone ──────────────────────────────────────────────

function Step2({ currency, timezone, onCurrency, onTimezone, onBack, onNext, disabled }: {
  currency: string; timezone: string
  onCurrency: (v: string) => void; onTimezone: (v: string) => void
  onBack: () => void; onNext: () => void; disabled: boolean
}) {
  return (
    <>
      <div className="auth-card-title">Currency & timezone</div>
      <div className="auth-card-sub">Used for reports, invoices, and scheduling.</div>

      <div className="form-group">
        <label className="form-label">Default currency</label>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 8 }}>
          {CURRENCIES.map(c => (
            <button
              key={c.code}
              onClick={() => onCurrency(c.code)}
              style={{
                padding: '10px 12px',
                borderRadius: 8,
                border: `1.5px solid ${currency === c.code ? '#14408C' : '#E0DAD8'}`,
                background: currency === c.code ? '#EAF0FB' : '#fff',
                color: currency === c.code ? '#14408C' : '#1C1C2A',
                fontSize: 12, fontWeight: currency === c.code ? 600 : 400,
                cursor: 'pointer', textAlign: 'left',
              }}
            >
              {c.label}
            </button>
          ))}
        </div>
      </div>

      <div className="form-group">
        <label className="form-label" htmlFor="tz">Timezone</label>
        <select
          id="tz"
          className="form-input"
          value={timezone}
          onChange={e => onTimezone(e.target.value)}
          style={{ cursor: 'pointer' }}
        >
          {TIMEZONES.map(tz => <option key={tz.value} value={tz.value}>{tz.label}</option>)}
        </select>
      </div>

      <div style={{ display: 'flex', gap: 10, marginTop: 8 }}>
        <button onClick={onBack} style={backBtnStyle}>Back</button>
        <button className="auth-submit" onClick={onNext} disabled={disabled} style={{ flex: 1 }}>
          Continue
        </button>
      </div>
    </>
  )
}

// ── Step 3: Team invites ─────────────────────────────────────────────────────

function Step3({ invites, onPatch, onAdd, onRemove, onBack, onSave, saving, error }: {
  invites: InviteRow[]
  onPatch: (i: number, field: keyof InviteRow, value: string) => void
  onAdd: () => void
  onRemove: (i: number) => void
  onBack: () => void
  onSave: () => void
  saving: boolean
  error: string | null
}) {
  return (
    <>
      <div className="auth-card-title">Invite your team</div>
      <div className="auth-card-sub">Add teammates now or skip — you can always do this later from the Team page.</div>

      {invites.map((inv, i) => (
        <div key={i} style={{ display: 'flex', gap: 8, marginBottom: 10, alignItems: 'flex-end' }}>
          <div className="form-group" style={{ flex: 1, marginBottom: 0 }}>
            {i === 0 && <label className="form-label">Email</label>}
            <input
              className="form-input"
              type="email"
              value={inv.email}
              onChange={e => onPatch(i, 'email', e.target.value)}
              placeholder="colleague@company.com"
            />
          </div>
          <div className="form-group" style={{ width: 120, marginBottom: 0 }}>
            {i === 0 && <label className="form-label">Role</label>}
            <select
              className="form-input"
              value={inv.role}
              onChange={e => onPatch(i, 'role', e.target.value)}
              style={{ cursor: 'pointer' }}
            >
              {ROLES.map(r => <option key={r} value={r}>{r}</option>)}
            </select>
          </div>
          {invites.length > 1 && (
            <button
              onClick={() => onRemove(i)}
              style={{ ...backBtnStyle, width: 36, padding: 0, marginBottom: 0, flexShrink: 0, alignSelf: i === 0 ? 'flex-end' : undefined }}
              title="Remove"
            >
              ×
            </button>
          )}
        </div>
      ))}

      <button
        onClick={onAdd}
        style={{ fontSize: 12, color: '#14408C', background: 'none', border: 'none', cursor: 'pointer', padding: '4px 0', fontWeight: 600, marginBottom: 16 }}
      >
        + Add another
      </button>

      {error && <p style={{ color: '#d93025', fontSize: 12, marginBottom: 12 }}>{error}</p>}

      <div style={{ display: 'flex', gap: 10 }}>
        <button onClick={onBack} style={backBtnStyle} disabled={saving}>Back</button>
        <button className="auth-submit" onClick={onSave} disabled={saving} style={{ flex: 1 }}>
          {saving ? 'Saving…' : 'Finish setup'}
        </button>
      </div>

      <div style={{ textAlign: 'center', marginTop: 14 }}>
        <button
          onClick={onSave}
          disabled={saving}
          style={{ fontSize: 12, color: '#8A8480', background: 'none', border: 'none', cursor: 'pointer', textDecoration: 'underline' }}
        >
          Skip for now
        </button>
      </div>
    </>
  )
}

// ── Step 4: All set ──────────────────────────────────────────────────────────

function Step4({ data, onDashboard }: { data: WizardData; onDashboard: () => void }) {
  const validInvites = data.invites.filter(i => i.email.trim())
  return (
    <div style={{ textAlign: 'center' }}>
      <div style={{ fontSize: 48, marginBottom: 12 }}>🎉</div>
      <div className="auth-card-title" style={{ textAlign: 'center' }}>You're all set!</div>
      <div className="auth-card-sub" style={{ textAlign: 'center', marginBottom: 24 }}>
        Here's what we've set up for you.
      </div>

      <div style={{ background: '#F7F4F2', borderRadius: 10, padding: '16px 20px', textAlign: 'left', marginBottom: 24 }}>
        <SummaryRow label="Business" value={data.businessName} />
        {data.businessType && <SummaryRow label="Type" value={data.businessType} />}
        <SummaryRow label="Currency" value={CURRENCIES.find(c => c.code === data.currency)?.label ?? data.currency} />
        <SummaryRow label="Timezone" value={TIMEZONES.find(t => t.value === data.timezone)?.label ?? data.timezone} />
        {validInvites.length > 0 && (
          <SummaryRow
            label="Invites"
            value={`${validInvites.length} teammate${validInvites.length > 1 ? 's' : ''} added`}
          />
        )}
      </div>

      <button className="auth-submit" onClick={onDashboard}>
        Go to dashboard →
      </button>
    </div>
  )
}

function SummaryRow({ label, value }: { label: string; value: string }) {
  return (
    <div style={{ display: 'flex', justifyContent: 'space-between', fontSize: 13, padding: '5px 0', borderBottom: '0.5px solid #E0DAD8' }}>
      <span style={{ color: '#8A8480', fontWeight: 500 }}>{label}</span>
      <span style={{ color: '#1C1C2A', fontWeight: 600 }}>{value}</span>
    </div>
  )
}

// ── Shared styles ────────────────────────────────────────────────────────────

const backBtnStyle: React.CSSProperties = {
  padding: '11px 20px',
  borderRadius: 8,
  border: '1px solid #E0DAD8',
  background: '#fff',
  color: '#1C1C2A',
  fontSize: 13,
  fontWeight: 500,
  cursor: 'pointer',
}
