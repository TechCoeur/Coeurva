import { AppShell } from '../components/layout/AppShell'

const members = [
  { name: 'Jeanne T.', email: 'jeanne@techcoeur.com', role: 'owner', initials: 'JT', color: 'linear-gradient(135deg,#14408C,#1A7A48)' },
  { name: 'Marco R.', email: 'marco@techcoeur.com', role: 'accountant', initials: 'MR', color: 'linear-gradient(135deg,#0C447C,#85B7EB)' },
  { name: 'Ana L.', email: 'ana@techcoeur.com', role: 'staff', initials: 'AL', color: 'linear-gradient(135deg,#0F5C33,#5DCAA5)' },
  { name: 'Dev API', email: 'api@techcoeur.com', role: 'viewer', initials: 'DA', color: '#B0A8A4' },
]

function RoleBadge({ role }: { role: string }) {
  const cls: Record<string, string> = { owner: 'role-owner', accountant: 'role-accountant', staff: 'role-staff', viewer: 'role-viewer' }
  return <span className={cls[role] ?? 'role-viewer'}>{role.charAt(0).toUpperCase() + role.slice(1)}</span>
}

export function TeamPage() {
  return (
    <AppShell title="Team & Roles" subtitle="Manage access and permissions">

      <div className="page-header">
        <div>
          <div className="page-title">Team & Roles</div>
          <div className="page-subtitle">4 members · TechCoeur HQ</div>
        </div>
        <button className="btn btn-primary btn-sm">
          <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
          Invite member
        </button>
      </div>

      <div className="grid-2" style={{ marginBottom: 12 }}>
        <div className="card">
          <div className="card-title" style={{ marginBottom: 14 }}>Team members</div>
          <div>
            {members.map(m => (
              <div key={m.email} className="member-row">
                <div className="member-info">
                  <div className="member-avatar" style={{ background: m.color, color: 'white' }}>{m.initials}</div>
                  <div>
                    <div className="member-name">{m.name}</div>
                    <div className="member-email">{m.email}</div>
                  </div>
                </div>
                <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
                  <RoleBadge role={m.role} />
                  {m.role !== 'owner' && <button className="btn btn-ghost btn-sm">Edit</button>}
                </div>
              </div>
            ))}
          </div>
        </div>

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

          <div className="card">
            <div className="card-title" style={{ marginBottom: 12 }}>Pending invites</div>
            <div style={{ fontSize: 12, color: 'var(--muted)', display: 'flex', flexDirection: 'column', gap: 10 }}>
              <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
                <div>
                  <div style={{ fontWeight: 600, color: 'var(--dark)' }}>carlo@techcoeur.com</div>
                  <div style={{ fontSize: 10, marginTop: 1 }}>Invited as Staff · Expires Jun 15</div>
                </div>
                <button className="btn btn-ghost btn-sm">Resend</button>
              </div>
            </div>
          </div>
        </div>
      </div>

    </AppShell>
  )
}
