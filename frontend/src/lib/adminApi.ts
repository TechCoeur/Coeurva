import type { Session } from '@supabase/supabase-js'

/** Authenticated fetch against /api/admin/* using the portal session. Throws on non-2xx so callers can show an error state. */
export async function adminFetch(session: Session, path: string, init?: RequestInit & { params?: Record<string, string | number | boolean | undefined | null> }) {
  const qs = new URLSearchParams()
  for (const [k, v] of Object.entries(init?.params ?? {})) if (v !== undefined && v !== null && v !== '') qs.set(k, String(v))
  const url = `${import.meta.env.VITE_API_URL}${path}${qs.size ? `?${qs}` : ''}`
  const res = await fetch(url, { ...init, headers: { ...(init?.body ? { 'Content-Type': 'application/json' } : {}), Authorization: `Bearer ${session.access_token}`, ...init?.headers } })
  if (!res.ok) throw Object.assign(new Error(`HTTP ${res.status}`), { status: res.status })
  return res
}
