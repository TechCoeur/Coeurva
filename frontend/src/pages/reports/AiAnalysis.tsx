import { useCallback, useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { streamAsk, type AiCitation, type AiEvent } from '../../services/aiStream'
import { usePermissions } from '../../hooks/usePermissions'

interface Status { available: boolean; code: string; message: string; consentGiven: boolean; disclaimer: string }
interface Turn {
  question: string
  answer: string
  citations: AiCitation[]
  done: boolean
  error: { message: string; retryable: boolean } | null
  usageId?: string
  rating?: 1 | -1
}

const SUGGESTIONS = [
  'What was my net income last month?',
  'What drove the expense increase this quarter?',
  'How much is overdue and how old is it?',
  'Who are my top clients this year?',
]

export function AiAnalysisPage() {
  const { can } = usePermissions()
  const isOwner = can('manage:tax') // owner-only capability
  const [status, setStatus] = useState<Status | null>(null)
  const [loadError, setLoadError] = useState(false)
  const [turns, setTurns] = useState<Turn[]>([])
  const [input, setInput] = useState('')
  const [busy, setBusy] = useState(false)
  const abortRef = useRef<AbortController | null>(null)

  const loadStatus = useCallback(() => {
    setLoadError(false)
    apiClient.get<Status>('/api/ai/status').then(r => setStatus(r.data)).catch(() => setLoadError(true))
  }, [])
  useEffect(() => { loadStatus(); return () => abortRef.current?.abort() }, [loadStatus])

  async function setConsent(granted: boolean) {
    await apiClient.post('/api/ai/consent', { granted })
    loadStatus()
  }

  const update = (idx: number, fn: (t: Turn) => Turn) => setTurns(ts => ts.map((t, i) => (i === idx ? fn(t) : t)))

  async function ask(question: string, retryIndex?: number) {
    const q = question.trim()
    if (!q || busy) return
    const idx = retryIndex ?? turns.length
    setBusy(true)
    setInput('')
    const fresh: Turn = { question: q, answer: '', citations: [], done: false, error: null }
    setTurns(ts => (retryIndex === undefined ? [...ts, fresh] : ts.map((t, i) => (i === retryIndex ? fresh : t))))
    abortRef.current = new AbortController()

    const onEvent = (e: AiEvent) => {
      if (e.type === 'source') update(idx, t => ({ ...t, citations: [...t.citations, e.citation] }))
      else if (e.type === 'delta') update(idx, t => ({ ...t, answer: t.answer + e.text }))
      else if (e.type === 'done') update(idx, t => ({ ...t, done: true, usageId: e.usageId, citations: e.citations }))
      else if (e.type === 'error') update(idx, t => ({ ...t, answer: '', error: { message: e.message, retryable: e.retryable } }))
      else if (e.type === 'blocked') { update(idx, t => ({ ...t, error: { message: e.message, retryable: false } })); loadStatus() }
    }
    try {
      await streamAsk(q, onEvent, abortRef.current.signal)
    } catch {
      update(idx, t => ({ ...t, answer: '', error: { message: "I couldn't reach the assistant. Please try again.", retryable: true } }))
    } finally {
      setBusy(false)
    }
  }

  async function rate(idx: number, rating: 1 | -1) {
    const t = turns[idx]
    if (!t.usageId || t.rating) return
    update(idx, x => ({ ...x, rating }))
    await apiClient.post('/api/ai/feedback', { usageId: t.usageId, rating }).catch(() => undefined)
  }

  const header = (
    <div className="page-header">
      <div>
        <div className="page-title">AI Analysis</div>
        <div className="page-subtitle">Ask questions about your own financials · Powered by Claude</div>
      </div>
    </div>
  )

  if (loadError) {
    return (
      <AppShell title="AI Analysis" subtitle="Ask questions about your financials">
        {header}
        <div className="alert alert-danger" role="alert">
          Could not load AI Analysis. <button className="btn btn-ghost btn-sm" onClick={loadStatus}>Retry</button>
        </div>
      </AppShell>
    )
  }
  if (!status) {
    return <AppShell title="AI Analysis" subtitle="Ask questions about your financials">{header}<div aria-busy="true">Loading…</div></AppShell>
  }

  if (status.code === 'upgrade_required') {
    return (
      <AppShell title="AI Analysis" subtitle="Ask questions about your financials">
        {header}
        <div className="card" style={{ textAlign: 'center', padding: 32 }}>
          <div className="card-title">AI Analysis is a Pro feature</div>
          <p style={{ color: 'var(--muted)', fontSize: 13 }}>{status.message}</p>
          <Link className="btn btn-primary" to="/settings">Upgrade to Pro</Link>
        </div>
      </AppShell>
    )
  }

  if (status.code === 'consent_required') {
    return (
      <AppShell title="AI Analysis" subtitle="Ask questions about your financials">
        {header}
        <div className="card" style={{ padding: 24 }}>
          <div className="card-title">Before you start</div>
          <p style={{ fontSize: 13 }}>
            To answer your questions, Coeurva sends <strong>summarised figures</strong> from your books (totals, periods, anonymised client rankings) to
            Anthropic, the AI provider. Client names, contact details, TINs, bank details and invoice descriptions are never sent.
            Answers are AI-generated — verify them before making financial, tax or legal decisions.
          </p>
          {isOwner
            ? <button className="btn btn-primary" onClick={() => setConsent(true)}>I agree — enable AI Analysis</button>
            : <p style={{ color: 'var(--muted)', fontSize: 13 }}>{status.message}</p>}
        </div>
      </AppShell>
    )
  }

  const blocked = !status.available && !['rate_limited', 'budget_exceeded'].includes(status.code)
  if (blocked) {
    return (
      <AppShell title="AI Analysis" subtitle="Ask questions about your financials">
        {header}
        <div className="card" style={{ padding: 24 }} role="status">{status.message}</div>
      </AppShell>
    )
  }

  return (
    <AppShell title="AI Analysis" subtitle="Ask questions about your financials">
      {header}
      {!status.available && <div className="alert alert-warning" role="status" style={{ marginBottom: 12 }}>{status.message}</div>}

      <div className="card" style={{ marginBottom: 12 }}>
        {turns.length === 0 && (
          <div>
            <div style={{ color: 'var(--muted)', fontSize: 13, marginBottom: 8 }}>Try asking:</div>
            <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
              {SUGGESTIONS.map(s => (
                <button key={s} className="btn btn-ghost btn-sm" disabled={busy || !status.available} onClick={() => ask(s)}>{s}</button>
              ))}
            </div>
          </div>
        )}

        {turns.map((t, i) => (
          <div key={i} style={{ marginBottom: 16 }}>
            <div style={{ fontWeight: 600 }}>{t.question}</div>
            {!t.done && !t.error && <div aria-busy="true" style={{ color: 'var(--muted)', fontSize: 13 }}>Looking at your figures…</div>}
            {t.answer && <div style={{ whiteSpace: 'pre-wrap', fontSize: 14, marginTop: 6 }}>{t.answer}</div>}
            {t.error && (
              <div className="alert alert-danger" role="alert" style={{ marginTop: 6 }}>
                {t.error.message}{' '}
                {t.error.retryable && <button className="btn btn-ghost btn-sm" onClick={() => ask(t.question, i)}>Try again</button>}
              </div>
            )}
            {t.done && (
              <>
                {t.citations.length > 0 && (
                  <div style={{ fontSize: 12, marginTop: 6 }}>
                    Based on:{' '}
                    {t.citations.map((c, j) => (
                      <span key={j}>{j > 0 && ', '}{c.link ? <Link to={c.link}>{c.report}</Link> : c.report} ({c.period})</span>
                    ))}
                  </div>
                )}
                <div style={{ fontSize: 11, color: 'var(--muted)', marginTop: 4 }}>{status.disclaimer}</div>
                <div style={{ marginTop: 4 }}>
                  <button className="btn btn-ghost btn-sm" aria-label="Helpful" aria-pressed={t.rating === 1} onClick={() => rate(i, 1)}>👍</button>
                  <button className="btn btn-ghost btn-sm" aria-label="Not helpful" aria-pressed={t.rating === -1} onClick={() => rate(i, -1)}>👎</button>
                </div>
              </>
            )}
          </div>
        ))}
      </div>

      <form onSubmit={e => { e.preventDefault(); void ask(input) }} style={{ display: 'flex', gap: 8 }}>
        <input
          className="form-input"
          style={{ flex: 1 }}
          aria-label="Ask a question"
          placeholder="e.g. What was my net income last month?"
          maxLength={1000}
          value={input}
          onChange={e => setInput(e.target.value)}
          disabled={busy || !status.available}
        />
        <button className="btn btn-primary" type="submit" disabled={busy || !status.available || !input.trim()}>Ask</button>
      </form>

      {isOwner && (
        <div style={{ marginTop: 16, fontSize: 12 }}>
          <button className="btn btn-ghost btn-sm" onClick={() => setConsent(false)}>Turn off AI Analysis for my business</button>
        </div>
      )}
    </AppShell>
  )
}
