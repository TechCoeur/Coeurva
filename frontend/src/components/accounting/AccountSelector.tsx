import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { apiClient } from '../../services/apiClient'

interface ChartOfAccount {
  id: string
  accountCode: string
  accountName: string
  accountType: string
}

interface Props {
  value: string
  onChange: (id: string) => void
  placeholder?: string
  disabled?: boolean
  error?: string
}

export function AccountSelector({ value, onChange, placeholder = 'Select account', disabled, error }: Props) {
  const [accounts, setAccounts] = useState<ChartOfAccount[]>([])
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const [rect, setRect] = useState<DOMRect | null>(null)
  const buttonRef = useRef<HTMLButtonElement>(null)
  const dropdownRef = useRef<HTMLDivElement>(null)

  useEffect(() => {
    apiClient.get<ChartOfAccount[]>('/chart-of-accounts', { params: { isActive: true } })
      .then(r => setAccounts(r.data))
      .catch(() => setAccounts([]))
  }, [])

  // Close on outside click
  useEffect(() => {
    if (!open) return
    const handler = (e: MouseEvent) => {
      const target = e.target as Node
      if (
        !buttonRef.current?.contains(target) &&
        !dropdownRef.current?.contains(target)
      ) {
        setOpen(false)
        setSearch('')
      }
    }
    document.addEventListener('mousedown', handler)
    return () => document.removeEventListener('mousedown', handler)
  }, [open])

  // Recompute position whenever open changes
  useLayoutEffect(() => {
    if (open && buttonRef.current) {
      setRect(buttonRef.current.getBoundingClientRect())
    }
  }, [open])

  const selected = accounts.find(a => a.id === value)
  const filtered = accounts.filter(a =>
    a.accountCode.toLowerCase().includes(search.toLowerCase()) ||
    a.accountName.toLowerCase().includes(search.toLowerCase())
  )

  return (
    <div style={{ position: 'relative' }}>
      <button
        ref={buttonRef}
        type="button"
        disabled={disabled}
        onClick={() => { setOpen(o => !o); setSearch('') }}
        className={`form-input${error ? ' input-error' : ''}`}
        style={{ width: '100%', textAlign: 'left', display: 'flex', justifyContent: 'space-between', alignItems: 'center', cursor: 'pointer' }}
      >
        {selected
          ? <span><span className="mono" style={{ color: 'var(--muted)', marginRight: 8, fontSize: 12 }}>{selected.accountCode}</span>{selected.accountName}</span>
          : <span style={{ color: 'var(--muted)' }}>{placeholder}</span>}
        <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><polyline points="6 9 12 15 18 9"/></svg>
      </button>

      {open && rect && createPortal(
        <div
          ref={dropdownRef}
          style={{
            position: 'fixed',
            top: rect.bottom + 4,
            left: rect.left,
            width: rect.width,
            zIndex: 9999,
            background: 'var(--surface, #fff)',
            border: '1px solid var(--border)',
            borderRadius: 8,
            boxShadow: '0 4px 16px rgba(0,0,0,0.12)',
            overflow: 'hidden',
          }}
        >
          <div style={{ padding: '8px 10px', borderBottom: '1px solid var(--border)' }}>
            <input
              autoFocus
              type="text"
              style={{
                width: '100%',
                fontSize: 13,
                border: 'none',
                outline: 'none',
                background: 'transparent',
                color: 'var(--text, #1C1C2A)',
                fontFamily: 'inherit',
              }}
              placeholder="Search accounts…"
              value={search}
              onChange={e => setSearch(e.target.value)}
            />
          </div>
          <div style={{ maxHeight: 240, overflowY: 'auto' }}>
            {filtered.length === 0 && (
              <div style={{ padding: '12px', color: 'var(--muted)', fontSize: 13 }}>No accounts found.</div>
            )}
            {filtered.map(a => (
              <button
                key={a.id}
                type="button"
                onClick={() => { onChange(a.id); setOpen(false); setSearch('') }}
                style={{
                  display: 'flex',
                  alignItems: 'center',
                  gap: 8,
                  width: '100%',
                  padding: '8px 12px',
                  background: a.id === value ? 'var(--surface-2)' : 'transparent',
                  border: 'none',
                  cursor: 'pointer',
                  textAlign: 'left',
                  fontSize: 13,
                  color: 'var(--text, #1C1C2A)',
                  fontFamily: 'inherit',
                }}
              >
                <span className="mono" style={{ color: 'var(--muted)', fontSize: 11, minWidth: 48 }}>{a.accountCode}</span>
                <span>{a.accountName}</span>
                <span style={{ marginLeft: 'auto', fontSize: 11, color: 'var(--muted)' }}>{a.accountType}</span>
              </button>
            ))}
          </div>
        </div>,
        document.body
      )}

      {error && <div className="field-error">{error}</div>}
    </div>
  )
}
