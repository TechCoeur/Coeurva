import { useCallback, useEffect, useRef, useState } from 'react'
import { apiClient } from '../../services/apiClient'
import { supabase } from '../../lib/supabase'
import { useTenant } from '../../hooks/useTenant'
import { ActivityItem, type ActivityItemData } from './ActivityItem'

function SkeletonRow() {
  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 12, padding: '10px 12px' }}>
      <div style={{ width: 16, height: 16, borderRadius: '50%', background: '#e5e7eb', flexShrink: 0 }} />
      <div style={{ flex: 1, display: 'flex', flexDirection: 'column', gap: 6 }}>
        <div style={{ height: 12, width: '60%', borderRadius: 3, background: '#e5e7eb' }} />
        <div style={{ height: 10, width: '30%', borderRadius: 3, background: '#e5e7eb' }} />
      </div>
      <div style={{ width: 56, height: 12, borderRadius: 3, background: '#e5e7eb', flexShrink: 0 }} />
    </div>
  )
}

export function ActivityFeed() {
  const { tenant } = useTenant()
  const [items, setItems] = useState<ActivityItemData[]>([])
  const [loading, setLoading] = useState(true)
  const fetchedRef = useRef(false)

  const fetchActivity = useCallback(async () => {
    try {
      const res = await apiClient.get<ActivityItemData[]>('/api/dashboard/activity?limit=5')
      setItems(res.data)
    } catch {
      // silently fail — dashboard summary is the primary widget
    } finally {
      setLoading(false)
    }
  }, [])

  useEffect(() => {
    if (fetchedRef.current) return
    fetchedRef.current = true
    fetchActivity()
  }, [fetchActivity])

  useEffect(() => {
    if (!tenant?.id) return

    const channel = supabase
      .channel('activity-feed-realtime')
      .on(
        'postgres_changes',
        { event: '*', schema: 'public', table: 'invoices', filter: `tenant_id=eq.${tenant.id}` },
        () => fetchActivity()
      )
      .on(
        'postgres_changes',
        { event: '*', schema: 'public', table: 'payments', filter: `tenant_id=eq.${tenant.id}` },
        () => fetchActivity()
      )
      .subscribe()

    return () => { supabase.removeChannel(channel) }
  }, [tenant?.id, fetchActivity])

  return (
    <div style={{ display: 'flex', flexDirection: 'column' }}>
      {loading
        ? Array.from({ length: 5 }, (_, i) => <SkeletonRow key={i} />)
        : items.length === 0
          ? (
            <div style={{ padding: '24px 12px', textAlign: 'center', color: 'var(--muted)', fontSize: 13 }}>
              No recent activity
            </div>
          )
          : items.map(item => <ActivityItem key={`${item.entityType}-${item.entityId}`} item={item} />)
      }
    </div>
  )
}
