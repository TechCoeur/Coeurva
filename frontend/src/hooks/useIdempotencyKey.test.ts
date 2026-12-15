import { renderHook } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { idempotencyHeaders, useIdempotencyKey } from './useIdempotencyKey'

describe('useIdempotencyKey (CRVA-87)', () => {
  it('reuses the key for an unchanged payload (double-click / retry)', () => {
    const { result } = renderHook(() => useIdempotencyKey())
    const a = result.current.keyFor({ amount: 100 })
    const b = result.current.keyFor({ amount: 100 })
    expect(a).toBe(b)
  })

  it('issues a new key when the payload changes', () => {
    const { result } = renderHook(() => useIdempotencyKey())
    expect(result.current.keyFor({ amount: 100 })).not.toBe(result.current.keyFor({ amount: 200 }))
  })

  it('issues a new key after reset (next submission)', () => {
    const { result } = renderHook(() => useIdempotencyKey())
    const a = result.current.keyFor({ amount: 100 })
    result.current.reset()
    expect(result.current.keyFor({ amount: 100 })).not.toBe(a)
  })

  it('builds the Idempotency-Key header', () => {
    expect(idempotencyHeaders('abc')).toEqual({ headers: { 'Idempotency-Key': 'abc' } })
  })
})
