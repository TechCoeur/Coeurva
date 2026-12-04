import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { supabase } from '../../lib/supabase'
import { useAuth } from '../../contexts/AuthContext'
import { usePermissions } from '../../hooks/usePermissions'
import { SetRecurringModal } from '../../components/invoices/SetRecurringModal'
import { downloadInvoicePdf } from '../../services/invoicePdf'
import { PAYABLE_STATUSES, copyPaymentLink } from '../../utils/paymentLink'

export interface InvoiceListItem {
  id: string
  invoiceNumber: string
  clientId: string
  clientName: string | null
  status: string
  currency: string
  amount: number
  issuedDate: string
  dueDate: string | null
  remindersDisabled: boolean
  createdAt: string
  updatedAt: string
}

const STATUS_TAG: Record<string, string> = {
  draft: 'tag-draft',
  sent: 'tag-sent',
  viewed: 'tag-viewed',
  paid: 'tag-paid',
  overdue: 'tag-overdue',
}

function StatusBadge({ status }: { status: string }) {
  return (
    <span className={`tag ${STATUS_TAG[status] ?? 'tag-draft'}`}>
      {status.charAt(0).toUpperCase() + status.slice(1)}
    </span>
  )
}

const INVOICES_QUERY_KEY = ['invoices'] as const

export function InvoiceList() {
  const { can } = usePermissions()
  const { tenantId } = useAuth()
  const queryClient = useQueryClient()
  const [recurringTarget, setRecurringTarget] = useState<InvoiceListItem | null>(null)
  const [downloadingId, setDownloadingId] = useState<string | null>(null)
  const [copiedId, setCopiedId] = useState<string | null>(null)

  const handleCopyLink = async (inv: InvoiceListItem) => {
    await copyPaymentLink(inv.id)
    setCopiedId(inv.id)
    setTimeout(() => setCopiedId(current => (current === inv.id ? null : current)), 2000)
  }

  const handleDownload = async (inv: InvoiceListItem) => {
    setDownloadingId(inv.id)
    try {
      await downloadInvoicePdf(inv.id, inv.invoiceNumber)
    } finally {
      setDownloadingId(null)
    }
  }

  const toggleReminders = async (inv: InvoiceListItem) => {
    await apiClient.patch(`/invoices/${inv.id}/reminders`, { remindersDisabled: !inv.remindersDisabled })
    queryClient.setQueryData<InvoiceListItem[]>(INVOICES_QUERY_KEY, (current) =>
      current?.map((i) => (i.id === inv.id ? { ...i, remindersDisabled: !inv.remindersDisabled } : i)),
    )
  }

  const { data: invoices, isLoading } = useQuery({
    queryKey: INVOICES_QUERY_KEY,
    queryFn: async () => {
      const res = await apiClient.get<InvoiceListItem[]>('/invoices')
      return res.data
    },
  })

  useEffect(() => {
    if (!tenantId) return

    const channel = supabase
      .channel(`invoices-tenant-${tenantId}`)
      .on(
        'postgres_changes',
        { event: 'UPDATE', schema: 'public', table: 'invoices', filter: `tenant_id=eq.${tenantId}` },
        (payload) => {
          const updated = payload.new as Record<string, unknown>
          const id = updated.id as string

          queryClient.setQueryData<InvoiceListItem[]>(INVOICES_QUERY_KEY, (current) => {
            if (!current) return current
            return current.map((invoice) =>
              invoice.id === id
                ? {
                    ...invoice,
                    status: (updated.status as string) ?? invoice.status,
                    updatedAt: (updated.updated_at as string) ?? invoice.updatedAt,
                  }
                : invoice,
            )
          })
        },
      )
      .subscribe()

    return () => {
      supabase.removeChannel(channel)
    }
  }, [tenantId, queryClient])

  return (
    <AppShell title="Invoices" subtitle="All invoices">
      <div className="page-header">
        <div>
          <div className="page-title">Invoices</div>
          <div className="page-subtitle">{invoices?.length ?? 0} total</div>
        </div>
        <div style={{ display: 'flex', gap: 8 }}>
          <Link to="/invoices/recurring" className="btn btn-ghost btn-sm">Recurring invoices</Link>
          {can('create:invoice') && (
            <Link to="/invoices/new" className="btn btn-primary btn-sm">
              <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
              New invoice
            </Link>
          )}
        </div>
      </div>

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        <div className="table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                <th>Invoice #</th>
                <th>Client</th>
                <th>Issue date</th>
                <th>Due date</th>
                <th className="col-right">Amount</th>
                <th className="col-center">Status</th>
                <th className="col-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {isLoading && (
                <tr><td colSpan={7}>Loading…</td></tr>
              )}
              {!isLoading && invoices?.length === 0 && (
                <tr><td colSpan={7}>No invoices yet.</td></tr>
              )}
              {invoices?.map((inv) => (
                <tr key={inv.id}>
                  <td><Link to={`/invoices/${inv.id}`}>{inv.invoiceNumber}</Link></td>
                  <td>{inv.clientName ?? '—'}</td>
                  <td>{new Date(inv.issuedDate).toLocaleDateString()}</td>
                  <td>{inv.dueDate ? new Date(inv.dueDate).toLocaleDateString() : '—'}</td>
                  <td className="col-right">
                    <span className="amount-primary">{inv.currency} {inv.amount.toFixed(2)}</span>
                  </td>
                  <td className="col-center"><StatusBadge status={inv.status} /></td>
                  <td className="col-right">
                    <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
                      <button
                        className="btn btn-ghost btn-sm"
                        onClick={() => handleDownload(inv)}
                        disabled={downloadingId === inv.id}
                        title="Download PDF"
                      >
                        <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                          <path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4" /><polyline points="7 10 12 15 17 10" /><line x1="12" y1="15" x2="12" y2="3" />
                        </svg>
                      </button>
                      {(PAYABLE_STATUSES as readonly string[]).includes(inv.status) && (
                        <button
                          className="btn btn-ghost btn-sm"
                          onClick={() => handleCopyLink(inv)}
                          title="Copy payment link"
                          aria-label={`Copy payment link for ${inv.invoiceNumber}`}
                        >
                          {copiedId === inv.id ? (
                            'Copied!'
                          ) : (
                            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">
                              <rect x="8" y="2" width="8" height="4" rx="1" /><path d="M16 4h2a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2h2" />
                            </svg>
                          )}
                        </button>
                      )}
                      {can('create:invoice') && (
                        <>
                          <button className="btn btn-ghost btn-sm" onClick={() => setRecurringTarget(inv)}>
                            Set as recurring
                          </button>
                          <button className="btn btn-ghost btn-sm" onClick={() => toggleReminders(inv)}>
                            {inv.remindersDisabled ? 'Enable reminders' : 'Disable reminders'}
                          </button>
                        </>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {recurringTarget && (
        <SetRecurringModal
          invoiceId={recurringTarget.id}
          invoiceNumber={recurringTarget.invoiceNumber}
          onClose={() => setRecurringTarget(null)}
          onCreated={() => queryClient.invalidateQueries({ queryKey: ['recurring-schedules'] })}
        />
      )}
    </AppShell>
  )
}
