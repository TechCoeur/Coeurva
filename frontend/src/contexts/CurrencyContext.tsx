import {
  createContext,
  useCallback,
  useContext,
  useEffect,
  useState,
  type ReactNode,
} from 'react'
import { supabase } from '../lib/supabase'
import { formatCurrency as formatCurrencyUtil, convertToPhp as convertToPhpUtil } from '../utils/currency'

interface CurrencyContextValue {
  rates: Record<string, number>
  loading: boolean
  formatCurrency: (centavos: number, currency: string) => string
  convertToPhp: (centavos: number, currency: string) => number
}

const CurrencyContext = createContext<CurrencyContextValue | null>(null)

export function CurrencyProvider({ children }: { children: ReactNode }) {
  const [rates, setRates] = useState<Record<string, number>>({ PHP: 1 })
  const [loading, setLoading] = useState(true)

  useEffect(() => {
    let cancelled = false

    async function loadRates() {
      const { data: { session } } = await supabase.auth.getSession()
      if (!session) {
        if (!cancelled) setLoading(false)
        return
      }

      try {
        const res = await fetch(`${import.meta.env.VITE_API_URL}/api/currency/rates`, {
          headers: { Authorization: `Bearer ${session.access_token}` },
        })
        if (!res.ok) throw new Error('rates fetch failed')
        // API returns { rates, lastUpdated }; tolerate the legacy flat map too.
        const body = (await res.json()) as { rates?: Record<string, number> } & Record<string, number>
        const data = (body.rates ?? body) as Record<string, number>
        if (!cancelled) setRates(data)
      } catch {
        // keep default { PHP: 1 } fallback
      } finally {
        if (!cancelled) setLoading(false)
      }
    }

    loadRates()
    return () => {
      cancelled = true
    }
  }, [])

  const formatCurrency = useCallback(
    (centavos: number, currency: string) => formatCurrencyUtil(centavos, currency),
    [],
  )

  const convertToPhp = useCallback(
    (centavos: number, currency: string) => convertToPhpUtil(centavos, currency, rates),
    [rates],
  )

  return (
    <CurrencyContext.Provider value={{ rates, loading, formatCurrency, convertToPhp }}>
      {children}
    </CurrencyContext.Provider>
  )
}

// eslint-disable-next-line react-refresh/only-export-components
export function useCurrency() {
  const ctx = useContext(CurrencyContext)
  if (!ctx) throw new Error('useCurrency must be used within CurrencyProvider')
  return ctx
}
