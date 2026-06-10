import { useEffect, useState } from 'react'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'

interface SubAccount {
  id: string
  name: string
  description: string | null
  createdAt: string
}

export function SubAccountsSettingsPage() {
  const [subAccounts, setSubAccounts] = useState<SubAccount[]>([])
  const [loading, setLoading] = useState(true)
  const [name, setName] = useState('')
  const [description, setDescription] = useState('')
  const [creating, setCreating] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function load() {
    try {
      const r = await apiClient.get<SubAccount[]>('/api/sub-accounts')
      setSubAccounts(r.data)
    } catch {
      setError('Failed to load sub-accounts.')
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => { load() }, [])

  async function handleCreate(e: React.FormEvent) {
    e.preventDefault()
    if (!name.trim()) return
    setCreating(true)
    setError(null)
    try {
      await apiClient.post('/api/sub-accounts', { name: name.trim(), description: description.trim() || null })
      setName('')
      setDescription('')
      await load()
    } catch {
      setError('Failed to create sub-account.')
    } finally {
      setCreating(false)
    }
  }

  async function handleDelete(id: string) {
    if (!confirm('Delete this sub-account? This cannot be undone.')) return
    try {
      await apiClient.delete(`/api/sub-accounts/${id}`)
      setSubAccounts(prev => prev.filter(s => s.id !== id))
    } catch {
      setError('Failed to delete sub-account.')
    }
  }

  return (
    <AppShell title="Sub-Accounts" subtitle="Manage departments or branches">
      <div style={{ maxWidth: 640, padding: '24px 0' }}>
        <form onSubmit={handleCreate} style={{ display: 'flex', flexDirection: 'column', gap: 12, marginBottom: 32 }}>
          <h2 style={{ fontSize: 16, fontWeight: 600, margin: 0 }}>Create sub-account</h2>
          {error && <p style={{ color: 'var(--error, #e53e3e)', margin: 0 }}>{error}</p>}
          <input
            className="form-input"
            placeholder="Name (e.g. Sales, Manila Branch)"
            value={name}
            onChange={e => setName(e.target.value)}
            required
          />
          <input
            className="form-input"
            placeholder="Description (optional)"
            value={description}
            onChange={e => setDescription(e.target.value)}
          />
          <button className="btn btn-primary" type="submit" disabled={creating || !name.trim()}>
            {creating ? 'Creating…' : 'Create'}
          </button>
        </form>

        {loading ? (
          <p>Loading…</p>
        ) : subAccounts.length === 0 ? (
          <p style={{ color: 'var(--muted, #718096)' }}>No sub-accounts yet.</p>
        ) : (
          <ul style={{ listStyle: 'none', padding: 0, margin: 0, display: 'flex', flexDirection: 'column', gap: 8 }}>
            {subAccounts.map(sa => (
              <li
                key={sa.id}
                style={{
                  display: 'flex',
                  justifyContent: 'space-between',
                  alignItems: 'center',
                  padding: '12px 16px',
                  border: '1px solid var(--border, #e2e8f0)',
                  borderRadius: 8,
                }}
              >
                <div>
                  <div style={{ fontWeight: 600 }}>{sa.name}</div>
                  {sa.description && (
                    <div style={{ fontSize: 13, color: 'var(--muted, #718096)' }}>{sa.description}</div>
                  )}
                </div>
                <button
                  className="btn btn-ghost"
                  onClick={() => handleDelete(sa.id)}
                  style={{ color: 'var(--error, #e53e3e)' }}
                >
                  Delete
                </button>
              </li>
            ))}
          </ul>
        )}
      </div>
    </AppShell>
  )
}
