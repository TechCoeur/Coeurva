import { useEffect, useState } from 'react'
import { apiClient } from '../../services/apiClient'
import { useToast } from '../../contexts/ToastContext'
import { usePermissions } from '../../hooks/usePermissions'

interface TaxProfile { vatRegistered: boolean; vatRate: number; percentageTaxRate: number }

/** CRVA-97: VAT registration + configurable rates (proposed defaults 12% / 3%, pending tax-advisor confirmation). Owner edits; others view. */
export function TaxProfileCard() {
  const toast = useToast()
  const { can } = usePermissions()
  const canEdit = can('manage:tax')
  const [profile, setProfile] = useState<TaxProfile | null>(null)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    let cancelled = false
    apiClient.get<TaxProfile>('/api/reports/bir/profile')
      .then(r => { if (!cancelled) setProfile(r.data) })
      .catch(() => { if (!cancelled) setError('Could not load the tax profile.') })
    return () => { cancelled = true }
  }, [])

  if (error) return <div className="alert alert-danger" role="alert">{error}</div>
  if (!profile) return null

  const pctInput = (value: number, onChange: (n: number) => void, label: string) => (
    <label style={{ display: 'block', fontSize: 13, marginTop: 12 }}>
      {label}
      <input
        className="form-input"
        type="number" step="0.01" min="0" max="50"
        disabled={!canEdit}
        value={+(value * 100).toFixed(2)}
        onChange={e => onChange(Number(e.target.value) / 100)}
        style={{ maxWidth: 120, marginLeft: 8 }}
      /> %
    </label>
  )

  async function save() {
    if (!profile) return
    setSaving(true)
    try {
      await apiClient.put('/api/reports/bir/profile', profile)
      toast.success('Tax profile saved')
    } catch {
      toast.error('Failed to save the tax profile')
    } finally {
      setSaving(false)
    }
  }

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div style={{ padding: '16px 20px' }}>
        <div className="card-title">Tax profile</div>
        <p style={{ color: 'var(--muted)', fontSize: 12 }}>
          Used by the BIR Tax Report. Rates are configurable and should be confirmed with your tax professional.
        </p>
        <label style={{ display: 'flex', gap: 8, alignItems: 'center', fontSize: 13 }}>
          <input
            type="checkbox"
            disabled={!canEdit}
            checked={profile.vatRegistered}
            onChange={e => setProfile({ ...profile, vatRegistered: e.target.checked })}
          />
          VAT-registered
        </label>
        {profile.vatRegistered
          ? pctInput(profile.vatRate, n => setProfile({ ...profile, vatRate: n }), 'VAT rate')
          : pctInput(profile.percentageTaxRate, n => setProfile({ ...profile, percentageTaxRate: n }), 'Percentage tax rate')}
        {canEdit && (
          <div style={{ marginTop: 16 }}>
            <button type="button" className="btn btn-primary btn-sm" onClick={save} disabled={saving}>
              {saving ? 'Saving…' : 'Save tax profile'}
            </button>
          </div>
        )}
      </div>
    </div>
  )
}
