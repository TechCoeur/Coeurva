import { useCallback, useEffect, useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { supabase } from '../../lib/supabase'
import { useToast } from '../../contexts/ToastContext'
import { useTenant } from '../../hooks/useTenant'
import { AppShell } from '../../components/layout/AppShell'
import { TaxProfileCard } from '../../components/settings/TaxProfileCard'
import { usePermissions } from '../../hooks/usePermissions'

const CURRENCIES = ['PHP', 'USD', 'EUR', 'GBP', 'JPY', 'SGD', 'AUD', 'CAD', 'HKD', 'CNY'] as const

const schema = z.object({
  businessName: z.string().min(1, 'Business name is required').max(200),
  tin: z.string().max(50).optional().or(z.literal('')),
  address: z.string().max(500).optional().or(z.literal('')),
  phone: z.string().max(30).optional().or(z.literal('')),
  email: z.string().email('Invalid email address').optional().or(z.literal('')),
  defaultCurrency: z.enum(CURRENCIES),
})

type FormValues = z.infer<typeof schema>

export function ProfileSettingsPage() {
  const toast = useToast()
  const { can } = usePermissions()
  const { tenant, setTenant } = useTenant()
  const [logoPreview, setLogoPreview] = useState<string | null>(tenant?.logoUrl ?? null)
  const [uploadingLogo, setUploadingLogo] = useState(false)
  const [saving, setSaving] = useState(false)
  const [dragging, setDragging] = useState(false)
  const fileInputRef = useRef<HTMLInputElement>(null)

  const { register, handleSubmit, reset, formState: { errors } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { defaultCurrency: 'PHP' },
  })

  useEffect(() => {
    async function load() {
      const { data: { session } } = await supabase.auth.getSession()
      if (!session || !tenant?.slug) return

      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/settings/profile`, {
        headers: {
          Authorization: `Bearer ${session.access_token}`,
          'X-Tenant-Slug': tenant.slug,
        },
      })
      if (!res.ok) return

      const data = await res.json()
      reset({
        businessName: data.businessName ?? '',
        tin: data.tin ?? '',
        address: data.address ?? '',
        phone: data.phone ?? '',
        email: data.email ?? '',
        defaultCurrency: data.defaultCurrency ?? 'PHP',
      })
      setLogoPreview(data.logoUrl ?? null)
    }
    load()
  }, [tenant?.slug, reset])

  const onSubmit = async (values: FormValues) => {
    const { data: { session } } = await supabase.auth.getSession()
    if (!session || !tenant?.slug) return

    setSaving(true)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/settings/profile`, {
        method: 'PATCH',
        headers: {
          'Content-Type': 'application/json',
          Authorization: `Bearer ${session.access_token}`,
          'X-Tenant-Slug': tenant.slug,
        },
        body: JSON.stringify({
          businessName: values.businessName,
          tin: values.tin || null,
          address: values.address || null,
          phone: values.phone || null,
          email: values.email || null,
          defaultCurrency: values.defaultCurrency,
        }),
      })

      if (!res.ok) {
        const body = await res.json().catch(() => ({}))
        const first = Object.values(body.errors ?? {})[0] as string[] | undefined
        toast.error(first?.[0] ?? 'Failed to save profile.')
        return
      }

      setTenant({ ...tenant, name: values.businessName, defaultCurrency: values.defaultCurrency })
      toast.success('Profile saved.')
    } finally {
      setSaving(false)
    }
  }

  const uploadLogo = useCallback(async (file: File) => {
    if (!file.type.match(/^image\/(jpeg|png)$/)) {
      toast.error('Logo must be a JPEG or PNG image.')
      return
    }
    if (file.size > 2 * 1024 * 1024) {
      toast.error('Logo must be under 2MB.')
      return
    }

    const { data: { session } } = await supabase.auth.getSession()
    if (!session || !tenant?.slug) return

    setUploadingLogo(true)
    const preview = URL.createObjectURL(file)
    setLogoPreview(preview)

    try {
      const form = new FormData()
      form.append('file', file)

      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/settings/logo`, {
        method: 'POST',
        headers: {
          Authorization: `Bearer ${session.access_token}`,
          'X-Tenant-Slug': tenant.slug,
        },
        body: form,
      })

      if (!res.ok) {
        const body = await res.json().catch(() => ({}))
        toast.error(body.error ?? 'Logo upload failed.')
        setLogoPreview(tenant.logoUrl ?? null)
        return
      }

      const { logoUrl } = await res.json()
      setLogoPreview(logoUrl)
      setTenant({ ...tenant, logoUrl })
      toast.success('Logo updated.')
    } finally {
      setUploadingLogo(false)
    }
  }, [tenant, toast, setTenant])

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const file = e.target.files?.[0]
    if (file) uploadLogo(file)
    e.target.value = ''
  }

  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault()
    setDragging(false)
    const file = e.dataTransfer.files?.[0]
    if (file) uploadLogo(file)
  }

  return (
    <AppShell title="Settings" subtitle="Business profile">
      <div className="page-header">
        <div>
          <div className="page-title">Business Profile</div>
          <div className="page-subtitle">Your business details appear on invoices and documents.</div>
        </div>
      </div>

      <form onSubmit={handleSubmit(onSubmit)} style={{ maxWidth: 600 }}>

        {/* Logo */}
        <div className="card" style={{ marginBottom: 16 }}>
          <div style={{ padding: '16px 20px', borderBottom: '0.5px solid var(--border)' }}>
            <div style={{ fontWeight: 600, fontSize: 13 }}>Business logo</div>
          </div>
          <div style={{ padding: 20 }}>
            <div
              onClick={() => !uploadingLogo && fileInputRef.current?.click()}
              onDragOver={e => { e.preventDefault(); setDragging(true) }}
              onDragLeave={() => setDragging(false)}
              onDrop={handleDrop}
              style={{
                border: `2px dashed ${dragging ? 'var(--navy)' : 'var(--border-dark)'}`,
                borderRadius: 8,
                padding: '24px 16px',
                textAlign: 'center',
                cursor: uploadingLogo ? 'default' : 'pointer',
                transition: 'border-color 0.15s',
                background: dragging ? 'var(--info-bg)' : undefined,
                display: 'flex',
                flexDirection: 'column',
                alignItems: 'center',
                gap: 12,
              }}
            >
              {logoPreview ? (
                <img
                  src={logoPreview}
                  alt="Business logo"
                  style={{ maxHeight: 80, maxWidth: 200, objectFit: 'contain', borderRadius: 4 }}
                />
              ) : (
                <div style={{
                  width: 64, height: 64, borderRadius: 8,
                  background: 'var(--red-mist)',
                  display: 'flex', alignItems: 'center', justifyContent: 'center',
                }}>
                  <svg width="28" height="28" viewBox="0 0 24 24" fill="none" stroke="var(--muted)" strokeWidth="1.5">
                    <rect x="3" y="3" width="18" height="18" rx="2" /><circle cx="8.5" cy="8.5" r="1.5" />
                    <polyline points="21,15 16,10 5,21" />
                  </svg>
                </div>
              )}
              <div>
                <span style={{ color: 'var(--navy)', fontWeight: 600 }}>
                  {uploadingLogo ? 'Uploading…' : 'Click to upload'}
                </span>
                {!uploadingLogo && (
                  <span style={{ color: 'var(--muted)' }}> or drag and drop</span>
                )}
              </div>
              <div style={{ color: 'var(--muted)', fontSize: 11 }}>PNG or JPEG · max 2 MB</div>
            </div>
            <input
              ref={fileInputRef}
              type="file"
              accept="image/jpeg,image/png"
              style={{ display: 'none' }}
              onChange={handleFileChange}
            />
          </div>
        </div>

        {/* Profile fields */}
        <div className="card">
          <div style={{ padding: '16px 20px', borderBottom: '0.5px solid var(--border)' }}>
            <div style={{ fontWeight: 600, fontSize: 13 }}>Business details</div>
          </div>
          <div style={{ padding: 20, display: 'flex', flexDirection: 'column', gap: 16 }}>

            <Field label="Business name *" error={errors.businessName?.message}>
              <input className={`form-input${errors.businessName ? ' input-error' : ''}`}
                placeholder="e.g. TechCoeur HQ" {...register('businessName')} />
            </Field>

            <Field label="Tax Identification Number (TIN)" error={errors.tin?.message}>
              <input className="form-input" placeholder="e.g. 123-456-789-000"
                {...register('tin')} />
            </Field>

            <Field label="Business address" error={errors.address?.message}>
              <textarea className="form-input" rows={2}
                placeholder="Unit/Floor, Street, City, Province, ZIP"
                style={{ resize: 'vertical', fontFamily: 'inherit' }}
                {...register('address')} />
            </Field>

            <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 16 }}>
              <Field label="Phone" error={errors.phone?.message}>
                <input className="form-input" placeholder="+63 2 8xxx xxxx"
                  {...register('phone')} />
              </Field>

              <Field label="Contact email" error={errors.email?.message}>
                <input className="form-input" type="email"
                  placeholder="billing@yourbusiness.com"
                  {...register('email')} />
              </Field>
            </div>

            <Field label="Default currency" error={errors.defaultCurrency?.message}>
              <select className="form-input" {...register('defaultCurrency')}>
                {CURRENCIES.map(c => (
                  <option key={c} value={c}>{c}</option>
                ))}
              </select>
            </Field>

          </div>
          <div style={{
            padding: '12px 20px',
            borderTop: '0.5px solid var(--border)',
            display: 'flex', justifyContent: 'flex-end',
          }}>
            <button type="submit" className="btn btn-primary btn-sm" disabled={saving}>
              {saving ? 'Saving…' : 'Save changes'}
            </button>
          </div>
        </div>

      </form>

      {can('view:audit-log') && <div style={{ marginTop: 16 }}><TaxProfileCard /></div>}
    </AppShell>
  )
}

function Field({
  label, error, children,
}: { label: string; error?: string; children: React.ReactNode }) {
  return (
    <div style={{ display: 'flex', flexDirection: 'column', gap: 4 }}>
      <label style={{ fontSize: 12, fontWeight: 600, color: 'var(--dark)' }}>{label}</label>
      {children}
      {error && <span style={{ fontSize: 11, color: 'var(--danger-fg)' }}>{error}</span>}
    </div>
  )
}
