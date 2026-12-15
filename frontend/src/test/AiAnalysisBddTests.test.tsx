/**
 * Feature: CRVA-98 — AI Analysis page
 */
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { AiAnalysisPage } from '../pages/reports/AiAnalysis'
import type { AiEvent } from '../services/aiStream'

const { mockGet, mockPost, mockStream, mockUseAuth } = vi.hoisted(() => ({
  mockGet: vi.fn(), mockPost: vi.fn(), mockStream: vi.fn(), mockUseAuth: vi.fn(),
}))
vi.mock('../services/apiClient', () => ({ apiClient: { get: mockGet, post: mockPost } }))
vi.mock('../services/aiStream', () => ({ streamAsk: mockStream }))
vi.mock('../contexts/AuthContext', () => ({ useAuth: mockUseAuth }))
vi.mock('../components/layout/AppShell', () => ({ AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div> }))

const status = (over = {}) => ({ available: true, code: 'available', message: '', consentGiven: true, disclaimer: 'AI-generated from your Coeurva data. Verify before making financial, tax or legal decisions.', ...over })
const renderPage = () => render(<MemoryRouter><AiAnalysisPage /></MemoryRouter>)

describe('CRVA-98 AI Analysis page', () => {
  beforeEach(() => { mockGet.mockReset(); mockPost.mockReset(); mockStream.mockReset(); mockUseAuth.mockReturnValue({ role: 'owner' }) })

  it('free plan sees the upgrade prompt and makes no AI request', async () => {
    mockGet.mockResolvedValue({ data: status({ available: false, code: 'upgrade_required', message: 'Pro plan needed' }) })
    renderPage()
    expect(await screen.findByText(/Pro feature/)).toBeInTheDocument()
    expect(mockStream).not.toHaveBeenCalled()
    expect(screen.queryByLabelText('Ask a question')).not.toBeInTheDocument()
  })

  it('blocks the first question behind consent; owner can agree', async () => {
    mockGet.mockResolvedValueOnce({ data: status({ available: false, code: 'consent_required', consentGiven: false }) }).mockResolvedValueOnce({ data: status() })
    mockPost.mockResolvedValue({})
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: /I agree/ }))
    expect(mockPost).toHaveBeenCalledWith('/api/ai/consent', { granted: true })
    expect(await screen.findByLabelText('Ask a question')).toBeInTheDocument()
  })

  it('accountant cannot grant consent', async () => {
    mockUseAuth.mockReturnValue({ role: 'accountant' })
    mockGet.mockResolvedValue({ data: status({ available: false, code: 'consent_required', message: 'An Owner needs to approve' }) })
    renderPage()
    expect(await screen.findByText(/An Owner needs to approve/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /I agree/ })).not.toBeInTheDocument()
  })

  it('streams an answer with citations, disclaimer and feedback', async () => {
    mockGet.mockResolvedValue({ data: status() })
    mockPost.mockResolvedValue({})
    mockStream.mockImplementation(async (_q: string, on: (e: AiEvent) => void) => {
      on({ type: 'source', citation: { report: 'Profit & Loss', period: '2026-05-01 to 2026-05-31', link: '/reports' } })
      on({ type: 'delta', text: 'Net income was ' })
      on({ type: 'delta', text: '₱700.00.' })
      on({ type: 'done', usageId: 'u1', citations: [{ report: 'Profit & Loss', period: '2026-05-01 to 2026-05-31', link: '/reports' }], disclaimer: 'x' })
    })
    renderPage()
    await userEvent.type(await screen.findByLabelText('Ask a question'), 'Net income last month?')
    await userEvent.click(screen.getByRole('button', { name: 'Ask' }))
    expect(await screen.findByText('Net income was ₱700.00.')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Profit & Loss' })).toHaveAttribute('href', '/reports')
    expect(screen.getByText(/Verify before making financial/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Helpful' }))
    expect(mockPost).toHaveBeenCalledWith('/api/ai/feedback', { usageId: 'u1', rating: 1 })
  })

  it('shows a retry on a timeout and never shows a partial answer', async () => {
    mockGet.mockResolvedValue({ data: status() })
    mockStream
      .mockImplementationOnce(async (_q: string, on: (e: AiEvent) => void) => on({ type: 'error', code: 'timeout', retryable: true, message: "I couldn't complete that right now." }))
      .mockImplementationOnce(async (_q: string, on: (e: AiEvent) => void) => { on({ type: 'delta', text: 'Fine.' }); on({ type: 'done', usageId: 'u2', citations: [], disclaimer: 'x' }) })
    renderPage()
    await userEvent.click(await screen.findByRole('button', { name: /net income last month/i }))
    expect(await screen.findByRole('alert')).toHaveTextContent(/couldn't complete/)
    await userEvent.click(screen.getByRole('button', { name: 'Try again' }))
    expect(await screen.findByText('Fine.')).toBeInTheDocument()
  })

  it('rate-limited users see the friendly message and cannot ask', async () => {
    mockGet.mockResolvedValue({ data: status({ available: false, code: 'rate_limited', message: "You've reached the question limit" }) })
    renderPage()
    expect(await screen.findByText(/question limit/)).toBeInTheDocument()
    expect(screen.getByLabelText('Ask a question')).toBeDisabled()
  })
})
