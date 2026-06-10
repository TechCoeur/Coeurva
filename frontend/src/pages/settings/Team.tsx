import { useEffect, useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { supabase } from '../../lib/supabase'
import { useToast } from '../../contexts/ToastContext'
import { useTenant } from '../../hooks/useTenant'
import { AppShell } from '../../components/layout/AppShell'

const ROLES = ['accountant', 'staff', 'viewer'] as const

const inviteSchema = z.object({
  email: z.string().email('Invalid email address'),
  role: z.enum(ROLES),
})
type InviteForm = z.infer<typeof inviteSchema>

interface Invitation {
  id: string
  email: string
  role: string
  status: string
  expiresAt: string
  createdAt: string
}

function RoleBadge({ role }: { role: string }) {
  const cls: Record<string, string> = {
    owner: 'role-owner',
    accountant: 'role-accountant',
    staff: 'role-staff',
    viewer: 'role-viewer',
  }
  return <span className={cls[role] ?? 'role-viewer'}>{role.charAt(0).toUpperCase() + role.slice(1)}</span>
}

export function TeamSettingsPage() {
  const toast = useToast()
  const { tenant } = useTenant()
  const [invitations, setInvitations] = useState<Invitation[]>([])
  const [loadingInvites, setLoadingInvites] = useState(false)
  const [showModal, setShowModal] = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [cancellingId, setCancellingId] = useState<string | null>(null)

  const { register, handleSubmit, reset, formState: { errors } } = useForm<InviteForm>({
    resolver: zodResolver(inviteSchema),
    defaultValues: { role: 'staff' },
  })

  async function getHeaders() {
    const { data: { session } } = await supabase.auth.getSession()
    if (!session || !tenant?.slug) return null
    return {
      'Content-Type': 'application/json',
      Authorization: `Bearer ${session.access_token}`,
      'X-Tenant-Slug': tenant.slug,
    }
  }

  async function loadInvitations() {
    setLoadingInvites(true)
    try {
      const headers = await getHeaders()
      if (!headers) return
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/team/invitations`, { headers })
      if (!res.ok) return
      const data: Invitation[] = await res.json()
      setInvitations(data)
    } finally {
      setLoadingInvites(false)
    }
  }

  useEffect(() => {
    loadInvitations()
  }, [tenant?.slug])

  const onInvite = async (values: InviteForm) => {
    const headers = await getHeaders()
    if (!headers) return
    setSubmitting(true)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/team/invitations`, {
        method: 'POST',
        headers,
        body: JSON.stringify({ email: values.email, role: values.role }),
      })
      if (!res.ok) {
        const err = await res.json().catch(() => ({}))
        toast.error(err.error ?? 'Failed to send invitation.')
        return
      }
      toast.success(`Invitation sent to ${values.email}`)
      reset({ role: 'staff' })
      setShowModal(false)
      await loadInvitations()
    } finally {
      setSubmitting(false)
    }
  }

  const cancelInvitation = async (id: string) => {
    const headers = await getHeaders()
    if (!headers) return
    setCancellingId(id)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/team/invitations/${id}`, {
        method: 'DELETE',
        headers,
      })
      if (!res.ok) {
        toast.error('Failed to cancel invitation.')
        return
      }
      toast.success('Invitation cancelled.')
      setInvitations(prev => prev.filter(i => i.id !== id))
    } finally {
      setCancellingId(null)
    }
  }

  return (
    <AppShell title="Team & Roles" subtitle="Manage access and permissions">

      <div className="page-header">
        <div>
          <div className="page-title">Team & Roles</div>
          <div className="page-subtitle">Invite members and manage permissions</div>
        </div>
        <button className="btn btn-primary btn-sm" onClick={() => setShowModal(true)}>
          <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round">
            <line x1="12" y1="5" x2="12" y2="19" /><line x1="5" y1="12" x2="19" y2="12" />
          </svg>
          Invite member
        </button>
      </div>

      <div className="grid-2" style={{ marginBottom: 12 }}>
        <div>
          <div className="card" style={{ marginBottom: 12 }}>
            <div className="card-title" style={{ marginBottom: 12 }}>Role permissions</div>
            <div style={{ fontSize: 12 }}>
              {[
                { role: 'Owner', color: 'var(--dark)', desc: 'Full access — all features, billing, team management' },
                { role: 'Accountant', color: 'var(--info-fg)', desc: 'Read & write accounting, reports, invoices' },
                { role: 'Staff', color: 'var(--success-fg)', desc: 'Create invoices, record payments, view dashboard' },
                { role: 'Viewer', color: 'var(--premium-fg)', desc: 'Read-only access to reports and dashboard' },
              ].map(r => (
                <div key={r.role} style={{ display: 'flex', alignItems: 'flex-start', gap: 10, marginBottom: 12 }}>
                  <span style={{ fontWeight: 600, color: r.color, minWidth: 80, fontSize: 11 }}>{r.role}</span>
                  <span style={{ color: 'var(--muted)', lineHeight: 1.5 }}>{r.desc}</span>
                </div>
              ))}
            </div>
          </div>
        </div>

        <div className="card">
          <div className="card-title" style={{ marginBottom: 14 }}>
            Pending invitations
            {loadingInvites && <span style={{ fontSize: 11, color: 'var(--muted)', marginLeft: 8 }}>Loading…</span>}
          </div>

          {invitations.length === 0 && !loadingInvites && (
            <div style={{ fontSize: 12, color: 'var(--muted)' }}>No pending invitations.</div>
          )}

          <div style={{ display: 'flex', flexDirection: 'column', gap: 10 }}>
            {invitations.map(inv => (
              <div key={inv.id} style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <div>
                  <div style={{ fontWeight: 600, color: 'var(--dark)', fontSize: 13 }}>{inv.email}</div>
                  <div style={{ display: 'flex', gap: 8, alignItems: 'center', marginTop: 3 }}>
                    <RoleBadge role={inv.role} />
                    <span style={{ fontSize: 10, color: 'var(--muted)' }}>
                      Expires {new Date(inv.expiresAt).toLocaleDateString('en-PH', { month: 'short', day: 'numeric' })}
                    </span>
                  </div>
                </div>
                <button
                  className="btn btn-ghost btn-sm"
                  disabled={cancellingId === inv.id}
                  onClick={() => cancelInvitation(inv.id)}
                >
                  {cancellingId === inv.id ? '…' : 'Cancel'}
                </button>
              </div>
            ))}
          </div>
        </div>
      </div>

      {showModal && (
        <div className="modal-overlay" onClick={() => setShowModal(false)}>
          <div className="modal" onClick={e => e.stopPropagation()} style={{ maxWidth: 400 }}>
            <div className="modal-header">
              <div className="modal-title">Invite a team member</div>
              <button className="modal-close" onClick={() => setShowModal(false)}>×</button>
            </div>
            <form onSubmit={handleSubmit(onInvite)} style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
              <div className="form-group">
                <label className="form-label">Email address</label>
                <input
                  {...register('email')}
                  type="email"
                  className={`form-input${errors.email ? ' is-invalid' : ''}`}
                  placeholder="colleague@example.com"
                  autoFocus
                />
                {errors.email && <div className="form-error">{errors.email.message}</div>}
              </div>

              <div className="form-group">
                <label className="form-label">Role</label>
                <select {...register('role')} className="form-input">
                  <option value="accountant">Accountant</option>
                  <option value="staff">Staff</option>
                  <option value="viewer">Viewer</option>
                </select>
              </div>

              <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
                <button
                  type="button"
                  className="btn btn-ghost btn-sm"
                  onClick={() => setShowModal(false)}
                >
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary btn-sm" disabled={submitting}>
                  {submitting ? 'Sending…' : 'Send invitation'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}

    </AppShell>
  )
}
