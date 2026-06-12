import { useCallback, useEffect, useRef, useState } from 'react'
import { apiClient } from '../../services/apiClient'
import { OverdueAlertItem, type OverdueAlertData } from './OverdueAlertItem'

function SkeletonRow() {
  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 12, padding: '10px 0', borderBottom: '1px solid var(--border)' }}>
      <div style={{ flex: 1, display: 'flex', flexDirection: 'column', gap: 6 }}>
        <div style={{ height: 13, width: '50%', borderRadius: 3, background: '#e5e7eb' }} />
        <div style={{ height: 11, width: '25%', borderRadius: 3, background: '#e5e7eb' }} />
      </div>
      <div style={{ width: 72, height: 20, borderRadius: 9999, background: '#fecaca' }} />
      <div style={{ width: 96, height: 28, borderRadius: 6, background: '#e5e7eb' }} />
    </div>
  )
}

interface Props {
  onCountChange?: (count: number) => void
}

export function OverdueAlerts({ onCountChange }: Props) {
  const [items, setItems] = useState<OverdueAlertData[]>([])
  const [loading, setLoading] = useState(true)
  const fetchedRef = useRef(false)

  const fetchOverdue = useCallback(async () => {
    try {
      const res = await apiClient.get<OverdueAlertData[]>('/api/dashboard/overdue')
      setItems(res.data)
      onCountChange?.(res.data.length)
    } catch {
      // silently fail
    } finally {
      setLoading(false)
    }
  }, [onCountChange])

  useEffect(() => {
    if (fetchedRef.current) return
    fetchedRef.current = true
    fetchOverdue()
  }, [fetchOverdue])

  if (loading) {
    return (
      <div className="card" style={{ marginBottom: 16 }}>
        <div className="card-header">
          <span className="card-title">Overdue invoices</span>
        </div>
        <div style={{ padding: '0 16px 4px' }}>
          {Array.from({ length: 3 }, (_, i) => <SkeletonRow key={i} />)}
        </div>
      </div>
    )
  }

  if (items.length === 0) {
    return (
      <div className="card" style={{ marginBottom: 16 }}>
        <div className="card-header">
          <span className="card-title">Overdue invoices</span>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 8, padding: '20px 16px', color: '#16a34a', fontSize: 13 }}>
          <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#16a34a" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            <path d="M22 11.08V12a10 10 0 1 1-5.93-9.14"/>
            <polyline points="22 4 12 14.01 9 11.01"/>
          </svg>
          All invoices are up to date
        </div>
      </div>
    )
  }

  return (
    <div className="card" style={{ marginBottom: 16 }}>
      <div className="card-header">
        <span className="card-title">Overdue invoices</span>
        <span style={{
          fontSize: 11,
          fontWeight: 600,
          color: '#dc2626',
          background: '#fef2f2',
          border: '1px solid #fecaca',
          borderRadius: 9999,
          padding: '2px 8px',
        }}>
          {items.length} overdue
        </span>
      </div>
      <div style={{ padding: '0 16px 4px' }}>
        {items.map(item => (
          <OverdueAlertItem key={item.invoiceId} item={item} />
        ))}
      </div>
    </div>
  )
}
