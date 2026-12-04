import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'

interface GatewayStatus {
  provider: string
  displayName: string
  connected: boolean
  enabled: boolean
  sandbox: boolean
  apiKeyLast4: string | null
  apiKeyLabel: string
  secretLabel: string | null
  supportsSandboxToggle: boolean
  webhookSetupNote: string | null
  webhookUrl: string | null
}

const QUERY_KEY = ['payment-gateways'] as const

function GatewayCard({ gateway }: { gateway: GatewayStatus }) {
  const queryClient = useQueryClient()
  const [editing, setEditing] = useState(!gateway.connected)
  const [apiKey, setApiKey] = useState('')
  const [salt, setSalt] = useState('')
  const [sandbox, setSandbox] = useState(gateway.sandbox)
  const [error, setError] = useState<string | null>(null)

  const refresh = () => queryClient.invalidateQueries({ queryKey: QUERY_KEY })

  const save = useMutation({
    mutationFn: () =>
      apiClient.put(`/api/settings/payment-gateways/${gateway.provider}`, { apiKey, salt: salt || null, sandbox, enabled: true }),
    onSuccess: async () => {
      setApiKey('')
      setSalt('')
      setEditing(false)
      setError(null)
      await refresh()
    },
    onError: () => setError('Could not save these credentials. Please try again.'),
  })

  const disconnect = useMutation({
    mutationFn: () => apiClient.delete(`/api/settings/payment-gateways/${gateway.provider}`),
    onSuccess: async () => {
      setEditing(true)
      await refresh()
    },
  })

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <div>
          <div className="page-title" style={{ fontSize: 16 }}>{gateway.displayName}</div>
          <div className="page-subtitle">
            {gateway.connected
              ? `Connected · key ending ${gateway.apiKeyLast4 ?? '••••'}${gateway.sandbox ? ' · sandbox' : ''}`
              : 'Not connected'}
          </div>
        </div>
        {gateway.connected && !editing && (
          <div style={{ display: 'flex', gap: 8 }}>
            <button type="button" className="btn btn-secondary btn-sm" onClick={() => setEditing(true)}>Replace credentials</button>
            <button type="button" className="btn btn-ghost btn-sm" onClick={() => disconnect.mutate()} disabled={disconnect.isPending}>
              Disconnect
            </button>
          </div>
        )}
      </div>

      {gateway.webhookSetupNote && gateway.webhookUrl && (
        <div style={{ marginTop: 12, fontSize: 12 }}>
          <div style={{ color: 'var(--muted)' }}>{gateway.webhookSetupNote}</div>
          <code style={{ display: 'block', marginTop: 4, overflowWrap: 'anywhere' }}>{gateway.webhookUrl}</code>
        </div>
      )}

      {editing && (
        <form
          style={{ display: 'grid', gap: 12, marginTop: 16, maxWidth: 420 }}
          onSubmit={e => {
            e.preventDefault()
            save.mutate()
          }}
        >
          <p style={{ fontSize: 12, color: 'var(--muted)' }}>
            Use your own {gateway.displayName} account. Payments go straight to you; credentials are stored encrypted and are never shown again.
          </p>
          <label>
            <div className="form-label">{gateway.apiKeyLabel}</div>
            <input className="input" type="password" autoComplete="off" value={apiKey} onChange={e => setApiKey(e.target.value)} required />
          </label>
          {gateway.secretLabel && (
            <label>
              <div className="form-label">{gateway.secretLabel}</div>
              <input className="input" type="password" autoComplete="off" value={salt} onChange={e => setSalt(e.target.value)} />
            </label>
          )}
          {gateway.supportsSandboxToggle && (
            <label style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
              <input type="checkbox" checked={sandbox} onChange={e => setSandbox(e.target.checked)} />
              Sandbox / test mode
            </label>
          )}
          {error && <div role="alert" className="form-error">{error}</div>}
          <div style={{ display: 'flex', gap: 8 }}>
            <button type="submit" className="btn btn-primary btn-sm" disabled={save.isPending || !apiKey.trim()}>
              {save.isPending ? 'Saving…' : 'Save & enable'}
            </button>
            {gateway.connected && (
              <button type="button" className="btn btn-secondary btn-sm" onClick={() => setEditing(false)}>Cancel</button>
            )}
          </div>
        </form>
      )}
    </div>
  )
}

export function PaymentGatewaysSettingsPage() {
  const { data: gateways, isLoading } = useQuery({
    queryKey: QUERY_KEY,
    queryFn: async () => (await apiClient.get<GatewayStatus[]>('/api/settings/payment-gateways')).data,
  })

  return (
    <AppShell title="Settings" subtitle="Payment gateways">
      <div className="page-header">
        <div>
          <div className="page-title">Payment gateways</div>
          <div className="page-subtitle">Connect your own gateway account so clients can pay your invoices online.</div>
        </div>
      </div>
      {isLoading && <div className="card">Loading…</div>}
      {gateways?.map(g => <GatewayCard key={g.provider} gateway={g} />)}
    </AppShell>
  )
}
