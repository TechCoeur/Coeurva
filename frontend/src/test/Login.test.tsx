/**
 * Feature: Password Reset
 * Scenario: Login page shows success banner after password update
 */
import { render, screen } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach } from 'vitest'
import { LoginPage } from '../pages/LoginPage'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────
const { mockGetSession, mockSignInWithOAuth } = vi.hoisted(() => ({
  mockGetSession:      vi.fn(),
  mockSignInWithOAuth: vi.fn(),
}))

vi.mock('../lib/supabase', () => ({
  supabase: {
    auth: {
      getSession:      mockGetSession,
      signInWithOAuth: mockSignInWithOAuth,
    },
  },
}))

function renderWithQuery(search: string) {
  return render(
    <MemoryRouter initialEntries={[`/login${search}`]}>
      <Routes>
        <Route path="/login" element={<LoginPage />} />
      </Routes>
    </MemoryRouter>
  )
}

describe('Scenario: Redirect to login after password reset', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockGetSession.mockResolvedValue({ data: { session: null } })
  })

  it('Shows "Password updated successfully" banner when ?message=password-updated', async () => {
    renderWithQuery('?message=password-updated')
    expect(
      await screen.findByText(/password updated successfully/i)
    ).toBeInTheDocument()
  })

  it('Does not show the banner without the query param', async () => {
    renderWithQuery('')
    await screen.findByText('Welcome back')
    expect(
      screen.queryByText(/password updated successfully/i)
    ).not.toBeInTheDocument()
  })

  it('Shows the "Forgot password?" link pointing to /forgot-password', async () => {
    renderWithQuery('')
    await screen.findByText('Welcome back')
    expect(screen.getByRole('link', { name: /forgot password/i }))
      .toHaveAttribute('href', '/forgot-password')
  })
})
