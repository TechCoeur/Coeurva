/**
 * Feature: Business Profile Management
 *
 * Scenario 1 — Owner updates business profile fields
 *   Given I am logged in as a tenant Owner
 *   When I navigate to Settings > Business Profile, update fields, and click Save
 *   Then the profile is saved with a confirmation toast
 *   And the updated business name appears in the top navigation
 *
 * Scenario 2 — Owner uploads a business logo
 *   Given I am on the Business Profile settings page
 *   When I upload a PNG or JPG image under 2MB
 *   Then the logo is stored in Supabase Storage
 *   And the logo appears on all subsequently generated invoices and PDFs
 *
 * Scenario 3 — Logo upload rejected for oversized file
 *   Given I am on the Business Profile page
 *   When I upload an image larger than 2MB
 *   Then "Logo must be under 2MB" is shown
 *   And the previous logo is unchanged
 */

import { act, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { MemoryRouter, Route, Routes } from 'react-router-dom'
import { vi, describe, it, expect, beforeEach, afterEach } from 'vitest'
import { ProfileSettingsPage } from '../pages/settings/Profile'
import { ToastProvider } from '../contexts/ToastContext'

// ── Hoisted mocks ─────────────────────────────────────────────────────────────

const { mockGetSession, mockUseTenant } = vi.hoisted(() => ({
  mockGetSession: vi.fn(),
  mockUseTenant:  vi.fn(),
}))

vi.mock('../components/settings/TaxProfileCard', () => ({ TaxProfileCard: () => null }))
vi.mock('../hooks/usePermissions', () => ({ usePermissions: () => ({ can: () => false, role: 'owner' }) }))
vi.mock('../lib/supabase', () => ({
  supabase: { auth: { getSession: mockGetSession } },
}))

vi.mock('../hooks/useTenant', () => ({
  useTenant: mockUseTenant,
}))

// AppShell uses Sidebar which imports supabase for sign-out — mock it too
vi.mock('../components/layout/AppShell', () => ({
  AppShell: ({ children }: { children: React.ReactNode }) => <div>{children}</div>,
}))

const SESSION = {
  data: {
    session: {
      access_token: 'test-jwt',
      user: { id: 'owner-uuid', email: 'owner@test.com' },
    },
  },
}

const TENANT = {
  id:              '11111111-0000-0000-0000-000000000001',
  slug:            'test-co',
  name:            'Test Co',
  logoUrl:         null,
  defaultCurrency: 'PHP',
}

const PROFILE_RESPONSE = {
  businessName:    'Test Co',
  tin:             '123-456-789',
  address:         '1 Main St',
  phone:           '+63 2 8000 0000',
  email:           'billing@test.co',
  defaultCurrency: 'PHP',
  logoUrl:         null,
  timezone:        'Asia/Manila',
}

function renderPage() {
  return render(
    <MemoryRouter initialEntries={['/settings']}>
      <ToastProvider>
        <Routes>
          <Route path="/settings" element={<ProfileSettingsPage />} />
        </Routes>
      </ToastProvider>
    </MemoryRouter>
  )
}

// ── Tests ─────────────────────────────────────────────────────────────────────

describe('Feature: Business Profile Management', () => {
  let mockSetTenant: ReturnType<typeof vi.fn>
  let fetchSpy: ReturnType<typeof vi.spyOn>

  beforeEach(() => {
    vi.clearAllMocks()
    mockGetSession.mockResolvedValue(SESSION)

    mockSetTenant = vi.fn()
    mockUseTenant.mockReturnValue({
      tenant:    TENANT,
      loading:   false,
      refresh:   vi.fn(),
      setTenant: mockSetTenant,
    })

    // Default fetch: GET profile returns data, PATCH returns 204
    fetchSpy = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const url = input.toString()
      if (url.includes('/api/settings/profile') && !fetchSpy) {
        return new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 })
      }
      if (url.includes('/api/settings/profile')) {
        // Distinguish GET vs PATCH by checking how mock was configured per-test
        return new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 })
      }
      return new Response('{}', { status: 200 })
    })
  })

  afterEach(() => {
    vi.restoreAllMocks()
  })

  // ── Scenario 1: Owner updates business profile fields ─────────────────────

  describe('Scenario 1: Owner updates business profile fields', () => {
    it('renders all profile form fields', async () => {
      renderPage()

      expect(await screen.findByPlaceholderText(/TechCoeur HQ/i)).toBeInTheDocument()
      expect(screen.getByPlaceholderText(/123-456-789-000/i)).toBeInTheDocument()
      expect(screen.getByPlaceholderText(/Unit\/Floor/i)).toBeInTheDocument()
      expect(screen.getByPlaceholderText(/\+63/i)).toBeInTheDocument()
      expect(screen.getByPlaceholderText(/billing@/i)).toBeInTheDocument()
      expect(screen.getByRole('combobox')).toBeInTheDocument()
    })

    it('pre-populates form fields from the API on mount', async () => {
      fetchSpy.mockResolvedValue(
        new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 })
      )

      renderPage()

      // Business name field is populated from the API response
      const nameInput = await screen.findByPlaceholderText(/TechCoeur HQ/i)
      await waitFor(() => {
        expect((nameInput as HTMLInputElement).value).toBe('Test Co')
      })
    })

    it('shows a success toast after saving the profile', async () => {
      const user = userEvent.setup()

      // GET profile → 200, PATCH profile → 204 (jsdom Response rejects 204; use raw object)
      fetchSpy
        .mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))
        .mockResolvedValueOnce({ ok: true, status: 204, json: async () => ({}) } as unknown as Response)

      renderPage()

      const nameInput = await screen.findByPlaceholderText(/TechCoeur HQ/i)
      await user.clear(nameInput)
      await user.type(nameInput, 'Updated Business Name')

      await user.click(screen.getByRole('button', { name: /save changes/i }))

      expect(await screen.findByText(/profile saved/i)).toBeInTheDocument()
    })

    it('calls setTenant with the new business name after a successful save', async () => {
      const user = userEvent.setup()

      fetchSpy
        .mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))
        .mockResolvedValueOnce({ ok: true, status: 204, json: async () => ({}) } as unknown as Response)

      renderPage()

      const nameInput = await screen.findByPlaceholderText(/TechCoeur HQ/i)
      await user.clear(nameInput)
      await user.type(nameInput, 'New Name')

      await user.click(screen.getByRole('button', { name: /save changes/i }))

      await waitFor(() => {
        expect(mockSetTenant).toHaveBeenCalledWith(
          expect.objectContaining({ name: 'New Name' })
        )
      })
    })

    it('shows an error toast when the PATCH returns an error', async () => {
      const user = userEvent.setup()

      fetchSpy
        .mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))
        .mockResolvedValueOnce(
          new Response(JSON.stringify({ errors: { businessName: ['Name is taken'] } }), { status: 422 })
        )

      renderPage()

      const nameInput = await screen.findByPlaceholderText(/TechCoeur HQ/i)
      await user.clear(nameInput)
      await user.type(nameInput, 'Conflict Name')
      await user.click(screen.getByRole('button', { name: /save changes/i }))

      expect(await screen.findByText(/name is taken/i)).toBeInTheDocument()
    })

    it('rejects empty business name with an inline validation error', async () => {
      const user = userEvent.setup()

      fetchSpy.mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))

      renderPage()

      const nameInput = await screen.findByPlaceholderText(/TechCoeur HQ/i)
      await user.clear(nameInput)
      await user.click(screen.getByRole('button', { name: /save changes/i }))

      expect(await screen.findByText(/business name is required/i)).toBeInTheDocument()
    })
  })

  // ── Scenario 2: Owner uploads a business logo ─────────────────────────────

  describe('Scenario 2: Owner uploads a business logo', () => {
    it('shows the upload area with instructions', async () => {
      renderPage()

      expect(await screen.findByText(/click to upload/i)).toBeInTheDocument()
      expect(screen.getByText(/PNG or JPEG/i)).toBeInTheDocument()
    })

    it('accepts a PNG under 2MB and calls the logo upload endpoint', async () => {
      const user = userEvent.setup()

      fetchSpy
        .mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))
        .mockResolvedValueOnce(
          new Response(JSON.stringify({ logoUrl: 'https://cdn.example/logo.png' }), { status: 200 })
        )

      renderPage()

      await screen.findByText(/click to upload/i)

      const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement
      const file = new File([new Uint8Array(512 * 1024)], 'logo.png', { type: 'image/png' })

      await act(async () => {
        await user.upload(fileInput, file)
      })

      await waitFor(() => {
        const logoCall = fetchSpy.mock.calls.find(
          ([url]) => url.toString().includes('/api/settings/logo')
        )
        expect(logoCall).toBeDefined()
      })
    })

    it('accepts a JPEG under 2MB', async () => {
      const user = userEvent.setup()

      fetchSpy
        .mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))
        .mockResolvedValueOnce(
          new Response(JSON.stringify({ logoUrl: 'https://cdn.example/logo.jpg' }), { status: 200 })
        )

      renderPage()

      await screen.findByText(/click to upload/i)

      const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement
      const file = new File([new Uint8Array(1024 * 1024)], 'logo.jpg', { type: 'image/jpeg' })

      await act(async () => {
        await user.upload(fileInput, file)
      })

      await waitFor(() => {
        const logoCall = fetchSpy.mock.calls.find(
          ([url]) => url.toString().includes('/api/settings/logo')
        )
        expect(logoCall).toBeDefined()
      })
    })

    it('shows a success toast after a successful logo upload', async () => {
      const user = userEvent.setup()

      fetchSpy
        .mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))
        .mockResolvedValueOnce(
          new Response(JSON.stringify({ logoUrl: 'https://cdn.example/logo.png' }), { status: 200 })
        )

      renderPage()

      await screen.findByText(/click to upload/i)

      const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement
      const file = new File([new Uint8Array(100 * 1024)], 'logo.png', { type: 'image/png' })

      await act(async () => {
        await user.upload(fileInput, file)
      })

      expect(await screen.findByText(/logo updated/i)).toBeInTheDocument()
    })

    it('calls setTenant with the new logoUrl after upload', async () => {
      const user = userEvent.setup()
      const newLogoUrl = 'https://cdn.example/new-logo.png'

      fetchSpy
        .mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))
        .mockResolvedValueOnce(
          new Response(JSON.stringify({ logoUrl: newLogoUrl }), { status: 200 })
        )

      renderPage()

      await screen.findByText(/click to upload/i)

      const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement
      const file = new File([new Uint8Array(100 * 1024)], 'logo.png', { type: 'image/png' })

      await act(async () => {
        await user.upload(fileInput, file)
      })

      await waitFor(() => {
        expect(mockSetTenant).toHaveBeenCalledWith(
          expect.objectContaining({ logoUrl: newLogoUrl })
        )
      })
    })
  })

  // ── Scenario 3: Logo upload rejected for oversized file ───────────────────

  describe('Scenario 3: Logo upload rejected for oversized file', () => {
    it('shows "Logo must be under 2MB" when the file exceeds the limit', async () => {
      const user = userEvent.setup()

      fetchSpy.mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))

      renderPage()

      await screen.findByText(/click to upload/i)

      const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement
      // 2MB + 1 byte — just over the limit
      const oversized = new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'big.png', {
        type: 'image/png',
      })

      await act(async () => {
        await user.upload(fileInput, oversized)
      })

      expect(await screen.findByText(/logo must be under 2mb/i)).toBeInTheDocument()
    })

    it('does not call the upload endpoint when the file is oversized', async () => {
      const user = userEvent.setup()

      fetchSpy.mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))

      renderPage()

      await screen.findByText(/click to upload/i)

      const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement
      const oversized = new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'big.png', {
        type: 'image/png',
      })

      await act(async () => {
        await user.upload(fileInput, oversized)
      })

      // The upload endpoint must never be called — previous logo is unchanged
      const logoUploadCalled = fetchSpy.mock.calls.some(([url]) =>
        url.toString().includes('/api/settings/logo')
      )
      expect(logoUploadCalled).toBe(false)
    })

    it('preserves the existing logo preview when the oversized upload is rejected', async () => {
      // Given: the tenant already has a logo
      mockUseTenant.mockReturnValue({
        tenant:    { ...TENANT, logoUrl: 'https://cdn.example/old-logo.png' },
        loading:   false,
        refresh:   vi.fn(),
        setTenant: mockSetTenant,
      })

      const user = userEvent.setup()

      fetchSpy.mockResolvedValueOnce(
        new Response(JSON.stringify({ ...PROFILE_RESPONSE, logoUrl: 'https://cdn.example/old-logo.png' }), {
          status: 200,
        })
      )

      renderPage()

      await screen.findByText(/click to upload/i)

      const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement
      const oversized = new File([new Uint8Array(3 * 1024 * 1024)], 'too-big.png', {
        type: 'image/png',
      })

      await act(async () => {
        await user.upload(fileInput, oversized)
      })

      // The existing logo img is still present (not replaced)
      await waitFor(() => {
        const logoImg = document.querySelector('img[alt="Business logo"]') as HTMLImageElement | null
        expect(logoImg).not.toBeNull()
        expect(logoImg?.src).not.toBe('')
      })
    })

    it('rejects files with an unsupported type (e.g. GIF) with a clear message', async () => {
      // applyAccept:false bypasses the browser's accept-attribute filter so our JS
      // validation runs (this is what we actually want to test).
      const user = userEvent.setup({ applyAccept: false })

      fetchSpy.mockResolvedValueOnce(new Response(JSON.stringify(PROFILE_RESPONSE), { status: 200 }))

      renderPage()

      await screen.findByText(/click to upload/i)

      const fileInput = document.querySelector('input[type="file"]') as HTMLInputElement
      const gif = new File([new Uint8Array(100 * 1024)], 'anim.gif', { type: 'image/gif' })

      await act(async () => {
        await user.upload(fileInput, gif)
      })

      expect(await screen.findByText(/logo must be a jpeg or png/i)).toBeInTheDocument()
    })
  })
})
