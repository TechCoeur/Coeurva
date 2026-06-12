import { useState } from 'react'
import { Link } from 'react-router-dom'
import { apiClient } from '../../services/apiClient'

export interface OverdueAlertData {
  invoiceId: string
  invoiceNumber: string
  clientName: string | null
  amount: number
  currency: string
  dueDate: string | null
  daysOverdue: number
}

function formatAmount(amount: number, currency: string) {
  return currency + ' ' + amount.toLocaleString('en-PH', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

export function OverdueAlertItem({ item }: { item: OverdueAlertData }) {
  const [sending, setSending] = useState(false)
  const [sent, setSent] = useState(false)

  const handleSendReminder = async () => {
    setSending(true)
    try {
      await apiClient.post(`/invoices/${item.invoiceId}/send-reminder`)
      setSent(true)
    } finally {
      setSending(false)
    }
  }

  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 12, padding: '10px 0', borderBottom: '1px solid var(--border)' }}>
      <div style={{ flex: 1, minWidth: 0 }}>
        <div style={{ display: 'flex', alignItems: 'center', gap: 6, flexWrap: 'wrap' }}>
          <Link
            to={`/invoices/${item.invoiceId}`}
            style={{ fontWeight: 500, fontSize: 13, color: 'var(--foreground)', textDecoration: 'none' }}
          >
            {item.clientName ?? 'Unknown client'}
          </Link>
          <span style={{ color: 'var(--muted)', fontSize: 12 }}>·</span>
          <Link
            to={`/invoices/${item.invoiceId}`}
            style={{ fontSize: 12, color: 'var(--muted)', textDecoration: 'none', fontFamily: 'var(--font-mono, monospace)' }}
          >
            {item.invoiceNumber}
          </Link>
        </div>
        <div style={{ fontSize: 12, color: 'var(--muted)', marginTop: 2 }}>
          {formatAmount(item.amount, item.currency)}
        </div>
      </div>

      <span style={{
        fontSize: 11,
        fontWeight: 600,
        color: '#dc2626',
        background: '#fef2f2',
        border: '1px solid #fecaca',
        borderRadius: 9999,
        padding: '2px 8px',
        whiteSpace: 'nowrap',
        flexShrink: 0,
      }}>
        {item.daysOverdue}d overdue
      </span>

      <button
        onClick={handleSendReminder}
        disabled={sending || sent}
        style={{
          fontSize: 12,
          padding: '4px 10px',
          borderRadius: 6,
          border: '1px solid var(--border)',
          background: sent ? '#f0fdf4' : 'var(--card)',
          color: sent ? '#16a34a' : 'var(--foreground)',
          cursor: sending || sent ? 'default' : 'pointer',
          whiteSpace: 'nowrap',
          flexShrink: 0,
          display: 'flex',
          alignItems: 'center',
          gap: 4,
        }}
      >
        {sending ? (
          <>
            <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" style={{ animation: 'spin 0.8s linear infinite' }}>
              <path d="M21 12a9 9 0 1 1-6.219-8.56"/>
            </svg>
            Sending…
          </>
        ) : sent ? (
          <>
            <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="#16a34a" strokeWidth="2.5" strokeLinecap="round" strokeLinejoin="round">
              <polyline points="20 6 9 17 4 12"/>
            </svg>
            Sent ✓
          </>
        ) : (
          'Send Reminder'
        )}
      </button>
    </div>
  )
}
