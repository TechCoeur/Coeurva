import { useCallback, useEffect, useState } from 'react'
import { supabase } from '../lib/supabase'

const STORAGE_KEY = 'coeurva_tenant'

export interface TenantInfo {
  id: string
  slug: string
  name: string
  logoUrl: string | null
  defaultCurrency: string
}

function loadFromStorage(): TenantInfo | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    return raw ? (JSON.parse(raw) as TenantInfo) : null
  } catch {
    return null
  }
}

function saveToStorage(tenant: TenantInfo) {
  localStorage.setItem(STORAGE_KEY, JSON.stringify(tenant))
}

export function useTenant() {
  const [tenant, setTenantState] = useState<TenantInfo | null>(loadFromStorage)
  const [loading, setLoading] = useState(false)

  const refresh = useCallback(async () => {
    const { data: { session } } = await supabase.auth.getSession()
    if (!session) return

    const slug = loadFromStorage()?.slug
    if (!slug) return

    setLoading(true)
    try {
      const res = await fetch(`${import.meta.env.VITE_API_URL}/api/settings/profile`, {
        headers: {
          Authorization: `Bearer ${session.access_token}`,
          'X-Tenant-Slug': slug,
        },
      })
      if (!res.ok) return

      const data = await res.json()
      const updated: TenantInfo = {
        id: tenant?.id ?? '',
        slug,
        name: data.businessName,
        logoUrl: data.logoUrl ?? null,
        defaultCurrency: data.defaultCurrency,
      }
      saveToStorage(updated)
      setTenantState(updated)
    } finally {
      setLoading(false)
    }
  }, [tenant?.id])

  const setTenant = useCallback((info: TenantInfo) => {
    saveToStorage(info)
    setTenantState(info)
  }, [])

  useEffect(() => {
    // Sync logo URL update back to state after logo upload
    const stored = loadFromStorage()
    if (stored && stored.logoUrl !== tenant?.logoUrl) {
      setTenantState(stored)
    }
  }, []) // eslint-disable-line react-hooks/exhaustive-deps

  return { tenant, loading, refresh, setTenant }
}
