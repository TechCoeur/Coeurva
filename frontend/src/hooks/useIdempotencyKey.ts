import { useCallback, useRef } from 'react'

/**
 * Client-generated Idempotency-Key for create calls (CRVA-87).
 *
 * `keyFor(payload)` returns the same key while the payload is unchanged, so a double-click or a
 * retry after a timeout reuses it and the server creates one record. Editing the form yields a
 * new key (the server rejects a key reused with a different payload). Call `reset()` once the
 * request has succeeded so the next submission gets a fresh key.
 */
export function useIdempotencyKey() {
  const current = useRef<{ key: string; fingerprint: string } | null>(null)

  const keyFor = useCallback((payload: unknown) => {
    const fingerprint = JSON.stringify(payload)
    if (!current.current || current.current.fingerprint !== fingerprint) {
      current.current = { key: crypto.randomUUID(), fingerprint }
    }
    return current.current.key
  }, [])

  const reset = useCallback(() => {
    current.current = null
  }, [])

  return { keyFor, reset }
}

export const idempotencyHeaders = (key: string) => ({ headers: { 'Idempotency-Key': key } })
