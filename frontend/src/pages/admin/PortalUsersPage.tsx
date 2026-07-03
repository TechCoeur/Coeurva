import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../../contexts/AdminAuthContext'
import { useToast } from '../../contexts/ToastContext'
import { InvitePortalUserModal } from '../../components/admin/InvitePortalUserModal'
import { SuspendPortalUserModal } from '../../components/admin/SuspendPortalUserModal'
import { ReinstatePortalUserModal } from '../../components/admin/ReinstatePortalUserModal'

interface PortalUser {
  id: string
  fullName: string
  email: string
  portalRole: 'admin' | 'support_agent'
  isActive: boolean
  lastLoginAt: string | null
  createdAt: string
  createdByName: string | null
  suspensionReason: string | null
  suspendedAt: string | null
}

function SkeletonRow() {
  return (
    <tr className="admin-table-row">
      {[160, 180, 100, 90, 110, 110, 90].map((w, i) => (
        <td key={i} className="admin-table-cell"><div className="admin-skeleton" style={{ width: w }} /></td>
      ))}
    </tr>
  )
}

export function PortalUsersPage() {
  const { session } = useAdminAuth()
  const toast = useToast()
  const navigate = useNavigate()
  const [users, setUsers] = useState<PortalUser[]>([])
  const [loading, setLoading] = useState(true)
  const [showInvite, setShowInvite] = useState(false)
  const [busyId, setBusyId] = useState<string | null>(null)
  const [suspendTarget, setSuspendTarget] = useState<PortalUser | null>(null)
  const [reinstateTarget, setReinstateTarget] = useState<PortalUser | null>(null)

  const load = () => {
    if (!session) return
    setLoading(true)
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/portal-users`, {
      headers: { Authorization: `Bearer ${session.access_token}` },
    })
      .then(r => r.ok ? r.json() : [])
      .then(setUsers)
      .catch(() => setUsers([]))
      .finally(() => setLoading(false))
  }

  useEffect(load, [session])

  const currentUserId = session?.user.id
  const me = users.find(u => u.id === currentUserId)
  const isAdmin = me?.portalRole === 'admin'

  const fmt = (iso: string | null) =>
    iso ? new Date(iso).toLocaleDateString('en-PH', { year: 'numeric', month: 'short', day: 'numeric' }) : '—'

  const resendInvite = async (user: PortalUser) => {
    if (!session) return
    setBusyId(user.id)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/admin/portal-users/${user.id}/resend-invite`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${session.access_token}` },
      })
      if (res.ok) {
        toast.success(`Invite resent to ${user.email}`)
      } else {
        const data = await res.json().catch(() => ({}))
        toast.error(data.error ?? 'Could not resend invite.')
      }
    } finally {
      setBusyId(null)
    }
  }

  return (
    <div>
      <div style={{ display: 'flex', alignItems: 'flex-start', justifyContent: 'space-between', marginBottom: 24 }}>
        <div>
          <h1 className="text-xl font-semibold text-[#1C2A4A] font-['Quicksand'] mb-1">Portal Users</h1>
          <p className="text-sm text-slate-500">TechCoeur staff with access to this Support Portal.</p>
        </div>
        {isAdmin && (
          <button className="admin-onboard-btn" onClick={() => setShowInvite(true)}>
            + Invite Agent
          </button>
        )}
      </div>

      <div className="admin-table-wrap">
        <table className="admin-table">
          <thead>
            <tr>
              <th className="admin-table-th">Agent</th>
              <th className="admin-table-th">Email</th>
              <th className="admin-table-th">Role</th>
              <th className="admin-table-th">Status</th>
              <th className="admin-table-th">Last Login</th>
              <th className="admin-table-th">Added</th>
              {isAdmin && <th className="admin-table-th">Actions</th>}
            </tr>
          </thead>
          <tbody>
            {loading ? (
              Array.from({ length: 4 }).map((_, i) => <SkeletonRow key={i} />)
            ) : users.length === 0 ? (
              <tr>
                <td colSpan={isAdmin ? 7 : 6} className="admin-table-empty">No portal users found.</td>
              </tr>
            ) : (
              users.map(u => {
                const isSelf = u.id === currentUserId
                const isPending = !u.isActive && !u.lastLoginAt
                const status = u.isActive ? 'active' : isPending ? 'pending' : 'suspended'
                return (
                  <tr
                    key={u.id}
                    className="admin-table-row"
                    style={{ cursor: 'pointer', ...(u.isActive ? undefined : { opacity: 0.6 }) }}
                    onClick={() => navigate(`/admin/portal-users/${u.id}`)}
                  >
                    <td className="admin-table-cell admin-table-cell--name">
                      {u.fullName}{isSelf && <span style={{ marginLeft: 6, color: '#94a3b8', fontWeight: 400 }}>(You)</span>}
                    </td>
                    <td className="admin-table-cell">{u.email}</td>
                    <td className="admin-table-cell">
                      <span
                        className="admin-role-badge"
                        style={u.portalRole === 'admin'
                          ? { background: 'rgba(28,42,74,0.12)', color: '#1C2A4A' }
                          : { background: 'rgba(217,119,6,0.15)', color: '#D97706' }}
                      >
                        {u.portalRole === 'admin' ? 'Admin' : 'Support Agent'}
                      </span>
                    </td>
                    <td className="admin-table-cell">
                      <span
                        className={`admin-status-badge admin-status-badge--${status}`}
                        style={isPending ? { background: 'rgba(37,99,235,0.12)', color: '#2563EB' } : undefined}
                      >
                        {status === 'active' ? 'Active' : status === 'pending' ? 'Pending' : 'Suspended'}
                      </span>
                    </td>
                    <td className="admin-table-cell">{fmt(u.lastLoginAt)}</td>
                    <td className="admin-table-cell">{fmt(u.createdAt)}</td>
                    {isAdmin && (
                      <td className="admin-table-cell" onClick={e => e.stopPropagation()}>
                        <div style={{ display: 'flex', gap: 8 }}>
                          {isPending && (
                            <button
                              className="admin-modal-btn admin-modal-btn--ghost"
                              style={{ padding: '4px 10px', fontSize: 12 }}
                              disabled={busyId === u.id}
                              onClick={() => resendInvite(u)}
                            >
                              Resend Invite
                            </button>
                          )}
                          {!isPending && (
                            <button
                              className="admin-modal-btn admin-modal-btn--ghost"
                              style={{ padding: '4px 10px', fontSize: 12 }}
                              disabled={busyId === u.id || (isSelf && u.isActive)}
                              title={isSelf && u.isActive ? 'You cannot suspend your own account' : undefined}
                              onClick={() => u.isActive ? setSuspendTarget(u) : setReinstateTarget(u)}
                            >
                              {u.isActive ? 'Suspend' : 'Reinstate'}
                            </button>
                          )}
                        </div>
                      </td>
                    )}
                  </tr>
                )
              })
            )}
          </tbody>
        </table>
      </div>

      {showInvite && (
        <InvitePortalUserModal onClose={() => setShowInvite(false)} onSuccess={load} />
      )}

      {suspendTarget && (
        <SuspendPortalUserModal
          userId={suspendTarget.id}
          fullName={suspendTarget.fullName}
          email={suspendTarget.email}
          onClose={() => setSuspendTarget(null)}
          onSuccess={load}
        />
      )}

      {reinstateTarget && (
        <ReinstatePortalUserModal
          userId={reinstateTarget.id}
          fullName={reinstateTarget.fullName}
          onClose={() => setReinstateTarget(null)}
          onSuccess={load}
        />
      )}
    </div>
  )
}
