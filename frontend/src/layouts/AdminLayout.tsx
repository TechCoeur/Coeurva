import { useEffect, useState } from 'react'
import type React from 'react'
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router-dom'
import { useAdminAuth } from '../contexts/AdminAuthContext'
import { ToastProvider } from '../contexts/ToastContext'
import techcoeurMark from '../assets/TechCoeur.png'

interface NavItem {
  to: string
  label: string
  icon: React.ReactNode
  badgeKey?: 'errors' | 'tickets'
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
    to: '/admin/onboarding-tickets',
    label: 'Onboarding Tickets',
    badgeKey: 'tickets' as const,
    icon: (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
        <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/>
        <polyline points="14 2 14 8 20 8"/>
        <line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/>
        <polyline points="10 9 9 9 8 9"/>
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
]

const portalAdminNavItems: NavItem[] = [
  {
    to: '/admin/portal-users',
    label: 'Portal Users',
    icon: (
      <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
        <path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/>
        <path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>
      </svg>
    ),
  },
]

const PAGE_TITLES: [prefix: string, title: string][] = [
  ['/admin/dashboard', 'Dashboard'],
  ['/admin/tenants', 'Coeurva Tenants'],
  ['/admin/onboarding', 'Onboarding'],
  ['/admin/errors', 'Error Log'],
  ['/admin/activity', 'Activity Log'],
  ['/admin/portal-users', 'Portal Users'],
  ['/admin/health', 'System Health'],
  ['/admin/infrastructure', 'System Health'],
]

function pageTitle(pathname: string) {
  return PAGE_TITLES.find(([prefix]) => pathname.startsWith(prefix))?.[1] ?? 'Support Portal'
}

type PortalRole = 'admin' | 'support_agent'
const ROLE_LABEL: Record<PortalRole, string> = { admin: 'Portal Admin', support_agent: 'Support Agent' }

function agentInitials(name: string) {
  return name.split(' ').map(p => p[0]).slice(0, 2).join('').toUpperCase()
}

export function AdminLayout() {
  const { agentName, agentEmail, session, signOut } = useAdminAuth()
  const navigate = useNavigate()
  const [errorCount,  setErrorCount]  = useState(0)
  const [ticketCount, setTicketCount] = useState(0)
  const [portalRole, setPortalRole] = useState<PortalRole | null>(null)
  const [navOpen, setNavOpen] = useState(false)
  const location = useLocation()

  // Close the mobile drawer whenever the route changes.
  useEffect(() => {
    setNavOpen(false)
  }, [location.pathname])

  useEffect(() => {
    if (!session) return
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/me`, {
      headers: { Authorization: `Bearer ${session.access_token}` },
    })
      .then(r => r.ok ? r.json() : null)
      .then(d => { if (d?.portalRole) setPortalRole(d.portalRole as PortalRole) })
      .catch(() => {})
  }, [session])

  useEffect(() => {
    if (!session) return
    fetch(`${import.meta.env.VITE_API_URL}/api/admin/badges`, {
      headers: { Authorization: `Bearer ${session.access_token}` },
    })
      .then(r => r.ok ? r.json() : null)
      .then(d => {
        if (d) {
          setErrorCount(d.errors ?? 0)
          setTicketCount(d.tickets ?? 0)
        }
      })
      .catch(() => {})
  }, [session])

  const handleSignOut = async () => {
    await signOut()
    navigate('/admin/login', { replace: true })
  }

  const displayName = agentName ?? agentEmail ?? 'Admin'
  const badges: Record<string, number> = { errors: errorCount, tickets: ticketCount }

  return (
    <ToastProvider>
    <div className={`admin-shell${navOpen ? ' admin-shell--nav-open' : ''}`}>
      <aside className="admin-sidebar" id="admin-sidebar">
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
            <span className="admin-role-badge admin-role-badge--agent">{portalRole ? ROLE_LABEL[portalRole] : '…'}</span>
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

          {portalRole === 'admin' && (
          <div className="admin-nav-group">
            <div className="admin-nav-group-label">PORTAL ADMIN</div>
            {portalAdminNavItems.map(({ to, label, icon }) => (
              <NavLink
                key={to}
                to={to}
                className={({ isActive }) => `admin-nav-item${isActive ? ' active' : ''}`}
              >
                {icon}
                <span>{label}</span>
              </NavLink>
            ))}
          </div>
          )}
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

      {navOpen && <div className="admin-backdrop" onClick={() => setNavOpen(false)} aria-hidden="true" />}

      <div className="admin-main">
        <header className="admin-topbar">
          <button
            type="button"
            className="admin-menu-button"
            aria-label="Toggle navigation"
            aria-expanded={navOpen}
            aria-controls="admin-sidebar"
            onClick={() => setNavOpen(o => !o)}
          >
            <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round">
              <line x1="3" y1="6" x2="21" y2="6"/><line x1="3" y1="12" x2="21" y2="12"/><line x1="3" y1="18" x2="21" y2="18"/>
            </svg>
          </button>
          <h1 className="admin-topbar-title">{pageTitle(location.pathname)}</h1>
          <span className="admin-topbar-secure" title="Signed in with two-step verification">
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
              <path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/><polyline points="9 12 11 14 15 10"/>
            </svg>
            MFA verified
          </span>
        </header>
        <main className="admin-content">
          <Outlet />
        </main>
      </div>
    </div>
    </ToastProvider>
  )
}
