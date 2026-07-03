import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { ClientFormPanel, type ClientFormValues } from '../../components/clients/ClientFormPanel'

export interface ClientListItem {
  id: string
  name: string
  email: string | null
  phone: string | null
  tin: string | null
  outstanding: number
}

interface ClientListResponse {
  items: ClientListItem[]
  total: number
  page: number
  limit: number
}

const CLIENTS_QUERY_KEY = ['clients'] as const

export function ClientList() {
  const queryClient = useQueryClient()
  const [search, setSearch] = useState('')
  const [panelClient, setPanelClient] = useState<ClientFormValues | null>(null)
  const [panelOpen, setPanelOpen] = useState(false)

  const { data, isLoading } = useQuery({
    queryKey: [...CLIENTS_QUERY_KEY, search],
    queryFn: async () => {
      const res = await apiClient.get<ClientListResponse>('/clients', { params: { search } })
      return res.data
    },
  })

  const refresh = () => queryClient.invalidateQueries({ queryKey: CLIENTS_QUERY_KEY })

  const handleArchive = async (client: ClientListItem) => {
    if (!confirm(`Archive ${client.name}? They will no longer appear in the client list.`)) return
    await apiClient.patch(`/clients/${client.id}`, { archive: true })
    refresh()
  }

  const openNew = () => {
    setPanelClient(null)
    setPanelOpen(true)
  }

  const openEdit = (client: ClientListItem) => {
    setPanelClient({ id: client.id, name: client.name, email: client.email, phone: client.phone, tin: client.tin })
    setPanelOpen(true)
  }

  const formatMoney = (n: number) => n.toLocaleString('en-PH', { style: 'currency', currency: 'PHP' })

  return (
    <AppShell title="Clients" subtitle="Manage your client address book">
      <div className="page-header">
        <input
          className="form-input"
          style={{ maxWidth: 320 }}
          placeholder="Search by name or email…"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        <button className="btn btn-primary" onClick={openNew}>New Client</button>
      </div>

      <div className="card">
        <div className="table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                <th>Name</th>
                <th>Email</th>
                <th>Phone</th>
                <th>TIN</th>
                <th className="col-right">Outstanding</th>
                <th className="col-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {isLoading && (
                <tr><td colSpan={6}>Loading…</td></tr>
              )}
              {!isLoading && data?.items.length === 0 && (
                <tr><td colSpan={6}>No clients found.</td></tr>
              )}
              {data?.items.map((client) => (
                <tr key={client.id}>
                  <td><Link className="link" to={`/clients/${client.id}`}>{client.name}</Link></td>
                  <td>{client.email ?? '—'}</td>
                  <td>{client.phone ?? '—'}</td>
                  <td>{client.tin ?? '—'}</td>
                  <td className="col-right">{formatMoney(client.outstanding)}</td>
                  <td className="col-right">
                    <button className="btn btn-ghost btn-sm" onClick={() => openEdit(client)}>Edit</button>
                    <button className="btn btn-ghost btn-sm" onClick={() => handleArchive(client)}>Archive</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>

      {panelOpen && (
        <ClientFormPanel
          client={panelClient}
          onClose={() => setPanelOpen(false)}
          onSaved={refresh}
        />
      )}
    </AppShell>
  )
}
