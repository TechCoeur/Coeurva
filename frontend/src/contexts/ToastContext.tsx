import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react'

type ToastType = 'success' | 'error' | 'info'

interface Toast {
  id: string
  message: string
  type: ToastType
}

interface ToastContextValue {
  toasts: Toast[]
  showToast: (message: string, type?: ToastType) => void
}

const ToastContext = createContext<ToastContextValue | null>(null)

export function ToastProvider({ children }: { children: ReactNode }) {
  const [toasts, setToasts] = useState<Toast[]>([])

  const showToast = useCallback((message: string, type: ToastType = 'info') => {
    const id = crypto.randomUUID()
    setToasts(prev => [...prev, { id, message, type }])
    setTimeout(() => setToasts(prev => prev.filter(t => t.id !== id)), 4000)
  }, [])

  return (
    <ToastContext.Provider value={{ toasts, showToast }}>
      {children}
      <div style={{
        position: 'fixed', bottom: 24, right: 24,
        display: 'flex', flexDirection: 'column', gap: 8, zIndex: 9999,
      }}>
        {toasts.map(t => (
          <div key={t.id} style={{
            padding: '10px 16px',
            borderRadius: 6,
            fontSize: 13,
            fontWeight: 500,
            maxWidth: 360,
            boxShadow: '0 4px 12px rgba(0,0,0,0.15)',
            background: t.type === 'success'
              ? 'var(--success-bg)' : t.type === 'error'
              ? 'var(--danger-bg)' : 'var(--info-bg)',
            color: t.type === 'success'
              ? 'var(--success-fg)' : t.type === 'error'
              ? 'var(--danger-fg)' : 'var(--info-fg)',
            border: `1px solid ${t.type === 'success'
              ? 'var(--success-bd)' : t.type === 'error'
              ? 'var(--danger-bd)' : 'var(--info-bd)'}`,
          }}>
            {t.message}
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  )
}

// eslint-disable-next-line react-refresh/only-export-components
export function useToast() {
  const ctx = useContext(ToastContext)
  if (!ctx) throw new Error('useToast must be used within ToastProvider')
  const { showToast } = ctx
  return useMemo(() => ({
    success: (message: string) => showToast(message, 'success'),
    error:   (message: string) => showToast(message, 'error'),
    info:    (message: string) => showToast(message, 'info'),
  }), [showToast])
}
