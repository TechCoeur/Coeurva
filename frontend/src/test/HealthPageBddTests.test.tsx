/**
 * Feature: Infrastructure and Application Health Page
 *
 * Scenario: Viewing overall platform status
 *   Given the admin navigates to /admin/health
 *   Then an overall status banner shows: "All Systems Operational", "Degraded", or "Outage"
 *   And it shows healthy service count, degraded count, and outage count
 *
 * Scenario: Viewing individual service health cards
 *   Given the health page loads
 *   Then a card is shown for each service: Supabase, Render, Cloudflare Pages, PayMongo, Resend, Anthropic API
 *   And each card shows a coloured status dot, key metrics, and last checked time
 *
 * Scenario: Degraded service is visually flagged
 *   Given PayMongo webhook delivery rate drops below 95%
 *   When the health page loads
 *   Then the PayMongo card shows an amber "Degraded" badge
 *   And the overall status banner reflects the degradation
 *
 * Scenario: Viewing application heartbeat
 *   Given the admin views the Application Heartbeat section
 *   Then API p50 and p95 latency, error rate, background job queue counts,
 *   active sessions, and current deployment info are all displayed
 *
 * Scenario: Health data auto-refreshes
 *   Given the admin is on /admin/health
 *   Then the page polls GET /api/admin/health every 60 seconds
 *   And a "Last checked Xs ago" counter is shown in the topbar
 *
 * Scenario: Recent incidents are listed
 *   Given the health page loads
 *   Then the last 10 platform incidents are shown with date, service, severity, duration, and resolution status
 */

import { render, screen, waitFor, within, act } from '@testing-library/react'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'
import { HealthPage } from '../pages/admin/HealthPage'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockUseAdminAuth } = vi.hoisted(() => ({
  mockUseAdminAuth: vi.fn(),
}))

vi.mock('../contexts/AdminAuthContext', () => ({
  useAdminAuth: mockUseAdminAuth,
}))

// ── Fixtures ──────────────────────────────────────────────────────────────────

function buildServiceHealth(overrides: Partial<Record<string, unknown>> = {}) {
  return [
    { name: 'Supabase', status: 'healthy', metrics: [{ key: 'Query latency', value: '42ms' }], checkedAt: new Date().toISOString() },
    { name: 'Render', status: 'healthy', metrics: [{ key: 'Self-ping', value: '200' }, { key: 'Latency', value: '80ms' }], checkedAt: new Date().toISOString() },
    { name: 'Cloudflare Pages', status: 'healthy', metrics: [{ key: 'Status', value: '200' }, { key: 'Latency', value: '120ms' }], checkedAt: new Date().toISOString() },
    { name: 'PayMongo', status: 'healthy', metrics: [{ key: 'Webhook errors (1h)', value: '0' }], checkedAt: new Date().toISOString() },
    { name: 'Resend', status: 'healthy', metrics: [{ key: 'Send errors (1h)', value: '0' }], checkedAt: new Date().toISOString() },
    { name: 'Anthropic API', status: 'healthy', metrics: [{ key: 'Errors (10m)', value: '0' }], checkedAt: new Date().toISOString() },
    ...(overrides.services as unknown[] ?? []),
  ]
}

const BASE_HEALTH = {
  checkedAt: '2026-07-03T10:00:00Z',
  overallStatus: 'operational',
  services: buildServiceHealth(),
  heartbeat: {
    apiLatencyP50Ms: 45,
    apiLatencyP95Ms: 110,
    apiErrorRate1H: 0,
    jobsRunning: 1,
    jobsPending: 0,
    jobsFailed24H: 0,
    jobsCompleted24H: 8,
    activeSessions: 12,
    activeTenants: 6,
    apiRequestsPerMin: 24.5,
  },
  deployment: {
    version: '1.4.2',
    commitHash: 'a1b2c3d',
    branch: 'main',
    deployedAt: '2026-07-01T02:00:00Z',
    deployedBy: null,
    uptime30DPct: 99.98,
    errorRate1H: 0,
  },
  incidents: [
    { occurredAt: '2026-06-28T09:00:00Z', service: 'Supabase', severity: 'minor', description: 'Elevated query latency', durationMinutes: 12, resolved: true },
    { occurredAt: '2026-06-20T14:00:00Z', service: 'Resend', severity: 'major', description: 'Email delivery delays', durationMinutes: 45, resolved: true },
  ],
}

