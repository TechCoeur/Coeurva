import { Link } from 'react-router-dom'
import { formatRelativeTime } from '../../utils/time'
import { formatCurrencyFull } from '../../utils/currency'

export interface ActivityItemData {
  eventType: string
  description: string
  amount: number
  currency: string | null
  entityId: string
  entityType: string
  createdAt: string
}

function InvoiceIcon() {
  return (
    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
      <path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/>
      <polyline points="14 2 14 8 20 8"/>
      <line x1="16" y1="13" x2="8" y2="13"/>
      <line x1="16" y1="17" x2="8" y2="17"/>
      <polyline points="10 9 9 9 8 9"/>
    </svg>
  )
}

function PaymentIcon() {
  return (
    <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round">
      <line x1="12" y1="1" x2="12" y2="23"/>
      <path d="M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6"/>
    </svg>
  )
}

interface Props {
  item: ActivityItemData
}

export function ActivityItem({ item }: Props) {
  const isInvoice = item.entityType === 'invoice'
  const to = isInvoice ? `/invoices/${item.entityId}` : `/payments/${item.entityId}`
  const amountCentavos = Math.round(item.amount * 100)

  return (
    <Link
      to={to}
      style={{
        display: 'flex',
        alignItems: 'center',
        gap: 12,
        padding: '10px 12px',
        borderRadius: 6,
        textDecoration: 'none',
        color: 'inherit',
        transition: 'background 0.1s',
      }}
      onMouseEnter={e => (e.currentTarget.style.background = '#f9fafb')}
      onMouseLeave={e => (e.currentTarget.style.background = 'transparent')}
    >
      <span style={{ color: isInvoice ? '#6366f1' : '#10b981', flexShrink: 0 }}>
        {isInvoice ? <InvoiceIcon /> : <PaymentIcon />}
      </span>

      <span style={{ flex: 1, minWidth: 0 }}>
        <span style={{ display: 'block', fontSize: 13, fontWeight: 500, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
          {item.description}
        </span>
        <span style={{ display: 'block', fontSize: 11, color: 'var(--muted)' }}>
          {formatRelativeTime(new Date(item.createdAt))}
        </span>
      </span>

      <span style={{ fontSize: 13, fontWeight: 600, flexShrink: 0, color: isInvoice ? '#374151' : '#059669' }}>
        {formatCurrencyFull(amountCentavos)}
      </span>
    </Link>
  )
}
