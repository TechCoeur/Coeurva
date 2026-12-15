import { useEffect, useState } from 'react'
import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { usePermissions } from '../../hooks/usePermissions'

interface CoaAccount {
  id: string
  accountCode: string
  accountName: string
  accountType: string
  parentId: string | null
  isSystem: boolean
  isActive: boolean
  taxTreatment: string
  cashFlowCategory?: string | null
  hasTransactions: boolean
}

const CASH_FLOW_CATEGORIES: { value: string; label: string }[] = [
  { value: 'auto', label: 'Auto (default)' },
  { value: 'cash', label: 'Cash / bank' },
  { value: 'working_capital', label: 'Operating – working capital' },
  { value: 'non_cash', label: 'Operating – non-cash add-back' },
  { value: 'investing', label: 'Investing' },
  { value: 'financing', label: 'Financing' },
  { value: 'excluded', label: 'Excluded' },
]

const ACCOUNT_TYPES = ['asset', 'liability', 'equity', 'revenue', 'expense'] as const
const TYPE_LABELS: Record<string, string> = {
  asset: 'Assets',
  liability: 'Liabilities',
  equity: 'Equity',
  revenue: 'Revenue',
  expense: 'Expenses',
}
const TAX_TREATMENTS = ['none', 'vat_output', 'vat_input', 'ewt', 'exempt'] as const

const schema = z.object({
  code:        z.string().min(1, 'Code is required'),
  name:        z.string().min(1, 'Name is required'),
  accountType: z.enum(ACCOUNT_TYPES, { required_error: 'Type is required' }),
  parentId:    z.string().optional(),
  taxTreatment: z.enum(TAX_TREATMENTS).default('none'),
})

type FormValues = z.infer<typeof schema>

