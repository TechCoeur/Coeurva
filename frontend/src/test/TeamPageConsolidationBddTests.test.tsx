/**
 * Feature: CRVA-92 — single Team page
 *
 * Scenario 1 — Sidebar "Team & Roles" links to /settings/team and is active there
 * Scenario 2 — The generic "Settings" item is not highlighted on /settings/team
 * Scenario 3 — /team redirects to /settings/team
 * Scenario 4 — No static demo team data remains in the source tree
 */
import { render, screen } from '@testing-library/react'
import { MemoryRouter, Navigate, Route, Routes } from 'react-router-dom'
import { readdirSync, readFileSync, statSync } from 'node:fs'
import { join } from 'node:path'
import { describe, expect, it, vi } from 'vitest'
import { Sidebar } from '../components/layout/Sidebar'

vi.mock('../lib/supabase', () => ({ supabase: { auth: { signOut: vi.fn() } } }))

function walk(dir: string): string[] {
  return readdirSync(dir).flatMap(f => {
    const p = join(dir, f)
    return statSync(p).isDirectory() ? walk(p) : [p]
  })
}

describe('CRVA-92 Team page consolidation', () => {
  it('sidebar item links to /settings/team and is active there', () => {
    render(
      <MemoryRouter initialEntries={['/settings/team']}>
        <Sidebar />
      </MemoryRouter>
    )
    const team = screen.getByRole('link', { name: /team & roles/i })
    expect(team).toHaveAttribute('href', '/settings/team')
    expect(team.className).toContain('active')
  })

  it('does not highlight the generic Settings item on /settings/team', () => {
    render(
      <MemoryRouter initialEntries={['/settings/team']}>
        <Sidebar />
      </MemoryRouter>
    )
    const settings = screen.getByRole('link', { name: /^settings$/i })
    expect(settings.className).not.toContain('active')
  })

  it('redirects /team to /settings/team', () => {
    render(
      <MemoryRouter initialEntries={['/team']}>
        <Routes>
          <Route path="/team" element={<Navigate to="/settings/team" replace />} />
          <Route path="/settings/team" element={<div>live team page</div>} />
        </Routes>
      </MemoryRouter>
    )
    expect(screen.getByText('live team page')).toBeInTheDocument()
  })

  it('App.tsx wires the /team redirect and has no TeamPage import', () => {
    const app = readFileSync(join(__dirname, '..', 'App.tsx'), 'utf8')
    expect(app).toMatch(/path="\/team"\s+element=\{<Navigate to="\/settings\/team" replace \/>\}/)
    expect(app).not.toMatch(/TeamPage/)
  })

  it('contains no static demo team data', () => {
    const files = walk(join(__dirname, '..')).filter(f => /\.(tsx?|css)$/.test(f) && !f.includes('/test/'))
    const offenders = files.filter(f => /jeanne@techcoeur\.com|Dev API/.test(readFileSync(f, 'utf8')))
    expect(offenders).toEqual([])
  })
})
