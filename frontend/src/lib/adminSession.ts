/**
 * Helpers for reading the Supabase access token of a Support Portal session.
 *
 * The portal only *reads* claims for UI routing (which screen to show). The real
 * security decision is made server-side: the API requires `techcoeur_admin` and
 * `aal2` on every /api/admin request (see backend/Authorization/AdminRequirement.cs).
 */

interface AdminTokenClaims {
  app_metadata?: { techcoeur_admin?: boolean }
  /** Supabase authenticator assurance level: aal1 = password only, aal2 = password + MFA. */
  aal?: 'aal1' | 'aal2'
}

function decodeClaims(accessToken: string): AdminTokenClaims | null {
  try {
    // JWTs are base64url encoded; atob only understands plain base64.
    const base64 = accessToken.split('.')[1].replace(/-/g, '+').replace(/_/g, '/')
    return JSON.parse(atob(base64)) as AdminTokenClaims
  } catch {
    return null
  }
}

/** True when the token belongs to a TechCoeur support-portal account. */
export function hasAdminClaim(accessToken: string): boolean {
  return decodeClaims(accessToken)?.app_metadata?.techcoeur_admin === true
}

/** True when the session has been elevated with a second factor (aal2). */
export function hasVerifiedMfa(accessToken: string): boolean {
  return decodeClaims(accessToken)?.aal === 'aal2'
}

/** How long an admin may be idle before being signed out (minutes). */
export const ADMIN_IDLE_TIMEOUT_MINUTES = 15
