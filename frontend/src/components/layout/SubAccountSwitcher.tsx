import { useEffect, useRef, useState } from 'react'
import { useAuth } from '../../contexts/AuthContext'
import { apiClient } from '../../services/apiClient'
import { useSubAccountStore } from '../../stores/subAccountStore'

interface SubAccount {
  id: string
  name: string
}

export function SubAccountSwitcher() {
  const { role } = useAuth()
  const { activeSubAccountId, setActiveSubAccount } = useSubAccountStore()
  const [subAccounts, setSubAccounts] = useState<SubAccount[]>([])
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (role !== 'owner') return
    apiClient.get<SubAccount[]>('/api/sub-accounts')
      .then(r => setSubAccounts(r.data))
      .catch(() => setSubAccounts([]))
  }, [role])

  useEffect(() => {
    function handleClickOutside(e: MouseEvent) {
      if (ref.current && !ref.current.contains(e.target as Node)) {
        setOpen(false)
      }
    }
    document.addEventListener('mousedown', handleClickOutside)
    return () => document.removeEventListener('mousedown', handleClickOutside)
  }, [])

  if (subAccounts.length === 0) return null

  const activeName = activeSubAccountId
    ? (subAccounts.find(s => s.id === activeSubAccountId)?.name ?? 'Sub-Account')
    : 'All Accounts'

  return (
    <div ref={ref} style={{ position: 'relative' }}>
      <button
        className="topbar-badge"
        onClick={() => setOpen(o => !o)}
        style={{ cursor: 'pointer', display: 'flex', alignItems: 'center', gap: 4 }}
        aria-haspopup="listbox"
        aria-expanded={open}
      >
        {activeName}
        <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2">
          <polyline points="6 9 12 15 18 9" />
        </svg>
      </button>

      {open && (
        <ul
          role="listbox"
          style={{
            position: 'absolute',
            top: '110%',
            right: 0,
            background: 'var(--surface, #fff)',
            border: '1px solid var(--border, #e2e8f0)',
            borderRadius: 8,
            boxShadow: '0 4px 16px rgba(0,0,0,0.12)',
            minWidth: 180,
            zIndex: 100,
            listStyle: 'none',
            margin: 0,
            padding: '4px 0',
          }}
        >
          <li
            role="option"
            aria-selected={activeSubAccountId === null}
            onClick={() => { setActiveSubAccount(null); setOpen(false) }}
            style={{
              padding: '8px 14px',
              cursor: 'pointer',
              fontWeight: activeSubAccountId === null ? 600 : 400,
            }}
          >
            All Accounts
          </li>
          {subAccounts.map(sa => (
            <li
              key={sa.id}
              role="option"
              aria-selected={activeSubAccountId === sa.id}
              onClick={() => { setActiveSubAccount(sa.id); setOpen(false) }}
              style={{
                padding: '8px 14px',
                cursor: 'pointer',
                fontWeight: activeSubAccountId === sa.id ? 600 : 400,
              }}
            >
              {sa.name}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
