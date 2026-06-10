/**
 * Feature: Password Reset
 * Scenario: User requests a password reset
 */
import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { ForgotPasswordPage } from '../pages/ForgotPasswordPage'

// ── Mock Supabase (hoisted so vi.mock factory can reference them) ──────────────
const { mockResetPasswordForEmail } = vi.hoisted(() => ({
  mockResetPasswordForEmail: vi.fn(),
}))

vi.mock('../lib/supabase', () => ({
  supabase: {
    auth: {
      resetPasswordForEmail: mockResetPasswordForEmail,
    },
  },
}))

function renderPage() {
  return render(
    <MemoryRouter>
      <ForgotPasswordPage />
    </MemoryRouter>
  )
}

describe('Scenario: User requests a password reset', () => {
  beforeEach(() => vi.clearAllMocks())

  it('Given I am on the login page — shows the forgot password form', () => {
    renderPage()
    expect(screen.getByText('Reset your password')).toBeInTheDocument()
    expect(screen.getByPlaceholderText('you@company.com')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Send reset link' })).toBeInTheDocument()
  })

  it('When I enter my registered email and submit — Then shows "Check your inbox"', async () => {
    mockResetPasswordForEmail.mockResolvedValue({ error: null })
    renderPage()

    await userEvent.type(screen.getByPlaceholderText('you@company.com'), 'jqboon@techcoeur.com')
    await userEvent.click(screen.getByRole('button', { name: 'Send reset link' }))

    await waitFor(() =>
      expect(screen.getByText('Check your inbox')).toBeInTheDocument()
    )
    expect(screen.getByText(/reset link/i)).toBeInTheDocument()
  })

  it('Calls Supabase resetPasswordForEmail with the correct redirectTo URL', async () => {
    mockResetPasswordForEmail.mockResolvedValue({ error: null })
    renderPage()

    await userEvent.type(screen.getByPlaceholderText('you@company.com'), 'jqboon@techcoeur.com')
    await userEvent.click(screen.getByRole('button', { name: 'Send reset link' }))

    await waitFor(() =>
      expect(mockResetPasswordForEmail).toHaveBeenCalledWith(
        'jqboon@techcoeur.com',
        expect.objectContaining({ redirectTo: expect.stringContaining('/reset-password') })
      )
    )
  })

  it('Still shows success even when the email is not registered (no enumeration)', async () => {
    mockResetPasswordForEmail.mockRejectedValue(new Error('User not found'))
    renderPage()

    await userEvent.type(screen.getByPlaceholderText('you@company.com'), 'ghost@example.com')
    await userEvent.click(screen.getByRole('button', { name: 'Send reset link' }))

    await waitFor(() =>
      expect(screen.getByText('Check your inbox')).toBeInTheDocument()
    )
  })

  it('Shows an error only for genuine network failures', async () => {
    mockResetPasswordForEmail.mockRejectedValue(new Error('Network request failed'))
    renderPage()

    await userEvent.type(screen.getByPlaceholderText('you@company.com'), 'jqboon@techcoeur.com')
    await userEvent.click(screen.getByRole('button', { name: 'Send reset link' }))

    await waitFor(() =>
      expect(screen.getByRole('alert')).toHaveTextContent('Network request failed')
    )
  })
})
