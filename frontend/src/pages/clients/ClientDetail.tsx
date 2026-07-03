import { useState } from 'react'
import { useParams } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { ClientFormPanel } from '../../components/clients/ClientFormPanel'

interface ClientInvoiceHistoryItem {
  id: string
  invoiceNumber: string
  status: string
  currency: string
  amount: number
  issuedDate: string
  dueDate: string | null
}

interface ClientDetailResponse {
  id: string
  name: string
  email: string | null
  phone: string | null
  address: string | null
  tin: string | null
  notes: string | null
  createdAt: string
  summary: {
    invoiceCount: number
    totalBilled: number
    totalPaid: number
    outstanding: number
  }
  invoices: ClientInvoiceHistoryItem[]
}

const STATUS_TAG: Record<string, string> = {
  draft: 'tag-draft',
  sent: 'tag-sent',
  viewed: 'tag-viewed',
  paid: 'tag-paid',
  overdue: 'tag-overdue',
}

export function ClientDetail() {
  const { id } = useParams<{ id: string }>()
  const queryClient = useQueryClient()
  const [editing, setEditing] = useState(false)

  const { data: client, isLoading } = useQuery({
    queryKey: ['clients', id],
    queryFn: async () => {
      const res = await apiClient.get<ClientDetailResponse>(`/clients/${id}`)
      return res.data
    },
    enabled: Boolean(id),
  })

  const formatMoney = (n: number, currency = 'PHP') =>
    n.toLocaleString('en-PH', { style: 'currency', currency })

  if (isLoading || !client) {
    return (
      <AppShell title="Client" subtitle="Loading…">
        <div className="card">Loading…</div>
      </AppShell>
    )
  }

  return (
    <AppShell title={client.name} subtitle="Client details">
      <div className="card">
        <div className="card-header">
          <div className="card-title">Client Info</div>
          <button className="card-action" onClick={() => setEditing(true)}>Edit</button>
        </div>
        <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 16, fontSize: 13 }}>
          <div><strong>Email:</strong> {client.email ?? '—'}</div>
          <div><strong>Phone:</strong> {client.phone ?? '—'}</div>
          <div><strong>Address:</strong> {client.address ?? '—'}</div>
          <div><strong>TIN:</strong> {client.tin ?? '—'}</div>
          <div style={{ gridColumn: '1 / -1' }}><strong>Notes:</strong> {client.notes ?? '—'}</div>
        </div>
      </div>

      <div style={{ display: 'grid', gridTemplateColumns: 'repeat(3, 1fr)', gap: 16, margin: '16px 0' }}>
        <div className="card">
          <div className="card-title">Total Billed</div>
          <div style={{ fontSize: 20, fontWeight: 600 }}>{formatMoney(client.summary.totalBilled)}</div>
        </div>
        <div className="card">
          <div className="card-title">Total Paid</div>
          <div style={{ fontSize: 20, fontWeight: 600 }}>{formatMoney(client.summary.totalPaid)}</div>
        </div>
        <div className="card">
          <div className="card-title">Outstanding</div>
          <div style={{ fontSize: 20, fontWeight: 600 }}>{formatMoney(client.summary.outstanding)}</div>
        </div>
      </div>

      <div className="card">
        <div className="card-header">
          <div className="card-title">Invoice History</div>
        </div>
        <div className="table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                <th>Invoice #</th>
                <th>Status</th>
                <th>Issued</th>
                <th>Due</th>
                <th className="col-right">Amount</th>
              </tr>
            </thead>
            <tbody>
              {client.invoices.length === 0 && (
                <tr><td colSpan={5}>No invoices yet.</td></tr>
              )}
              {client.invoices.map((inv) => (
                <tr key={inv.id}>
                  <td>{inv.invoiceNumber}</td>
                  <td><span className={`tag ${STATUS_TAG[inv.status] ?? 'tag-draft'}`}>{inv.status}</span></td>
                  <td>{new Date(inv.issuedDate).toLocaleDateString()}</td>
                  <td>{inv.dueDate ? new Date(inv.dueDate).toLocaleDateString() : '—'}</td>
                  <td className="col-right">{formatMoney(inv.amount, inv.currency)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {editing && (
        <ClientFormPanel
          client={client}
          onClose={() => setEditing(false)}
          onSaved={() => queryClient.invalidateQueries({ queryKey: ['clients', id] })}
        />
      )}
    </AppShell>
  )
}
