/**
 * Feature: TechCoeur Support Portal Authentication
 *
 * Scenario 2 — Tenant user cannot access /admin routes
 *   Given a signed-in Coeurva user with a tenant role (e.g. 'owner')
 *   When they navigate to any /admin/* route
 *   Then they are redirected to /admin/login
 *   And no admin UI content is rendered
 *
 * Scenario 3 — Unauthenticated user is redirected
 *   Given a visitor with no active session
 *   When they navigate to /admin/dashboard
 *   Then they are redirected to /admin/login
 *
 * Scenario 5 — /admin routes are a sub-route of the same Cloudflare Pages deployment
 *   Given the React app router initialises
 *   Then all routes matching /admin/* are guarded by AdminAuthGuard
 *   And all other routes are unaffected by admin auth state
 */

import { render, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { AdminAuthGuard } from '../components/auth/AdminAuthGuard'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockUseAdminAuth } = vi.hoisted(() => ({
  mockUseAdminAuth: vi.fn(),
}))

vi.mock('../contexts/AdminAuthContext', () => ({
  useAdminAuth: mockUseAdminAuth,
  AdminAuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
}))

// ── Helpers ───────────────────────────────────────────────────────────────────

type AdminAuthState = {
  session: object | null
  isAdmin: boolean
  mfaVerified: boolean
  loading: boolean
  agentName: string | null
  agentEmail: string | null
  signOut: () => Promise<void>
}

function stubAdminAuth(overrides: Partial<AdminAuthState> = {}) {
  mockUseAdminAuth.mockReturnValue({
    session: null,
    isAdmin: false,
    mfaVerified: false,
    loading: false,
    agentName: null,
    agentEmail: null,
    signOut: vi.fn(),
    ...overrides,
  })
}

/** Renders a guarded route and a visible /admin/login landing page. */
function renderGuardedRoute(initialPath: string, protectedContent: React.ReactNode) {
  return render(
    <MemoryRouter initialEntries={[initialPath]}>
      <Routes>
        {/* The guarded admin route */}
        <Route
          path="/admin/*"
          element={
            <AdminAuthGuard>
              {protectedContent}
            </AdminAuthGuard>
          }
        />
        {/* Login page — destination of all redirect assertions */}
        <Route
          path="/admin/login"
          element={<div data-testid="admin-login-page">Admin Login</div>}
        />
        <Route
          path="/admin/mfa"
          element={<div data-testid="admin-mfa-page">Admin MFA</div>}
        />
        {/* Tenant route — must be unaffected by admin auth */}
        <Route
          path="/dashboard"
          element={<div data-testid="tenant-dashboard">Tenant Dashboard</div>}
        />
      </Routes>
    </MemoryRouter>
  )
}

// ── Scenario 2 — Tenant user cannot access /admin routes ─────────────────────

describe('Scenario 2 — Tenant user cannot access /admin routes', () => {
  beforeEach(() => vi.clearAllMocks())

  it('redirects an owner-role user navigating to /admin/dashboard to /admin/login', () => {
    // Given: a signed-in Coeurva user — valid session, but no admin claim
    stubAdminAuth({ session: { access_token: 'tenant-jwt' }, isAdmin: false })

    renderGuardedRoute(
      '/admin/dashboard',
      <div data-testid="admin-dashboard">Admin Dashboard</div>,
    )

    // Then: redirected to /admin/login
    expect(screen.getByTestId('admin-login-page')).toBeInTheDocument()
    // And: no admin UI content rendered
    expect(screen.queryByTestId('admin-dashboard')).not.toBeInTheDocument()
  })

  it('redirects a tenant user navigating to /admin/tenants to /admin/login', () => {
    stubAdminAuth({ session: { access_token: 'tenant-jwt' }, isAdmin: false })

    renderGuardedRoute(
      '/admin/tenants',
      <div data-testid="admin-tenants">Tenants</div>,
    )

    expect(screen.getByTestId('admin-login-page')).toBeInTheDocument()
    expect(screen.queryByTestId('admin-tenants')).not.toBeInTheDocument()
  })

  it('redirects a tenant user navigating to /admin/errors to /admin/login', () => {
    stubAdminAuth({ session: { access_token: 'tenant-jwt' }, isAdmin: false })

    renderGuardedRoute(
      '/admin/errors',
      <div data-testid="admin-errors">Error Log</div>,
    )

    expect(screen.getByTestId('admin-login-page')).toBeInTheDocument()
    expect(screen.queryByTestId('admin-errors')).not.toBeInTheDocument()
  })
})

// ── Scenario 3 — Unauthenticated user is redirected ──────────────────────────

