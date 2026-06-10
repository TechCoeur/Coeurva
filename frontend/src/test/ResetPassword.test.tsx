/**
 * Feature: Password Reset
 * Scenario: User completes password reset
 * Scenario: Expired reset link
 */
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { ResetPasswordPage } from '../pages/ResetPasswordPage'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────
const { mockGetSession, mockUpdateUser, mockSignOut, mockNavigate } = vi.hoisted(() => ({
  mockGetSession:  vi.fn(),
  mockUpdateUser:  vi.fn(),
  mockSignOut:     vi.fn(),
  mockNavigate:    vi.fn(),
}))

vi.mock('../lib/supabase', () => ({
  supabase: {
    auth: {
      getSession: mockGetSession,
      updateUser: mockUpdateUser,
      signOut:    mockSignOut,
    },
  },
}))

vi.mock('react-router-dom', async () => {
  const actual = await vi.importActual<typeof import('react-router-dom')>('react-router-dom')
  return { ...actual, useNavigate: () => mockNavigate }
})

function renderPage() {
  return render(
    <MemoryRouter>
      <ResetPasswordPage />
    </MemoryRouter>
  )
}

// ── Scenario: User completes password reset ───────────────────────────────────
describe('Scenario: User completes password reset', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockGetSession.mockResolvedValue({ data: { session: { user: { id: 'uid-1' } } } })
    mockUpdateUser.mockResolvedValue({ error: null })
    mockSignOut.mockResolvedValue({})
  })

  it('Given I have a valid reset session — shows the set new password form', async () => {
    renderPage()
    await waitFor(() =>
      expect(screen.getByText('Set new password')).toBeInTheDocument()
    )
    expect(screen.getByLabelText('New password')).toBeInTheDocument()
    expect(screen.getByLabelText('Confirm password')).toBeInTheDocument()
  })

  it('When I enter and confirm a valid password — Then calls updateUser with new password', async () => {
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'NewPass1!')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'NewPass1!')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() =>
      expect(mockUpdateUser).toHaveBeenCalledWith({ password: 'NewPass1!' })
    )
  })

  it('Then all existing sessions are invalidated via signOut scope:others', async () => {
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'NewPass1!')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'NewPass1!')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() =>
      expect(mockSignOut).toHaveBeenCalledWith({ scope: 'others' })
    )
  })

  it('Then I am redirected to /login?message=password-updated', async () => {
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'NewPass1!')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'NewPass1!')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() =>
      expect(mockNavigate).toHaveBeenCalledWith(
        '/login?message=password-updated',
        expect.objectContaining({ replace: true })
      )
    )
  })

  // ── Zod validation ──────────────────────────────────────────────────────────

  it('Rejects a password shorter than 8 characters', async () => {
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'Short1!')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'Short1!')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() =>
      expect(screen.getByText(/at least 8 characters/i)).toBeInTheDocument()
    )
    expect(mockUpdateUser).not.toHaveBeenCalled()
  })

  it('Rejects a password with no number', async () => {
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'NoNumber!')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'NoNumber!')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() =>
      expect(screen.getByText(/must contain a number/i)).toBeInTheDocument()
    )
    expect(mockUpdateUser).not.toHaveBeenCalled()
  })

  it('Rejects a password with no special character', async () => {
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'NoSpecial1')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'NoSpecial1')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() =>
      expect(screen.getByText(/must contain a special character/i)).toBeInTheDocument()
    )
    expect(mockUpdateUser).not.toHaveBeenCalled()
  })

  it('Rejects mismatched passwords', async () => {
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'NewPass1!')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'Different1!')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() =>
      expect(screen.getByText(/do not match/i)).toBeInTheDocument()
    )
    expect(mockUpdateUser).not.toHaveBeenCalled()
  })
})

// ── Scenario: Expired reset link ──────────────────────────────────────────────
describe('Scenario: Expired reset link', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockGetSession.mockResolvedValue({ data: { session: { user: { id: 'uid-1' } } } })
    mockSignOut.mockResolvedValue({})
  })

  it('Given the link has expired — When I submit — Then shows "This reset link has expired"', async () => {
    mockUpdateUser.mockResolvedValue({ error: { message: 'Token has expired or is invalid' } })
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'NewPass1!')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'NewPass1!')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() =>
      expect(screen.getByText(/reset link has expired/i)).toBeInTheDocument()
    )
  })

  it('Shows a link back to /forgot-password on the expired screen', async () => {
    mockUpdateUser.mockResolvedValue({ error: { message: 'Token has expired or is invalid' } })
    renderPage()
    await waitFor(() => screen.getByLabelText('New password'))

    await userEvent.type(screen.getByLabelText('New password'),     'NewPass1!')
    await userEvent.type(screen.getByLabelText('Confirm password'), 'NewPass1!')
    await userEvent.click(screen.getByRole('button', { name: 'Update password' }))

    await waitFor(() => screen.getByText(/reset link has expired/i))

    expect(screen.getByRole('link', { name: /request a new link/i }))
      .toHaveAttribute('href', '/forgot-password')
  })
})
