import { useCallback, useEffect, useState } from 'react'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { useToast } from '../../contexts/ToastContext'
import { usePermissions } from '../../hooks/usePermissions'
import { money } from '../../utils/money'

interface Vendor {
  id: string; name: string; contactName: string | null; email: string | null; phone: string | null; address: string | null
  tin: string | null; bankName: string | null; bankAccountNumber: string | null; paymentTermsDays: number; notes: string | null; openBalance: number
}
interface Form { name: string; contactName: string; email: string; phone: string; tin: string; bankName: string; bankAccountNumber: string; paymentTermsDays: string }
const blank: Form = { name: '', contactName: '', email: '', phone: '', tin: '', bankName: '', bankAccountNumber: '', paymentTermsDays: '30' }
const errorOf = (err: unknown, fallback: string) => (err as { response?: { data?: { error?: string } } }).response?.data?.error ?? fallback

export function VendorsPage() {
  const toast = useToast()
  const { can } = usePermissions()
  const [vendors, setVendors] = useState<Vendor[] | null>(null)
  const [error, setError] = useState(false)
  const [search, setSearch] = useState('')
  const [editing, setEditing] = useState<{ id: string | null; form: Form } | null>(null)
  const [formError, setFormError] = useState<string | null>(null)

  const load = useCallback(() => {
    setError(false)
    apiClient.get<Vendor[]>('/api/vendors', { params: { search: search || undefined } }).then(r => setVendors(r.data)).catch(() => setError(true))
  }, [search])
  useEffect(() => { load() }, [load])

  const edit = (v: Vendor) => setEditing({ id: v.id, form: { ...blank, name: v.name, contactName: v.contactName ?? '', email: v.email ?? '', phone: v.phone ?? '', bankName: v.bankName ?? '', paymentTermsDays: String(v.paymentTermsDays) } })

  async function save() {
    if (!editing) return
    const f = editing.form
    if (!f.name.trim()) return setFormError('Vendor name is required.')
    const body = {
      name: f.name.trim(), contactName: f.contactName || null, email: f.email || null, phone: f.phone || null, address: null,
      tin: f.tin || null, bankName: f.bankName || null, bankAccountNumber: f.bankAccountNumber || null,
      paymentTermsDays: Number(f.paymentTermsDays) || 0, notes: null,
    }
    try {
      if (editing.id) await apiClient.put(`/api/vendors/${editing.id}`, body)
      else await apiClient.post('/api/vendors', body)
      toast.success('Vendor saved.'); setEditing(null); setFormError(null); load()
    } catch (err) { setFormError(errorOf(err, 'Could not save the vendor.')) }
  }

  async function remove(v: Vendor) {
    if (!window.confirm(`Delete ${v.name}?`)) return
    try { await apiClient.delete(`/api/vendors/${v.id}`); toast.success('Vendor deleted.'); load() }
    catch (err) { toast.error(errorOf(err, 'Could not delete the vendor.')) }
  }

  const set = (patch: Partial<Form>) => setEditing(e => (e ? { ...e, form: { ...e.form, ...patch } } : e))

  return (
    <AppShell title="Vendors" subtitle="Suppliers you pay">
      <div className="page-header">
        <div><div className="page-title">Vendors</div><div className="page-subtitle">Suppliers you pay</div></div>
        {can('create:bill') && <button className="btn btn-primary" onClick={() => { setFormError(null); setEditing({ id: null, form: blank }) }}>New vendor</button>}
      </div>
      <div className="card" style={{ marginBottom: 12 }}>
        <input className="form-input" aria-label="Search vendors" placeholder="Search vendors" value={search} onChange={e => setSearch(e.target.value)} />
      </div>

      {error && <div className="alert alert-danger" role="alert">Could not load vendors. <button className="btn btn-ghost btn-sm" onClick={load}>Retry</button></div>}
      {!error && !vendors && <div aria-busy="true">Loading…</div>}
      {vendors && vendors.length === 0 && <div className="card" style={{ textAlign: 'center', padding: 32 }}>No vendors yet. Add the suppliers you buy from.</div>}
      {vendors && vendors.length > 0 && (
        <div className="card">
          <table className="data-table">
            <thead><tr><th>Name</th><th>Contact</th><th>TIN</th><th>Terms</th><th style={{ textAlign: 'right' }}>Open balance</th><th /></tr></thead>
            <tbody>
              {vendors.map(v => (
                <tr key={v.id}>
                  <td>{v.name}</td><td>{v.contactName ?? v.email ?? '—'}</td><td>{v.tin ?? '—'}</td><td>{v.paymentTermsDays} days</td>
                  <td style={{ textAlign: 'right' }}>{money(v.openBalance)}</td>
                  <td>
                    {can('create:bill') && <button className="btn btn-ghost btn-sm" onClick={() => edit(v)}>Edit</button>}
                    {can('manage:bills') && <button className="btn btn-ghost btn-sm" onClick={() => remove(v)}>Delete</button>}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {editing && (
        <div role="dialog" aria-modal="true" aria-label={editing.id ? 'Edit vendor' : 'New vendor'} className="card" style={{ position: 'fixed', inset: '10% auto auto 50%', transform: 'translateX(-50%)', zIndex: 50, width: 420, maxHeight: '80vh', overflow: 'auto', boxShadow: '0 8px 32px rgba(0,0,0,.2)' }}>
          <div className="card-title">{editing.id ? 'Edit vendor' : 'New vendor'}</div>
          {formError && <div className="alert alert-danger" role="alert">{formError}</div>}
          {([['name', 'Name'], ['contactName', 'Contact person'], ['email', 'Email'], ['phone', 'Phone'], ['tin', editing.id ? 'TIN (leave blank to keep)' : 'TIN'],
             ['bankName', 'Bank'], ['bankAccountNumber', editing.id ? 'Bank account number (leave blank to keep)' : 'Bank account number'], ['paymentTermsDays', 'Payment terms (days)']] as const).map(([key, label]) => (
            <label key={key} style={{ display: 'block', marginBottom: 6 }}>{label}
              <input className="form-input" aria-label={label} value={editing.form[key]} onChange={e => set({ [key]: e.target.value })} />
            </label>
          ))}
          <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>
            <button className="btn btn-primary" onClick={save}>Save</button>
            <button className="btn btn-ghost" onClick={() => setEditing(null)}>Cancel</button>
          </div>
        </div>
      )}
    </AppShell>
  )
}