function degradedPayMongoHealth() {
  const services = BASE_HEALTH.services.map(s =>
    s.name === 'PayMongo'
      ? { ...s, status: 'degraded', metrics: [{ key: 'Webhook errors (1h)', value: '3' }] }
      : s,
  )
  return { ...BASE_HEALTH, overallStatus: 'degraded', services }
}

// ── Helpers ───────────────────────────────────────────────────────────────────

function stubAdminSession() {
  mockUseAdminAuth.mockReturnValue({
    session: { access_token: 'admin-test-token' },
    isAdmin: true,
    loading: false,
    agentName: 'Test Agent',
    agentEmail: 'agent@techcoeur.com',
    signOut: vi.fn(),
  })
}

function mockHealthFetch(payload: unknown = BASE_HEALTH) {
  return vi.spyOn(globalThis, 'fetch').mockImplementation(async () =>
    new Response(JSON.stringify(payload), { status: 200, headers: { 'Content-Type': 'application/json' } }),
  )
}

function renderHealthPage() {
  return render(<HealthPage />)
}

// ── Scenarios ─────────────────────────────────────────────────────────────────

describe('Scenario — Viewing overall platform status', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows "All Systems Operational" when everything is healthy', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText(/all systems operational/i)).toBeInTheDocument()
    })
  })

  it('shows healthy, degraded, and outage counts in the banner', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText(/6 healthy, 0 degraded, 0 outage/i)).toBeInTheDocument()
    })
  })

  it('shows "Degraded" banner text when a service is degraded', async () => {
    mockHealthFetch(degradedPayMongoHealth())
    renderHealthPage()

    await waitFor(() => {
      const banner = document.querySelector('.dash-health-banner') as HTMLElement
      expect(within(banner).getByText(/^degraded/i)).toBeInTheDocument()
      expect(within(banner).getByText(/5 healthy, 1 degraded, 0 outage/i)).toBeInTheDocument()
    })
  })

  it('shows "Outage" banner text when a service is unreachable', async () => {
    const services = BASE_HEALTH.services.map(s =>
      s.name === 'Supabase' ? { ...s, status: 'unreachable', metrics: [{ key: 'Query latency', value: 'timeout' }] } : s,
    )
    mockHealthFetch({ ...BASE_HEALTH, overallStatus: 'outage', services })
    renderHealthPage()

    await waitFor(() => {
      const banner = document.querySelector('.dash-health-banner') as HTMLElement
      expect(within(banner).getByText(/^outage/i)).toBeInTheDocument()
      expect(within(banner).getByText(/5 healthy, 0 degraded, 1 outage/i)).toBeInTheDocument()
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario — Viewing individual service health cards', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows a card for each of the six services', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      const grid = document.querySelector('.health-service-grid') as HTMLElement
      for (const name of ['Supabase', 'Render', 'Cloudflare Pages', 'PayMongo', 'Resend', 'Anthropic API']) {
        expect(within(grid).getByText(name)).toBeInTheDocument()
      }
    })
  })

  it('shows key metrics on a service card', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText('Query latency')).toBeInTheDocument()
      expect(screen.getByText('42ms')).toBeInTheDocument()
    })
  })

  it('shows a last checked time on each service card', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(document.querySelectorAll('.health-service-checked').length).toBe(6)
    })
  })

  it('shows a coloured status dot per card', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(document.querySelectorAll('.health-dot--healthy').length).toBe(6)
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario — Degraded service is visually flagged', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows an amber "Degraded" badge on the PayMongo card', async () => {
    mockHealthFetch(degradedPayMongoHealth())
    renderHealthPage()

    await waitFor(() => {
      const payMongoName = screen.getByText('PayMongo')
      const card = payMongoName.closest('.health-service-card') as HTMLElement
      expect(within(card).getByText('Degraded')).toBeInTheDocument()
      expect(within(card).getByText('Degraded')).toHaveClass('health-badge--degraded')
    })
  })

  it('reflects the degradation in the overall status banner', async () => {
    mockHealthFetch(degradedPayMongoHealth())
    renderHealthPage()

    await waitFor(() => {
      const banner = document.querySelector('.dash-health-banner')
      expect(banner).toHaveClass('dash-health-banner--degraded')
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario — Viewing application heartbeat', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('shows API p50 and p95 latency', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText('45ms')).toBeInTheDocument()
      expect(screen.getByText('110ms')).toBeInTheDocument()
    })
  })

  it('shows the API error rate', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getAllByText('Error rate (1h)').length).toBeGreaterThanOrEqual(1)
      expect(screen.getByText('0%')).toBeInTheDocument()
    })
  })

  it('shows background job queue counts', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText('Running')).toBeInTheDocument()
      expect(screen.getByText('Pending')).toBeInTheDocument()
      expect(screen.getByText('Failed (24h)')).toBeInTheDocument()
      expect(screen.getByText('Completed (24h)')).toBeInTheDocument()
    })
  })

  it('shows active sessions and active tenants', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText('Sessions (15m)')).toBeInTheDocument()
      expect(screen.getByText('12')).toBeInTheDocument()
      expect(screen.getByText('Tenants active')).toBeInTheDocument()
    })
  })

  it('shows current deployment info', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText('1.4.2')).toBeInTheDocument()
      expect(screen.getByText('a1b2c3d')).toBeInTheDocument()
      expect(screen.getByText('main')).toBeInTheDocument()
      expect(screen.getByText('99.98%')).toBeInTheDocument()
    })
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario — Health data auto-refreshes', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => {
    vi.useRealTimers()
    vi.restoreAllMocks()
  })

  it('polls GET /api/admin/health every 60 seconds', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const fetchSpy = mockHealthFetch()
    renderHealthPage()

    await waitFor(() => expect(fetchSpy).toHaveBeenCalledTimes(1))

    await act(async () => { vi.advanceTimersByTime(60_000) })
    await waitFor(() => expect(fetchSpy).toHaveBeenCalledTimes(2))

    await act(async () => { vi.advanceTimersByTime(60_000) })
    await waitFor(() => expect(fetchSpy).toHaveBeenCalledTimes(3))

    const [, options] = fetchSpy.mock.calls[0] as [string, RequestInit]
    expect((fetchSpy.mock.calls[0][0] as string)).toContain('/api/admin/health')
    expect((options.headers as Record<string, string>).Authorization).toBe('Bearer admin-test-token')
  })

  it('shows a "Last checked Xs ago" counter in the topbar that increments', async () => {
    mockHealthFetch()
    renderHealthPage()

    const initial = await screen.findByText(/last checked \d+s ago/i)
    const initialSeconds = Number(initial.textContent?.match(/(\d+)s ago/)?.[1])

    await waitFor(
      () => {
        const current = screen.getByText(/last checked \d+s ago/i)
        const currentSeconds = Number(current.textContent?.match(/(\d+)s ago/)?.[1])
        expect(currentSeconds).toBeGreaterThan(initialSeconds)
      },
      { timeout: 3_000, interval: 250 },
    )
  })
})

