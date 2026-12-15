/** Feature: CRVA-101 — Support Portal Error Log and Activity Log */
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ToastProvider } from '../contexts/ToastContext'
import { ErrorLogPage } from '../pages/admin/ErrorLogPage'
import { ActivityLogPage } from '../pages/admin/ActivityLogPage'

const { mockFetch, mockDownload } = vi.hoisted(() => ({ mockFetch: vi.fn(), mockDownload: vi.fn() }))
vi.mock('../lib/adminApi', () => ({ adminFetch: mockFetch }))
vi.mock('../utils/download', () => ({ downloadBlob: mockDownload }))
const { stableSession } = vi.hoisted(() => ({ stableSession: { session: { access_token: 't', user: { id: 'u1' } } } }))
vi.mock('../contexts/AdminAuthContext', () => ({ useAdminAuth: () => stableSession }))

const json = (data: unknown) => Promise.resolve({ json: () => Promise.resolve(data), blob: () => Promise.resolve(new Blob(['x'])) })
const item = (over = {}) => ({ id: 'e1', occurredAt: '2026-08-01T01:00:00Z', severity: 'error', errorType: 'SqlException', route: '/invoices', message: 'Timeout on invoice #',
  httpStatus: 500, tenantId: 't1', correlationId: 'corr-1', fingerprint: 'fp', triageState: 'open', triageNote: null, count: 5, firstSeen: '2026-07-30T01:00:00Z', lastSeen: '2026-08-01T01:00:00Z', ...over })
const wrap = (ui: React.ReactNode) => render(<ToastProvider>{ui}</ToastProvider>)

beforeEach(() => { mockFetch.mockReset(); mockDownload.mockReset() })

describe('Error Log', () => {
  it('shows grouped errors with count and sends filters to the API', async () => {
    mockFetch.mockImplementation(() => json({ items: [item()], total: 1, page: 1, pageSize: 25 }))
    wrap(<ErrorLogPage />)
    expect(await screen.findByTestId('error-count')).toHaveTextContent('5')
    await userEvent.type(screen.getByLabelText('Route'), 'inv')
    await waitFor(() => expect(mockFetch).toHaveBeenLastCalledWith(expect.anything(), '/api/admin/logs/errors', expect.objectContaining({ params: expect.objectContaining({ route: 'inv', grouped: true, page: 1 }) })))
  })

  it('admins see the stack trace; support agents see a notice instead', async () => {
    mockFetch.mockImplementation((_s: unknown, path: string) => path.endsWith('/errors') ? json({ items: [item()], total: 1, page: 1, pageSize: 25 })
      : json({ error: item(), stackTrace: 'at Foo.Bar()', canSeeStack: true }))
    const { unmount } = wrap(<ErrorLogPage />)
    await userEvent.click(await screen.findByText('SqlException'))
    expect(await screen.findByLabelText('Stack trace')).toHaveTextContent('at Foo.Bar()')
    expect(screen.getByTestId('correlation-id')).toHaveTextContent('corr-1')
    unmount()

    mockFetch.mockImplementation((_s: unknown, path: string) => path.endsWith('/errors') ? json({ items: [item()], total: 1, page: 1, pageSize: 25 })
      : json({ error: item(), stackTrace: null, canSeeStack: false }))
    wrap(<ErrorLogPage />)
    await userEvent.click(await screen.findByText('SqlException'))
    expect(await screen.findByText(/Stack traces are visible to portal admins only/)).toBeInTheDocument()
    expect(screen.queryByLabelText('Stack trace')).not.toBeInTheDocument()
  })

  it('acknowledges with a note', async () => {
    mockFetch.mockImplementation((_s: unknown, path: string) => path.endsWith('/errors') ? json({ items: [item()], total: 1, page: 1, pageSize: 25 })
      : path.endsWith('/triage') ? json({}) : json({ error: item(), stackTrace: null, canSeeStack: false }))
    wrap(<ErrorLogPage />)
    await userEvent.click(await screen.findByText('SqlException'))
    await userEvent.type(await screen.findByLabelText('Triage note'), 'known issue')
    await userEvent.click(screen.getByRole('button', { name: 'Acknowledge' }))
    await waitFor(() => expect(mockFetch).toHaveBeenCalledWith(expect.anything(), '/api/admin/logs/errors/e1/triage', expect.objectContaining({ method: 'POST', body: JSON.stringify({ state: 'acknowledged', note: 'known issue' }) })))
  })

  it('has empty and error states', async () => {
    mockFetch.mockImplementationOnce(() => json({ items: [], total: 0, page: 1, pageSize: 25 }))
    const { unmount } = wrap(<ErrorLogPage />)
    expect(await screen.findByText('No errors match these filters.')).toBeInTheDocument()
    unmount()
    mockFetch.mockImplementationOnce(() => Promise.reject(new Error('x'))).mockImplementation(() => json({ items: [item()], total: 1, page: 1, pageSize: 25 }))
    wrap(<ErrorLogPage />)
    await userEvent.click(await screen.findByRole('button', { name: 'Retry' }))
    expect(await screen.findByTestId('error-count')).toBeInTheDocument()
  })
})

describe('Activity Log', () => {
  const row = { id: 'a1', occurredAt: '2026-08-01T01:00:00Z', actorEmail: 'agent@techcoeur.com', actorRole: 'admin', action: 'admin_tenants.override_plan', targetType: 'Tenant', targetId: 't1', tenantId: 't1', ipAddress: '1.2.3.4', httpStatus: 200 }

  it('lists actions with actor and target; admins can export', async () => {
    mockFetch.mockImplementation((_s: unknown, path: string) => path.endsWith('/export') ? json({}) : json({ items: [row], total: 1, page: 1, pageSize: 25, canExport: true }))
    wrap(<ActivityLogPage />)
    expect(await screen.findByText('admin_tenants.override_plan')).toBeInTheDocument()
    expect(screen.getByText(/agent@techcoeur.com/)).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: 'Export CSV' }))
    await waitFor(() => expect(mockDownload).toHaveBeenCalled())
  })

  it('support agents get no export button', async () => {
    mockFetch.mockImplementation(() => json({ items: [row], total: 1, page: 1, pageSize: 25, canExport: false }))
    wrap(<ActivityLogPage />)
    await screen.findByText('admin_tenants.override_plan')
    expect(screen.queryByRole('button', { name: 'Export CSV' })).not.toBeInTheDocument()
  })

  it('shows empty and error states', async () => {
    mockFetch.mockImplementationOnce(() => json({ items: [], total: 0, page: 1, pageSize: 25, canExport: false }))
    const { unmount } = wrap(<ActivityLogPage />)
    expect(await screen.findByText('No activity matches these filters.')).toBeInTheDocument()
    unmount()
    mockFetch.mockImplementationOnce(() => Promise.reject(new Error('x')))
    wrap(<ActivityLogPage />)
    expect(await screen.findByRole('alert')).toHaveTextContent(/Could not load/)
  })
})
