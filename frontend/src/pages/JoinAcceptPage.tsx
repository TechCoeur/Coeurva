import { useEffect, useState } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { supabase } from '../lib/supabase'
import { useToast } from '../contexts/ToastContext'

const schema = z.object({
  fullName: z.string().min(1, 'Full name is required').max(100),
  password: z.string().min(8, 'Password must be at least 8 characters'),
})
type FormValues = z.infer<typeof schema>

type InviteState =
  | { status: 'loading' }
  | { status: 'valid'; email: string; role: string; tenantName: string }
  | { status: 'invalid'; message: string }

export function JoinAcceptPage() {
  const [searchParams] = useSearchParams()
  const token = searchParams.get('token')
  const navigate = useNavigate()
  const toast = useToast()

  const [invite, setInvite] = useState<InviteState>({ status: 'loading' })
  const [submitting, setSubmitting] = useState(false)

  const { register, handleSubmit, formState: { errors } } = useForm<FormValues>({
    resolver: zodResolver(schema),
  })

  useEffect(() => {
    if (!token) {
      setInvite({ status: 'invalid', message: 'No invitation token provided.' })
      return
    }

    fetch(`${import.meta.env.VITE_API_URL}/api/join?token=${encodeURIComponent(token)}`)
      .then(async res => {
        if (res.status === 404) {
          setInvite({ status: 'invalid', message: 'Invitation not found.' })
        } else if (res.status === 410) {
          const body = await res.json().catch(() => ({}))
          setInvite({ status: 'invalid', message: body.error ?? 'Invitation has expired or been cancelled.' })
        } else if (!res.ok) {
          setInvite({ status: 'invalid', message: 'Failed to load invitation.' })
        } else {
          const data = await res.json()
          setInvite({ status: 'valid', email: data.email, role: data.role, tenantName: data.tenantName })
        }
      })
      .catch(() => setInvite({ status: 'invalid', message: 'Failed to load invitation.' }))
  }, [token])

  const onSubmit = async (values: FormValues) => {
    if (!token || invite.status !== 'valid') return
    setSubmitting(true)

    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/join/accept`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ token, password: values.password, fullName: values.fullName }),
      })

      const body = await res.json().catch(() => ({}))

      if (!res.ok) {
        toast.error(body.error ?? 'Failed to accept invitation.')
        return
      }

      if (body.accessToken) {
        // Auto-login: set session in Supabase client and redirect to dashboard
        await supabase.auth.setSession({
          access_token:  body.accessToken,
          refresh_token: body.refreshToken ?? '',
        })
        localStorage.setItem('coeurva_tenant', JSON.stringify({
          slug: body.tenantSlug,
          name: body.tenantName,
        }))
        toast.success(`Welcome to ${invite.tenantName}!`)
        navigate('/dashboard', { replace: true })
      } else {
        toast.success('Account created! Please log in.')
        navigate('/login', { replace: true })
      }
    } finally {
      setSubmitting(false)
    }
  }

  return (
    <div style={{
      minHeight: '100vh',
      display: 'flex',
      alignItems: 'center',
      justifyContent: 'center',
      background: 'var(--bg)',
      padding: '24px 16px',
    }}>
      <div style={{ width: '100%', maxWidth: 440 }}>
        <div style={{ marginBottom: 32, textAlign: 'center' }}>
          <div style={{ fontSize: 24, fontWeight: 700, color: 'var(--dark)', marginBottom: 4 }}>Coeurva</div>
          <div style={{ fontSize: 14, color: 'var(--muted)' }}>Team invitation</div>
        </div>

        <div className="card">
          {invite.status === 'loading' && (
            <div style={{ textAlign: 'center', padding: '32px 0', color: 'var(--muted)', fontSize: 14 }}>
              Loading invitation…
            </div>
          )}

          {invite.status === 'invalid' && (
            <div style={{ textAlign: 'center', padding: '24px 0' }}>
              <div style={{ fontSize: 32, marginBottom: 12 }}>⚠️</div>
              <div style={{ fontWeight: 600, color: 'var(--dark)', marginBottom: 8 }}>Invitation unavailable</div>
              <div style={{ fontSize: 13, color: 'var(--muted)', marginBottom: 24 }}>{invite.message}</div>
              <button className="btn btn-ghost btn-sm" onClick={() => navigate('/login')}>
                Go to login
              </button>
            </div>
          )}

          {invite.status === 'valid' && (
            <>
              <div style={{ marginBottom: 24 }}>
                <div style={{ fontWeight: 600, fontSize: 16, color: 'var(--dark)', marginBottom: 6 }}>
                  Join {invite.tenantName}
                </div>
                <div style={{ fontSize: 13, color: 'var(--muted)' }}>
                  You've been invited as <strong style={{ color: 'var(--dark)' }}>{invite.role}</strong> to{' '}
                  <strong style={{ color: 'var(--dark)' }}>{invite.tenantName}</strong>.
                </div>
                <div style={{ fontSize: 12, color: 'var(--muted)', marginTop: 4 }}>
                  Signing in as <strong>{invite.email}</strong>
                </div>
              </div>

              <form onSubmit={handleSubmit(onSubmit)} style={{ display: 'flex', flexDirection: 'column', gap: 16 }}>
                <div className="form-group">
                  <label className="form-label">Full name</label>
                  <input
                    {...register('fullName')}
                    className={`form-input${errors.fullName ? ' is-invalid' : ''}`}
                    placeholder="Your name"
                    autoFocus
                  />
                  {errors.fullName && <div className="form-error">{errors.fullName.message}</div>}
                </div>

                <div className="form-group">
                  <label className="form-label">Create a password</label>
                  <input
                    {...register('password')}
                    type="password"
                    className={`form-input${errors.password ? ' is-invalid' : ''}`}
                    placeholder="At least 8 characters"
                  />
                  {errors.password && <div className="form-error">{errors.password.message}</div>}
                </div>

                <button type="submit" className="btn btn-primary" disabled={submitting}>
                  {submitting ? 'Creating account…' : 'Accept & create account'}
                </button>
              </form>
            </>
          )}
        </div>
      </div>
    </div>
  )
}
