import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { AuthBrand, AuthMobileHeader } from '../components/auth/AuthBrand'

// ── Zod schema ──────────────────────────────────────────────────────────────

const schema = z
  .object({
    businessName: z
      .string()
      .min(1, 'Business name is required.')
      .max(255, 'Business name must not exceed 255 characters.'),
    email: z
      .string()
      .min(1, 'Email is required.')
      .email('A valid email address is required.'),
    password: z
      .string()
      .min(8, 'Password must be at least 8 characters.')
      .regex(/\d/, 'Password must contain at least one number.')
      .regex(/[^A-Za-z0-9]/, 'Password must contain at least one special character.'),
    confirmPassword: z.string().min(1, 'Please confirm your password.'),
  })
  .refine(data => data.password === data.confirmPassword, {
    message: 'Passwords do not match.',
    path: ['confirmPassword'],
  })

type FormValues = z.infer<typeof schema>

// ── Password strength meter ──────────────────────────────────────────────────

function getStrength(val: string) {
  if (!val) return { width: '0%', color: 'var(--border)', label: '' }
  let score = 0
  if (val.length >= 8) score++
  if (/[A-Z]/.test(val)) score++
  if (/[0-9]/.test(val)) score++
  if (/[^A-Za-z0-9]/.test(val)) score++
  const levels = [
    { width: '0%',   color: 'var(--border)',     label: '' },
    { width: '25%',  color: 'var(--danger-fg)',   label: 'Weak' },
    { width: '50%',  color: 'var(--warning-fg)',  label: 'Fair' },
    { width: '75%',  color: 'var(--navy)',         label: 'Good' },
    { width: '100%', color: 'var(--green)',        label: 'Strong' },
  ]
  return levels[Math.max(1, score)]
}

// ── Component ────────────────────────────────────────────────────────────────

export function RegisterPage() {
  const navigate = useNavigate()
  const [showPwd, setShowPwd] = useState(false)
  const [showConfirm, setShowConfirm] = useState(false)
  const [serverError, setServerError] = useState<string | null>(null)

  const {
    register,
    handleSubmit,
    watch,
    setError,
    formState: { errors, isSubmitting, isValid },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    mode: 'onTouched',
  })

  const pwdValue = watch('password', '')
  const strength = getStrength(pwdValue)

  const onSubmit = async (values: FormValues) => {
    setServerError(null)

    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/auth/register`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          businessName: values.businessName,
          email:        values.email,
          password:     values.password,
        }),
      })

      if (res.status === 201) {
        navigate('/verify-email')
        return
      }

      const body = await res.json()

      if (res.status === 409) {
        // Email already exists — surface it on the email field
        setError('email', { message: 'An account with this email already exists.' })
        return
      }

      if (res.status === 422 && body.errors) {
        // Map server field-level errors back into the form
        const fieldMap: Record<string, keyof FormValues> = {
          businessName: 'businessName',
          email:        'email',
          password:     'password',
        }
        let mappedAny = false
        for (const [serverField, messages] of Object.entries(body.errors as Record<string, string[]>)) {
          const formField = fieldMap[serverField]
          if (formField) {
            setError(formField, { message: messages[0] })
            mappedAny = true
          }
        }
        if (!mappedAny) setServerError('Validation failed. Please check your inputs.')
        return
      }

      setServerError(body?.error ?? 'Something went wrong. Please try again.')
    } catch {
      setServerError('Unable to reach the server. Please check your connection.')
    }
  }

  return (
    <div className="auth-split">
      <AuthBrand />
      <div className="auth-form-panel">
        <AuthMobileHeader />
        <div className="auth-card">
          <div className="auth-card-title">Create your account</div>
          <div className="auth-card-sub">Start your free Coeurva account — no credit card required</div>

          <form onSubmit={handleSubmit(onSubmit)} noValidate>

            {/* Business name */}
            <div className="form-group">
              <label className="form-label" htmlFor="businessName">Business name</label>
              <input
                id="businessName"
                className="form-input"
                type="text"
                placeholder="TechCoeur"
                autoComplete="organization"
                {...register('businessName')}
              />
              {errors.businessName && (
                <p className="form-error">{errors.businessName.message}</p>
              )}
            </div>

            {/* Email */}
            <div className="form-group">
              <label className="form-label" htmlFor="email">Work email</label>
              <input
                id="email"
                className="form-input"
                type="email"
                placeholder="you@company.com"
                autoComplete="email"
                {...register('email')}
              />
              {errors.email && (
                <p className="form-error">{errors.email.message}</p>
              )}
            </div>

            {/* Password */}
            <div className="form-group">
              <label className="form-label" htmlFor="password">Password</label>
              <div className="form-input-wrap">
                <input
                  id="password"
                  className="form-input"
                  type={showPwd ? 'text' : 'password'}
                  placeholder="At least 8 characters"
                  autoComplete="new-password"
                  {...register('password')}
                />
                <button
                  type="button"
                  className="form-input-icon"
                  onClick={() => setShowPwd(p => !p)}
                  aria-label={showPwd ? 'Hide password' : 'Show password'}
                >
                  <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/>
                    <circle cx="12" cy="12" r="3"/>
                  </svg>
                </button>
              </div>
              {/* Strength bar */}
              {pwdValue && (
                <>
                  <div style={{ height: 3, borderRadius: 2, marginTop: 6, background: 'var(--border)', overflow: 'hidden' }}>
                    <div style={{ height: '100%', borderRadius: 2, transition: 'width 0.3s, background 0.3s', width: strength.width, background: strength.color }} />
                  </div>
                  {strength.label && (
                    <div className="form-hint" style={{ color: strength.color }}>{strength.label}</div>
                  )}
                </>
              )}
              {errors.password && (
                <p className="form-error">{errors.password.message}</p>
              )}
            </div>

            {/* Confirm password */}
            <div className="form-group">
              <label className="form-label" htmlFor="confirmPassword">Confirm password</label>
              <div className="form-input-wrap">
                <input
                  id="confirmPassword"
                  className="form-input"
                  type={showConfirm ? 'text' : 'password'}
                  placeholder="Re-enter your password"
                  autoComplete="new-password"
                  {...register('confirmPassword')}
                />
                <button
                  type="button"
                  className="form-input-icon"
                  onClick={() => setShowConfirm(p => !p)}
                  aria-label={showConfirm ? 'Hide password' : 'Show password'}
                >
                  <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
                    <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/>
                    <circle cx="12" cy="12" r="3"/>
                  </svg>
                </button>
              </div>
              {errors.confirmPassword && (
                <p className="form-error">{errors.confirmPassword.message}</p>
              )}
            </div>

            {/* Server-level error (non-field) */}
            {serverError && (
              <p className="form-error" style={{ marginBottom: 12 }}>{serverError}</p>
            )}

            <button
              type="submit"
              className="auth-submit"
              disabled={!isValid || isSubmitting}
              style={{ opacity: (!isValid || isSubmitting) ? 0.55 : undefined, cursor: (!isValid || isSubmitting) ? 'not-allowed' : undefined }}
            >
              {isSubmitting ? 'Creating account…' : 'Create free account'}
            </button>
          </form>

          <div className="auth-footer-link">
            Already have an account? <Link to="/login">Sign in</Link>
          </div>
        </div>
      </div>
    </div>
  )
}