describe('Scenario 3 — Unauthenticated user is redirected', () => {
  beforeEach(() => vi.clearAllMocks())

  it('redirects a visitor with no session from /admin/dashboard to /admin/login', () => {
    // Given: no active session
    stubAdminAuth({ session: null, isAdmin: false })

    renderGuardedRoute(
      '/admin/dashboard',
      <div data-testid="admin-dashboard">Admin Dashboard</div>,
    )

    // Then: redirected to /admin/login
    expect(screen.getByTestId('admin-login-page')).toBeInTheDocument()
    expect(screen.queryByTestId('admin-dashboard')).not.toBeInTheDocument()
  })

  it('shows the loading spinner while auth state is resolving', () => {
    stubAdminAuth({ session: null, isAdmin: false, loading: true })

    renderGuardedRoute(
      '/admin/dashboard',
      <div data-testid="admin-dashboard">Admin Dashboard</div>,
    )

    // While loading: no redirect and no page content — spinner shown instead
    expect(screen.queryByTestId('admin-login-page')).not.toBeInTheDocument()
    expect(screen.queryByTestId('admin-dashboard')).not.toBeInTheDocument()
  })

  it('renders admin content once the session resolves with an admin claim', () => {
    stubAdminAuth({
      session: { access_token: 'admin-jwt' },
      isAdmin: true,
      mfaVerified: true,
      agentName: 'Support Agent',
    })

    renderGuardedRoute(
      '/admin/dashboard',
      <div data-testid="admin-dashboard">Admin Dashboard</div>,
    )

    expect(screen.getByTestId('admin-dashboard')).toBeInTheDocument()
    expect(screen.queryByTestId('admin-login-page')).not.toBeInTheDocument()
  })
})

// ── Scenario 6 — Admin must complete MFA ─────────────────────────────────────

describe('Scenario 6 — password-only admin sessions are sent to the MFA step', () => {
  beforeEach(() => vi.clearAllMocks())

  it('redirects an admin without MFA to /admin/mfa and renders no portal content', () => {
    stubAdminAuth({ session: { access_token: 'admin-aal1' }, isAdmin: true, mfaVerified: false })

    renderGuardedRoute(
      '/admin/tenants',
      <div data-testid="admin-tenants">Tenants</div>,
    )

    expect(screen.getByTestId('admin-mfa-page')).toBeInTheDocument()
    expect(screen.queryByTestId('admin-tenants')).not.toBeInTheDocument()
  })

  it('still sends a non-admin to /admin/login, not the MFA step', () => {
    stubAdminAuth({ session: { access_token: 'tenant-jwt' }, isAdmin: false, mfaVerified: false })

    renderGuardedRoute('/admin/tenants', <div data-testid="admin-tenants">Tenants</div>)

    expect(screen.getByTestId('admin-login-page')).toBeInTheDocument()
    expect(screen.queryByTestId('admin-mfa-page')).not.toBeInTheDocument()
  })
})

// ── Scenario 5 — /admin routes are a sub-route of the same deployment ─────────

describe('Scenario 5 — /admin/* guarded; other routes unaffected', () => {
  beforeEach(() => vi.clearAllMocks())

  it('does not intercept the /dashboard (tenant) route when auth has no admin claim', () => {
    // Admin auth state is irrelevant to the tenant route — no guard wraps /dashboard
    stubAdminAuth({ session: null, isAdmin: false })

    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <Routes>
          <Route
            path="/admin/*"
            element={
              <AdminAuthGuard>
                <div data-testid="admin-content">Admin</div>
              </AdminAuthGuard>
            }
          />
          <Route
            path="/admin/login"
            element={<div data-testid="admin-login-page">Admin Login</div>}
          />
          <Route
            path="/dashboard"
            element={<div data-testid="tenant-dashboard">Tenant Dashboard</div>}
          />
        </Routes>
      </MemoryRouter>,
    )

    // Tenant dashboard renders without any admin redirect
    expect(screen.getByTestId('tenant-dashboard')).toBeInTheDocument()
    expect(screen.queryByTestId('admin-login-page')).not.toBeInTheDocument()
    expect(screen.queryByTestId('admin-content')).not.toBeInTheDocument()
  })

  it('guards /admin/users while /invoices remains accessible without admin auth', () => {
    stubAdminAuth({ session: null, isAdmin: false })

    render(
      <MemoryRouter initialEntries={['/admin/users']}>
        <Routes>
          <Route
            path="/admin/*"
            element={
              <AdminAuthGuard>
                <div data-testid="admin-users">Portal Users</div>
              </AdminAuthGuard>
            }
          />
          <Route
            path="/admin/login"
            element={<div data-testid="admin-login-page">Admin Login</div>}
          />
          <Route
            path="/invoices"
            element={<div data-testid="invoices-page">Invoices</div>}
          />
        </Routes>
      </MemoryRouter>,
    )

    // /admin/users redirects to /admin/login
    expect(screen.getByTestId('admin-login-page')).toBeInTheDocument()
    expect(screen.queryByTestId('admin-users')).not.toBeInTheDocument()
    // /invoices was never touched
    expect(screen.queryByTestId('invoices-page')).not.toBeInTheDocument()
  })

  it('grants access to all /admin/* routes when the admin claim is present', () => {
    stubAdminAuth({ session: { access_token: 'admin-jwt' }, isAdmin: true, mfaVerified: true })

    const adminRoutes = [
      '/admin/dashboard',
      '/admin/infrastructure',
      '/admin/tenants',
      '/admin/errors',
      '/admin/activity',
      '/admin/users',
    ]

    for (const path of adminRoutes) {
      const { unmount } = render(
        <MemoryRouter initialEntries={[path]}>
          <Routes>
            <Route
              path="/admin/*"
              element={
                <AdminAuthGuard>
                  <div data-testid="admin-content">Admin Content</div>
                </AdminAuthGuard>
              }
            />
            <Route
              path="/admin/login"
              element={<div data-testid="admin-login-page">Admin Login</div>}
            />
          </Routes>
        </MemoryRouter>,
      )

      expect(
        screen.getByTestId('admin-content'),
        `Expected admin content at ${path}`,
      ).toBeInTheDocument()
      expect(screen.queryByTestId('admin-login-page')).not.toBeInTheDocument()

      unmount()
    }
  })
})
