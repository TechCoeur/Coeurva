/**
 * Feature: Session Inactivity Timeout
 *
 * Scenario: Session expires after 30 minutes of inactivity
 * Scenario: Warning shown 2 minutes before expiry
 * Scenario: Activity resets the inactivity timer
 * Scenario: Login page shows inactivity expiry banner
 */
import { act, render, screen, renderHook } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'
import { useInactivityTimer } from '../hooks/useInactivityTimer'
import { LoginPage } from '../pages/LoginPage'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────
const { mockSignOut, mockGetSession, mockNavigate } = vi.hoisted(() => ({
  mockSignOut:     vi.fn(),
  mockGetSession:  vi.fn(),
  mockNavigate:    vi.fn(),
}))

vi.mock('../lib/supabase', () => ({
  supabase: {
    auth: {
      signOut:    mockSignOut,
      getSession: mockGetSession,
    },
  },
}))

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>()
  return { ...actual, useNavigate: () => mockNavigate }
})

const MIN = 60_000

function renderHookInRouter() {
  return renderHook(() => useInactivityTimer(), {
    wrapper: ({ children }) => <MemoryRouter>{children}</MemoryRouter>,
  })
}

// ── Tests ─────────────────────────────────────────────────────────────────────

describe('Feature: Session Inactivity Timeout', () => {
  beforeEach(() => {
    vi.useFakeTimers()
    vi.clearAllMocks()
    mockSignOut.mockResolvedValue({})
    mockGetSession.mockResolvedValue({ data: { session: null } })
  })

  afterEach(() => {
    vi.useRealTimers()
  })

  // ── Scenario 1 ──────────────────────────────────────────────────────────────
  describe('Scenario: Session expires after 30 minutes of inactivity', () => {
    it('calls signOut after 30 minutes with no activity', async () => {
      renderHookInRouter()

      await act(async () => {
        vi.advanceTimersByTime(30 * MIN)
      })

      expect(mockSignOut).toHaveBeenCalledOnce()
    })

    it('redirects to /login?reason=inactivity after 30 minutes', async () => {
      renderHookInRouter()

      await act(async () => {
        vi.advanceTimersByTime(30 * MIN)
      })

      expect(mockNavigate).toHaveBeenCalledWith(
        '/login?reason=inactivity',
        { replace: true }
      )
    })

    it('does not sign out before 30 minutes have elapsed', async () => {
      renderHookInRouter()

      await act(async () => {
        vi.advanceTimersByTime(29 * MIN + 59_000)
      })

      expect(mockSignOut).not.toHaveBeenCalled()
    })
  })

  // ── Scenario 2 ──────────────────────────────────────────────────────────────
  describe('Scenario: Warning shown 2 minutes before expiry', () => {
    it('shows the warning modal at the 28-minute mark', async () => {
      const { result } = renderHookInRouter()

      expect(result.current.showWarning).toBe(false)

      await act(async () => {
        vi.advanceTimersByTime(28 * MIN)
      })

      expect(result.current.showWarning).toBe(true)
    })

    it('does not show warning before the 28-minute threshold', async () => {
      const { result } = renderHookInRouter()

      await act(async () => {
        vi.advanceTimersByTime(27 * MIN + 59_000)
      })

      expect(result.current.showWarning).toBe(false)
    })

    it('"Stay logged in" resets the timer and hides the warning', async () => {
      const { result } = renderHookInRouter()

      await act(async () => {
        vi.advanceTimersByTime(28 * MIN)
      })
      expect(result.current.showWarning).toBe(true)

      await act(async () => {
        result.current.stayLoggedIn()
      })
      expect(result.current.showWarning).toBe(false)

      // The new 30-min window restarts from here — signOut must not fire
      await act(async () => {
        vi.advanceTimersByTime(29 * MIN)
      })
      expect(mockSignOut).not.toHaveBeenCalled()
    })

    it('exposes warningThresholdMs of 2 minutes', () => {
      const { result } = renderHookInRouter()
      expect(result.current.warningThresholdMs).toBe(2 * MIN)
    })
  })

  // ── Scenario 3 ──────────────────────────────────────────────────────────────
  describe('Scenario: Activity resets the inactivity timer', () => {
    it('resets the timer on a click event so timeout does not fire at original 30 min', async () => {
      renderHookInRouter()

      // 25 minutes pass, then user clicks
      await act(async () => {
        vi.advanceTimersByTime(25 * MIN)
        document.dispatchEvent(new MouseEvent('click'))
      })

      // 29 minutes from click (54 total) — still within new window, no sign-out
      await act(async () => {
        vi.advanceTimersByTime(29 * MIN)
      })

      expect(mockSignOut).not.toHaveBeenCalled()
    })

    it('does sign out 30 minutes after the last activity', async () => {
      renderHookInRouter()

      await act(async () => {
        vi.advanceTimersByTime(25 * MIN)
        document.dispatchEvent(new MouseEvent('click'))
      })

      await act(async () => {
        vi.advanceTimersByTime(30 * MIN)
      })

      expect(mockSignOut).toHaveBeenCalledOnce()
    })

    it('resets on keydown events', async () => {
      renderHookInRouter()

      await act(async () => {
        vi.advanceTimersByTime(25 * MIN)
        document.dispatchEvent(new KeyboardEvent('keydown'))
      })

      await act(async () => {
        vi.advanceTimersByTime(29 * MIN)
      })

      expect(mockSignOut).not.toHaveBeenCalled()
    })
  })
})

// ── Login page banner ─────────────────────────────────────────────────────────

describe('Feature: Session Inactivity Timeout — Login page banner', () => {
  beforeEach(() => {
    vi.clearAllMocks()
    mockGetSession.mockResolvedValue({ data: { session: null } })
  })

  function renderLogin(search: string) {
    return render(
      <MemoryRouter initialEntries={[`/login${search}`]}>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
        </Routes>
      </MemoryRouter>
    )
  }

  it('shows the inactivity expiry banner when ?reason=inactivity is present', async () => {
    renderLogin('?reason=inactivity')
    expect(
      await screen.findByText(/your session expired due to inactivity/i)
    ).toBeInTheDocument()
  })

  it('does not show the inactivity banner without the query param', async () => {
    renderLogin('')
    await screen.findByText('Welcome back')
    expect(
      screen.queryByText(/your session expired due to inactivity/i)
    ).not.toBeInTheDocument()
  })
})