// ─────────────────────────────────────────────────────────────────────────────

describe('Scenario — Recent incidents are listed', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    stubAdminSession()
  })
  afterEach(() => vi.restoreAllMocks())

  it('lists incidents with date, service, severity, duration, and resolution status', async () => {
    mockHealthFetch()
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText('Elevated query latency')).toBeInTheDocument()
      expect(screen.getByText('minor')).toBeInTheDocument()
      expect(screen.getByText('12m')).toBeInTheDocument()
      expect(screen.getAllByText('Resolved').length).toBe(2)
    })
  })

  it('shows an "Ongoing" badge for an unresolved incident', async () => {
    mockHealthFetch({
      ...BASE_HEALTH,
      incidents: [
        { occurredAt: '2026-07-03T09:00:00Z', service: 'Render', severity: 'critical', description: 'Deploy rollback in progress', durationMinutes: null, resolved: false },
      ],
    })
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText('Ongoing')).toBeInTheDocument()
      expect(screen.getByText('Deploy rollback in progress')).toBeInTheDocument()
    })
  })

  it('shows an empty state when there are no incidents', async () => {
    mockHealthFetch({ ...BASE_HEALTH, incidents: [] })
    renderHealthPage()

    await waitFor(() => {
      expect(screen.getByText(/no incidents recorded/i)).toBeInTheDocument()
    })
  })
})
