import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { useToast } from '../../contexts/ToastContext'

interface RatesResponse {
  rates: Record<string, number>
  lastUpdated: string | null
}

const RATES_QUERY_KEY = ['currency-rates'] as const
const STALE_THRESHOLD_HOURS = 25

export function CurrenciesSettingsPage() {
  const toast = useToast()
  const queryClient = useQueryClient()
  const [refreshing, setRefreshing] = useState(false)

  const { data, isLoading } = useQuery({
    queryKey: RATES_QUERY_KEY,
    queryFn: async () => {
      const res = await apiClient.get<RatesResponse>('/api/currency/rates')
      return res.data
    },
  })

  const isStale = data?.lastUpdated
    ? (Date.now() - new Date(data.lastUpdated).getTime()) / (1000 * 60 * 60) > STALE_THRESHOLD_HOURS
    : false

  const refreshRates = async () => {
    setRefreshing(true)
    try {
      await apiClient.post('/api/currency/rates/refresh')
      await queryClient.invalidateQueries({ queryKey: RATES_QUERY_KEY })
      toast.success('Exchange rates refreshed.')
    } catch {
      toast.error('Failed to refresh exchange rates.')
    } finally {
      setRefreshing(false)
    }
  }

  const rateEntries = Object.entries(data?.rates ?? {}).filter(([code]) => code !== 'PHP')

  return (
    <AppShell title="Settings" subtitle="Currency exchange rates">
      <div className="page-header">
        <div>
          <div className="page-title">Currencies</div>
          <div className="page-subtitle">
            Daily exchange rates against PHP, sourced from ExchangeRate-API.
          </div>
        </div>
        <button className="btn btn-primary" onClick={refreshRates} disabled={refreshing}>
          {refreshing ? 'Refreshing…' : 'Refresh Now'}
        </button>
      </div>

      {isStale && (
        <div className="card" style={{ padding: '12px 16px', marginBottom: 16, color: 'var(--error, #e53e3e)' }}>
          Exchange rates haven't updated in over {STALE_THRESHOLD_HOURS} hours.
        </div>
      )}

      <div className="card" style={{ maxWidth: 600, padding: 0, overflow: 'hidden' }}>
        <div style={{ padding: '16px 20px', borderBottom: '0.5px solid var(--border)' }}>
          <div style={{ fontWeight: 600, fontSize: 13 }}>Current rates (1 PHP =)</div>
          <div style={{ fontSize: 12, color: 'var(--muted, #718096)', marginTop: 4 }}>
            {data?.lastUpdated ? `Last updated ${new Date(data.lastUpdated).toLocaleString()}` : 'Never updated'}
          </div>
        </div>

        <div className="table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                <th>Currency</th>
                <th className="col-right">Rate</th>
              </tr>
            </thead>
            <tbody>
              {isLoading && (
                <tr><td colSpan={2}>Loading…</td></tr>
              )}
              {!isLoading && rateEntries.length === 0 && (
                <tr><td colSpan={2}>No exchange rates available yet.</td></tr>
              )}
              {rateEntries.map(([code, rate]) => (
                <tr key={code}>
                  <td>{code}</td>
                  <td className="col-right">{rate.toFixed(6)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </AppShell>
  )
}
