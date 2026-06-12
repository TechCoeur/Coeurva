import { useNavigate } from 'react-router-dom'
import { usePermissions } from '../../hooks/usePermissions'
import { useModal } from '../../contexts/ModalContext'

export function QuickActions() {
  const { can } = usePermissions()
  const navigate = useNavigate()
  const { openModal } = useModal()

  const showInvoice = can('create:invoice')
  const showPayment = can('record:payment')
  const showExpense = can('create:expense')

  if (!showInvoice && !showPayment && !showExpense) return null

  return (
    <div className="quick-actions">
      {showInvoice && (
        <button
          className="quick-action-btn"
          onClick={() => navigate('/invoices/new')}
        >
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            <circle cx="12" cy="12" r="10" />
            <line x1="12" y1="8" x2="12" y2="16" />
            <line x1="8" y1="12" x2="16" y2="12" />
          </svg>
          New Invoice
        </button>
      )}
      {showPayment && (
        <button
          className="quick-action-btn"
          onClick={() => openModal('RecordPayment')}
        >
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            <rect x="1" y="4" width="22" height="16" rx="2" ry="2" />
            <line x1="1" y1="10" x2="23" y2="10" />
          </svg>
          Record Payment
        </button>
      )}
      {showExpense && (
        <button
          className="quick-action-btn"
          onClick={() => navigate('/expenses/new')}
        >
          <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
            <path d="M4 2v20l2-1 2 1 2-1 2 1 2-1 2 1 2-1 2 1V2l-2 1-2-1-2 1-2-1-2 1-2-1-2 1-2-1z" />
            <line x1="9" y1="9" x2="15" y2="9" />
            <line x1="9" y1="13" x2="15" y2="13" />
          </svg>
          Add Expense
        </button>
      )}
    </div>
  )
}
