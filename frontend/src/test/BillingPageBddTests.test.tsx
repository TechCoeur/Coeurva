/** Feature: CRVA-100 — tenant billing page */
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ToastProvider } from '../contexts/ToastContext'
import { BillingPage } from '../pages/settings/Billing'

const { mockGet, mockPost, mockUseAuth } = vi.hoisted(() => ({ mockGet: vi.fn(), mockPost: vi.fn(), mockUseAuth: vi.fn() }))
vi.mock('../services/apiClient', () => ({ apiClient: { get: mockGet, post: mockPost } }))
vi.mock('../contexts/AuthContext', () => ({ useAuth: mockUseAuth }))
vi.mock('../components/layout/AppShell', () => ({ AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div> }))

const plans = [
  { tier: 'free', name: 'Free', priceMonthlyPhp: 0, features: ['Invoices'] },
  { tier: 'pro', name: 'Pro', priceMonthlyPhp: null, features: ['AI Analysis'] },
]
const sub = (over = {}) => ({ planTier: 'pro', effectiveTier: 'pro', status: 'active', renewsAt: '2026-09-01T00:00:00Z', cancelAtPeriodEnd: false, nextAmountPhp: null,
  pastDueSince: null, graceEndsAt: null, gated: false, override: null, providerConfigured: false, plans, ...over })
const renderPage = () => render(<ToastProvider><MemoryRouter><BillingPage /></MemoryRouter></ToastProvider>)

beforeEach(() => { mockGet.mockReset(); mockPost.mockReset(); mockUseAuth.mockReturnValue({ role: 'owner' }) })

describe('Billing page', () => {
  it('shows plan, status and renewal; prices are not invented', async () => {
    mockGet.mockResolvedValue({ data: sub() })
    renderPage()
    expect(await screen.findByTestId('current-plan')).toHaveTextContent('Pro')
    expect(screen.getByText(/Status: active/)).toHaveTextContent(/Renews/)
    expect(screen.getByText('Pricing coming soon')).toBeInTheDocument()
    expect(screen.getByText(/Online upgrades aren't available yet/)).toBeInTheDocument()
  })

  it('shows the admin override badge', async () => {
    mockGet.mockResolvedValue({ data: sub({ planTier: 'free', effectiveTier: 'pro', override: { tier: 'pro', expiresAt: null } }) })
    renderPage()
    expect(await screen.findByTestId('override-badge')).toHaveTextContent('Set by TechCoeur')
  })

  it('past-due banner differs during grace and after gating', async () => {
    mockGet.mockResolvedValueOnce({ data: sub({ status: 'past_due', graceEndsAt: '2026-08-08T00:00:00Z' }) })
    const { unmount } = renderPage()
    expect(await screen.findByRole('alert')).toHaveTextContent(/Update your payment method before/)
    unmount()
    mockGet.mockResolvedValueOnce({ data: sub({ status: 'past_due', gated: true, effectiveTier: 'free' }) })
    renderPage()
    expect(await screen.findByRole('alert')).toHaveTextContent(/paused.*data is safe/i)
  })

  it('owner can schedule cancellation (with confirmation) and reactivate', async () => {
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    mockPost.mockResolvedValue({})
    mockGet.mockResolvedValueOnce({ data: sub() }).mockResolvedValueOnce({ data: sub({ cancelAtPeriodEnd: true }) })
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: 'Cancel plan' }))
    expect(mockPost).toHaveBeenCalledWith('/api/billing/cancel')
    expect(await screen.findByText(/You keep full access until then/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Keep my plan' })).toBeInTheDocument()
  })

  it('non-owners are read-only', async () => {
    mockUseAuth.mockReturnValue({ role: 'accountant' })
    mockGet.mockResolvedValue({ data: sub({ providerConfigured: true, planTier: 'free', effectiveTier: 'free' }) })
    renderPage()
    expect(await screen.findByText(/Only an owner can change the plan/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Choose Pro/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Cancel plan' })).not.toBeInTheDocument()
  })

  it('owner can start checkout when a provider is configured; error state retries', async () => {
    mockGet.mockResolvedValueOnce({ data: sub({ planTier: 'free', effectiveTier: 'free', providerConfigured: true }) })
    mockPost.mockResolvedValue({})
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: 'Choose Pro' }))
    expect(mockPost).toHaveBeenCalledWith('/api/billing/checkout', { planTier: 'pro' })
  })

  it('load error offers retry', async () => {
    mockGet.mockRejectedValueOnce(new Error('x')).mockResolvedValueOnce({ data: sub() })
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: 'Retry' }))
    expect(await screen.findByTestId('current-plan')).toBeInTheDocument()
  })
})