export function ChartOfAccounts() {
  const { can } = usePermissions()
  const canManageChart = can('manage:chart')
  const [accounts, setAccounts]   = useState<CoaAccount[]>([])
  const [loading, setLoading]     = useState(true)
  const [error, setError]         = useState<string | null>(null)
  const [collapsed, setCollapsed] = useState<Record<string, boolean>>({})
  const [showModal, setShowModal] = useState(false)
  const [saving, setSaving]       = useState(false)
  const [actionError, setActionError] = useState<string | null>(null)

  const { register, handleSubmit, reset, formState: { errors } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { taxTreatment: 'none' },
  })

  const load = () => {
    setLoading(true)
    setError(null)
    apiClient.get<CoaAccount[]>('/chart-of-accounts')
      .then(r => setAccounts(r.data))
      .catch(() => setError('Failed to load chart of accounts.'))
      .finally(() => setLoading(false))
  }

  useEffect(load, [])

  const toggleSection = (type: string) =>
    setCollapsed(prev => ({ ...prev, [type]: !prev[type] }))

  const handleCashFlowCategory = async (id: string, value: string) => {
    setActionError(null)
    try {
      await apiClient.patch(`/chart-of-accounts/${id}`, { cashFlowCategory: value })
      setAccounts(prev => prev.map(a => a.id === id ? { ...a, cashFlowCategory: value === 'auto' ? null : value } : a))
    } catch {
      setActionError('Failed to update cash-flow category.')
    }
  }

  const handleDeactivate = async (id: string) => {
    setActionError(null)
    try {
      await apiClient.patch(`/chart-of-accounts/${id}`, { isActive: false })
      setAccounts(prev => prev.map(a => a.id === id ? { ...a, isActive: false } : a))
    } catch {
      setActionError('Failed to deactivate account.')
    }
  }

  const handleDelete = async (id: string) => {
    if (!confirm('Delete this account? This cannot be undone.')) return
    setActionError(null)
    try {
      await apiClient.delete(`/chart-of-accounts/${id}`)
      setAccounts(prev => prev.filter(a => a.id !== id))
    } catch (err: any) {
      const msg = err?.response?.data?.error ?? 'Failed to delete account.'
      setActionError(msg)
    }
  }

  const handleReactivate = async (id: string) => {
    setActionError(null)
    try {
      await apiClient.patch(`/chart-of-accounts/${id}`, { isActive: true })
      setAccounts(prev => prev.map(a => a.id === id ? { ...a, isActive: true } : a))
    } catch {
      setActionError('Failed to reactivate account.')
    }
  }

  const onSubmit = async (values: FormValues) => {
    setSaving(true)
    setActionError(null)
    try {
      const res = await apiClient.post<CoaAccount>('/chart-of-accounts', {
        code:         values.code,
        name:         values.name,
        accountType:  values.accountType,
        parentId:     values.parentId || null,
        taxTreatment: values.taxTreatment,
      })
      setAccounts(prev => [...prev, res.data].sort((a, b) => a.accountCode.localeCompare(b.accountCode)))
      setShowModal(false)
      reset({ taxTreatment: 'none' })
    } catch (err: any) {
      setActionError(err?.response?.data?.error ?? 'Failed to create account.')
    } finally {
      setSaving(false)
    }
  }

  const grouped = ACCOUNT_TYPES.reduce<Record<string, CoaAccount[]>>((acc, type) => {
    acc[type] = accounts.filter(a => a.accountType === type)
    return acc
  }, {} as Record<string, CoaAccount[]>)

  return (
    <AppShell title="Accounting" subtitle="Chart of accounts">
      <div style={{ maxWidth: 900, margin: '0 auto' }}>

        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 24 }}>
          <div />
          <button className="btn btn-primary" onClick={() => { setShowModal(true); setActionError(null) }}>
            Add Account
          </button>
        </div>

        {actionError && (
          <div className="alert alert-error" style={{ marginBottom: 16 }}>{actionError}</div>
        )}

        {loading && <div className="text-muted">Loading…</div>}
        {error   && <div className="alert alert-error">{error}</div>}

        {!loading && !error && ACCOUNT_TYPES.map(type => {
          const rows = grouped[type] ?? []
          const isOpen = !collapsed[type]

          return (
            <div key={type} style={{ marginBottom: 16, border: '1px solid var(--border)', borderRadius: 8, overflow: 'hidden' }}>
              <button
                onClick={() => toggleSection(type)}
                style={{
                  width: '100%',
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  padding: '12px 16px',
                  background: 'var(--surface-2)',
                  border: 'none',
                  cursor: 'pointer',
                  fontWeight: 600,
                  fontSize: 14,
                  color: 'var(--text)',
                }}
              >
                <span>{TYPE_LABELS[type]}</span>
                <span style={{ display: 'flex', alignItems: 'center', gap: 8 }}>
                  <span style={{ fontWeight: 400, color: 'var(--muted)', fontSize: 12 }}>{rows.length} accounts</span>
                  <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"
                    style={{ transform: isOpen ? 'rotate(180deg)' : 'rotate(0)', transition: 'transform 0.15s' }}>
                    <polyline points="6 9 12 15 18 9"/>
                  </svg>
                </span>
              </button>

              {isOpen && (
                <table style={{ width: '100%', borderCollapse: 'collapse', fontSize: 13 }}>
                  <thead>
                    <tr style={{ background: 'var(--surface)', borderBottom: '1px solid var(--border)' }}>
                      <th style={{ padding: '8px 16px', textAlign: 'left', color: 'var(--muted)', fontWeight: 500, width: 80 }}>Code</th>
                      <th style={{ padding: '8px 16px', textAlign: 'left', color: 'var(--muted)', fontWeight: 500 }}>Name</th>
                      <th style={{ padding: '8px 16px', textAlign: 'left', color: 'var(--muted)', fontWeight: 500, width: 120 }}>Tax Treatment</th>
                      <th style={{ padding: '8px 16px', textAlign: 'left', color: 'var(--muted)', fontWeight: 500, width: 190 }}>Cash-flow category</th>
                      <th style={{ padding: '8px 16px', textAlign: 'left', color: 'var(--muted)', fontWeight: 500, width: 70 }}>Status</th>
                      <th style={{ padding: '8px 16px', width: 140 }} />
                    </tr>
                  </thead>
                  <tbody>
                    {rows.length === 0 && (
                      <tr>
                        <td colSpan={6} style={{ padding: '12px 16px', color: 'var(--muted)', fontStyle: 'italic' }}>
                          No accounts in this category.
                        </td>
                      </tr>
                    )}
                    {rows.map(a => (
                      <tr key={a.id} style={{
                        borderBottom: '1px solid var(--border)',
                        opacity: a.isActive ? 1 : 0.5,
                      }}>
                        <td style={{ padding: '10px 16px' }}>
                          <span className="mono" style={{ fontSize: 12, color: 'var(--muted)' }}>{a.accountCode}</span>
                        </td>
                        <td style={{ padding: '10px 16px' }}>
                          {a.accountName}
                          {a.isSystem && (
                            <span style={{ marginLeft: 6, fontSize: 10, padding: '1px 6px', borderRadius: 4, background: 'var(--surface-2)', color: 'var(--muted)' }}>
                              system
                            </span>
                          )}
                        </td>
                        <td style={{ padding: '10px 16px', color: 'var(--muted)', fontSize: 12 }}>
                          {a.taxTreatment === 'none' ? '—' : a.taxTreatment}
                        </td>
                        <td style={{ padding: '10px 16px', fontSize: 12 }}>
                          {['asset', 'liability', 'equity', 'expense'].includes(a.accountType) ? (
                            canManageChart ? (
                              <select
                                aria-label={`Cash-flow category for ${a.accountName}`}
                                className="form-input"
                                value={a.cashFlowCategory ?? 'auto'}
                                onChange={e => handleCashFlowCategory(a.id, e.target.value)}
                              >
                                {CASH_FLOW_CATEGORIES.map(c => <option key={c.value} value={c.value}>{c.label}</option>)}
                              </select>
                            ) : (
                              <span style={{ color: 'var(--muted)' }}>
                                {CASH_FLOW_CATEGORIES.find(c => c.value === (a.cashFlowCategory ?? 'auto'))?.label}
                              </span>
                            )
                          ) : <span style={{ color: 'var(--muted)' }}>—</span>}
                        </td>
                        <td style={{ padding: '10px 16px' }}>
                          {a.isActive
                            ? <span style={{ color: 'var(--success)', fontSize: 12 }}>Active</span>
                            : <span style={{ color: 'var(--muted)', fontSize: 12 }}>Inactive</span>}
                        </td>
                        <td style={{ padding: '10px 16px', textAlign: 'right', whiteSpace: 'nowrap' }}>
                          {!a.isSystem && a.isActive && (
                            <>
                              {a.hasTransactions
                                ? (
                                  <button
                                    className="btn btn-sm btn-ghost"
                                    style={{ color: 'var(--warning)', fontSize: 12 }}
                                    onClick={() => handleDeactivate(a.id)}
                                  >
                                    Deactivate
                                  </button>
                                ) : (
                                  <button
                                    className="btn btn-sm btn-ghost"
                                    style={{ color: 'var(--danger)', fontSize: 12 }}
                                    onClick={() => handleDelete(a.id)}
                                  >
                                    Delete
                                  </button>
                                )
                              }
                            </>
                          )}
                          {!a.isSystem && !a.isActive && (
                            <button
                              className="btn btn-sm btn-ghost"
                              style={{ fontSize: 12 }}
                              onClick={() => handleReactivate(a.id)}
                            >
                              Reactivate
                            </button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              )}
            </div>
          )
        })}
      </div>

      {showModal && (
        <div style={{
          position: 'fixed', inset: 0, zIndex: 100,
          background: 'rgba(0,0,0,0.4)',
          display: 'flex', alignItems: 'center', justifyContent: 'center',
        }}>
          <div style={{
            background: 'var(--surface)',
            border: '1px solid var(--border)',
            borderRadius: 12,
            padding: 24,
            width: 440,
            maxWidth: '90vw',
          }}>
            <h3 style={{ margin: '0 0 20px', fontSize: 16, fontWeight: 600 }}>Add Account</h3>

            <form onSubmit={handleSubmit(onSubmit)}>
              <div style={{ display: 'grid', gridTemplateColumns: '1fr 2fr', gap: 12, marginBottom: 12 }}>
                <div className="field">
                  <label className="field-label">Code</label>
                  <input className={`form-input${errors.code ? ' input-error' : ''}`} placeholder="e.g. 1010" {...register('code')} />
                  {errors.code && <div className="field-error">{errors.code.message}</div>}
                </div>
                <div className="field">
                  <label className="field-label">Name</label>
                  <input className={`form-input${errors.name ? ' input-error' : ''}`} placeholder="Account name" {...register('name')} />
                  {errors.name && <div className="field-error">{errors.name.message}</div>}
                </div>
              </div>

              <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 12, marginBottom: 12 }}>
                <div className="field">
                  <label className="field-label">Type</label>
                  <select className={`form-input${errors.accountType ? ' input-error' : ''}`} {...register('accountType')}>
                    <option value="">Select type…</option>
                    {ACCOUNT_TYPES.map(t => <option key={t} value={t}>{TYPE_LABELS[t]}</option>)}
                  </select>
                  {errors.accountType && <div className="field-error">{errors.accountType.message}</div>}
                </div>
                <div className="field">
                  <label className="field-label">Tax Treatment</label>
                  <select className="form-input" {...register('taxTreatment')}>
                    {TAX_TREATMENTS.map(t => <option key={t} value={t}>{t}</option>)}
                  </select>
                </div>
              </div>

              {actionError && (
                <div className="alert alert-error" style={{ marginBottom: 12 }}>{actionError}</div>
              )}

              <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8, marginTop: 20 }}>
                <button type="button" className="btn btn-ghost" onClick={() => { setShowModal(false); reset({ taxTreatment: 'none' }) }}>
                  Cancel
                </button>
                <button type="submit" className="btn btn-primary" disabled={saving}>
                  {saving ? 'Saving…' : 'Add Account'}
                </button>
              </div>
            </form>
          </div>
        </div>
      )}
    </AppShell>
  )
}
