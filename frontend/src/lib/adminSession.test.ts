import { describe, expect, it } from 'vitest'
import { hasAdminClaim, hasVerifiedMfa } from './adminSession'

function token(payload: object) {
  // base64url, as real JWTs are
  const body = btoa(JSON.stringify(payload)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '')
  return `header.${body}.signature`
}

describe('adminSession claim helpers', () => {
  it('detects the techcoeur_admin flag in app_metadata', () => {
    expect(hasAdminClaim(token({ app_metadata: { techcoeur_admin: true } }))).toBe(true)
  })

  it('rejects tokens without the flag, with a false flag, or that are malformed', () => {
    expect(hasAdminClaim(token({ app_metadata: {} }))).toBe(false)
    expect(hasAdminClaim(token({ app_metadata: { techcoeur_admin: false } }))).toBe(false)
    expect(hasAdminClaim('not-a-jwt')).toBe(false)
  })

  it('treats only aal2 as MFA-verified', () => {
    expect(hasVerifiedMfa(token({ aal: 'aal2' }))).toBe(true)
    expect(hasVerifiedMfa(token({ aal: 'aal1' }))).toBe(false)
    expect(hasVerifiedMfa(token({}))).toBe(false)
    expect(hasVerifiedMfa('garbage')).toBe(false)
  })

  it('decodes base64url payloads containing - and _ characters', () => {
    // "???>>>" encodes to base64 containing + and / which become - and _
    expect(hasAdminClaim(token({ x: '???>>>', app_metadata: { techcoeur_admin: true } }))).toBe(true)
  })
})
