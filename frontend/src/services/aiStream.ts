import { supabase } from '../lib/supabase'
import { useSubAccountStore } from '../stores/subAccountStore'

export interface AiCitation { report: string; period: string; link: string | null }
export type AiEvent =
  | { type: 'status'; state: string }
  | { type: 'source'; citation: AiCitation }
  | { type: 'delta'; text: string }
  | { type: 'done'; usageId: string; citations: AiCitation[]; disclaimer: string }
  | { type: 'error'; code: string; retryable: boolean; message: string }
  | { type: 'blocked'; code: string; message: string }

/** POSTs a question and reports Server-Sent Events as they arrive. The API key never reaches the browser; auth is the user's session. */
export async function streamAsk(question: string, onEvent: (e: AiEvent) => void, signal?: AbortSignal): Promise<void> {
  const { data: { session } } = await supabase.auth.getSession()
  const headers: Record<string, string> = { 'Content-Type': 'application/json' }
  if (session) headers.Authorization = `Bearer ${session.access_token}`
  try {
    const slug = JSON.parse(localStorage.getItem('coeurva_tenant') ?? 'null') as { slug?: string } | null
    if (slug?.slug) headers['X-Tenant-Slug'] = slug.slug
  } catch { /* ignore malformed cache */ }
  const sub = useSubAccountStore.getState().activeSubAccountId
  if (sub) headers['X-Sub-Account-ID'] = sub

  const res = await fetch(`${import.meta.env.VITE_API_URL ?? ''}/api/ai/ask`, {
    method: 'POST', headers, body: JSON.stringify({ question }), signal,
  })

  if (!res.ok || !res.body) {
    const body = await res.json().catch(() => ({} as { code?: string; message?: string }))
    onEvent({ type: 'blocked', code: body.code ?? 'error', message: body.message ?? 'AI Analysis is unavailable right now.' })
    return
  }

  const reader = res.body.getReader()
  const decoder = new TextDecoder()
  let buffer = ''
  for (;;) {
    const { value, done } = await reader.read()
    if (done) break
    buffer += decoder.decode(value, { stream: true })
    let idx: number
    while ((idx = buffer.indexOf('\n\n')) >= 0) {
      const frame = buffer.slice(0, idx)
      buffer = buffer.slice(idx + 2)
      const name = /^event: (.+)$/m.exec(frame)?.[1]
      const dataLine = /^data: (.+)$/m.exec(frame)?.[1]
      if (!name || !dataLine) continue
      const data = JSON.parse(dataLine)
      if (name === 'source') onEvent({ type: 'source', citation: data })
      else if (name === 'delta') onEvent({ type: 'delta', text: data.text })
      else if (name === 'status') onEvent({ type: 'status', state: data.state })
      else if (name === 'done') onEvent({ type: 'done', ...data })
      else if (name === 'error') onEvent({ type: 'error', ...data })
    }
  }
}
