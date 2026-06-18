import { useEffect, useState } from 'react'
import type React from 'react'
import { NavLink, Outlet, useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../contexts/AdminAuthContext'
import techcoeurMark from '../assets/TechCoeur.png'

interface NavItem {
  to: string
  label: string
  icon: React.ReactNode
  badgeKey?: 'errors'
}

const navItems: NavItem[] = [
  {
    to: '/admin/dashboard',
    label: 'Dashboard',
    icon: (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
        <rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="7" rx="1"/>
        <rect x="3" y="14" width="7" height="7" rx="1"/><rect x="14" y="14" width="7" height="7" rx="1"/>
      </svg>
    ),
  },
  {
    to: '/admin/tenants',
    label: 'Coeurva Tenants',
    icon: (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
        <path d="M3 9l9-7 9 7v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/>
        <polyline points="9 22 9 12 15 12 15 22"/>
      </svg>
    ),
  },
  {
    to: '/admin/errors',
    label: 'Error Log',
    badgeKey: 'errors' as const,
    icon: (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
        <circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>
      </svg>
    ),
  },
  {
    to: '/admin/activity',
    label: 'Activity Log',
    icon: (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
        <polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>
      </svg>
    ),
  },
  {
    to: '/admin/users',
    label: 'Portal Users',
    icon: (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
        <path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/>
        <path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>
      </svg>
    ),
  },
]

function agentInitials(name: string) {
  return name.split(' ').map(p => p[0]).slice(0, 2).join('').toUpperCase()
}

export function AdminLayout() {
  const { agentName, agentEmail, session, signOut } = useAdminAuth()
  const navigate = useNavigate()
  const [errorCount, setErrorCount] = useState(0)

  useEffect(() => {
    if (!session) return
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/dashboard`, {
      headers: { Authorization: `Bearer ${session.access_token}` },
    })
      .then(r => r.ok ? r.json() : null)
      .then(d => { if (d) setErrorCount(d.errors?.count ?? 0) })
      .catch(() => {})
  }, [session])

  const handleSignOut = async () => {
    await signOut()
    navigate('/admin/login', { replace: true })
  }

  const displayName = agentName ?? agentEmail ?? 'Admin'
  const badges: Record<string, number> = { errors: errorCount }

  return (
    <div className="admin-shell">
      <aside className="admin-sidebar">
        {/* Logo */}
        <div className="admin-sidebar-header">
          <div className="admin-collab-lockup">
            <div className="admin-collab-brand">
              <img src={techcoeurMark} alt="TechCoeur" className="admin-collab-mark" />
              <span className="admin-collab-name">TechCoeur</span>
            </div>
            <span className="admin-collab-x">×</span>
            <div className="admin-collab-brand">
              <img src="/logo-mark.svg" alt="Coeurva" className="admin-collab-mark admin-collab-mark--coeurva" />
              <span className="admin-collab-name admin-collab-name--coeurva">Coeurva</span>
            </div>
          </div>
          <span className="admin-portal-badge">Support Portal</span>
        </div>

        {/* Agent identity */}
        <div className="admin-agent-row">
          <div className="admin-agent-avatar">{agentInitials(displayName)}</div>
          <div className="admin-agent-info">
            <div className="admin-agent-name">{displayName}</div>
            <span className="admin-role-badge admin-role-badge--agent">Support Agent</span>
          </div>
        </div>

        {/* Navigation */}
        <nav className="admin-nav">
          {navItems.map(({ to, label, icon, badgeKey }) => (
            <NavLink
              key={to}
              to={to}
              className={({ isActive }) => `admin-nav-item${isActive ? ' active' : ''}`}
            >
              {icon}
              <span>{label}</span>
              {badgeKey && badges[badgeKey] > 0 && (
                <span className="admin-nav-badge">{badges[badgeKey]}</span>
              )}
            </NavLink>
          ))}
        </nav>

        {/* Footer */}
        <div className="admin-sidebar-footer">
          <NavLink to="/" className="admin-nav-item">
            <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
              <path d="M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6"/>
              <polyline points="15 3 21 3 21 9"/><line x1="10" y1="14" x2="21" y2="3"/>
            </svg>
            <span>Open Coeurva App</span>
          </NavLink>
          <button onClick={handleSignOut} className="admin-nav-item">
            <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
              <path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/>
              <polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/>
            </svg>
            <span>Sign out</span>
          </button>
        </div>
      </aside>

      <div className="admin-main">
        <header className="admin-topbar">
          <span className="admin-topbar-label">TechCoeur Support Portal</span>
        </header>
        <main className="admin-content">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
