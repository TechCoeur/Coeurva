import React, { useEffect, useState } from 'react'
import { supabase } from '../../lib/supabase'
import { useTenant } from '../../hooks/useTenant'
import { AppShell } from '../../components/layout/AppShell'

interface AuditLogEntry {
  id: string
  userId: string | null
  action: string
  entityType: string
  entityId: string
  beforeSnapshot: string | null
  afterSnapshot: string | null
  ipAddress: string | null
  createdAt: string
}

interface AuditLogPage {
  items: AuditLogEntry[]
  total: number
  page: number
  limit: number
}

const ACTION_TYPES = [
  'invoice.created',
  'invoice.updated',
  'invoice.sent',
  'payment.recorded',
  'journal_entry.posted',
  'member.invited',
  'member.removed',
]

async function getHeaders(slug: string) {
  const { data: { session } } = await supabase.auth.getSession()
  if (!session) return null
  return {
    'Content-Type': 'application/json',
    Authorization: `Bearer ${session.access_token}`,
    'X-Tenant-Slug': slug,
  }
}

function formatTimestamp(iso: string) {
  return new Date(iso).toLocaleString()
}

function JsonDiff({ before, after }: { before: string | null; after: string | null }) {
  function parse(raw: string | null) {
    if (!raw) return null
    try { return JSON.parse(raw) } catch { return raw }
  }
  const b = parse(before)
  const a = parse(after)
  return (
    <div className="grid grid-cols-2 gap-2 text-xs font-mono">
      <div>
        <p className="text-gray-500 mb-1">Before</p>
        <pre className="bg-red-50 text-red-800 rounded p-2 overflow-auto max-h-40 whitespace-pre-wrap">
          {b ? JSON.stringify(b, null, 2) : '—'}
        </pre>
      </div>
      <div>
        <p className="text-gray-500 mb-1">After</p>
        <pre className="bg-green-50 text-green-800 rounded p-2 overflow-auto max-h-40 whitespace-pre-wrap">
          {a ? JSON.stringify(a, null, 2) : '—'}
        </pre>
      </div>
    </div>
  )
}

export function AuditLogPage() {
  const { tenant } = useTenant()

  const [entries, setEntries] = useState<AuditLogEntry[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const limit = 50

  const [filterUserId, setFilterUserId] = useState('')
  const [filterEntityType, setFilterEntityType] = useState('')
  const [filterDateFrom, setFilterDateFrom] = useState('')
  const [filterDateTo, setFilterDateTo] = useState('')

  const [expandedId, setExpandedId] = useState<string | null>(null)
  const [loading, setLoading] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function load(
    p: number,
    overrides?: { userId?: string; entityType?: string; dateFrom?: string; dateTo?: string }
  ) {
    if (!tenant?.slug) return
    setLoading(true)
    setError(null)
    try {
      const headers = await getHeaders(tenant.slug)
      if (!headers) return

      const userId      = overrides && 'userId'      in overrides ? overrides.userId      : filterUserId
      const entityType  = overrides && 'entityType'  in overrides ? overrides.entityType  : filterEntityType
      const dateFrom    = overrides && 'dateFrom'    in overrides ? overrides.dateFrom    : filterDateFrom
      const dateTo      = overrides && 'dateTo'      in overrides ? overrides.dateTo      : filterDateTo

      const params = new URLSearchParams({ page: String(p), limit: String(limit) })
      if (userId?.trim())   params.set('userId',     userId.trim())
      if (entityType)       params.set('entityType', entityType)
      if (dateFrom)         params.set('dateFrom',   dateFrom)
      if (dateTo)           params.set('dateTo',     dateTo)

      const res = await fetch(
        `${import.meta.env.VITE_API_URL}/api/audit-log?${params}`,
        { headers }
      )
      if (!res.ok) throw new Error(`HTTP ${res.status}`)
      const data: AuditLogPage = await res.json()
      setEntries(data.items)
      setTotal(data.total)
      setPage(data.page)
    } catch {
      setError('Failed to load audit log.')
    } finally {
      setLoading(false)
    }
  }

  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { load(1) }, [tenant?.slug])

  function applyFilters() {
    load(1)
  }

  function clearFilters() {
    setFilterUserId('')
    setFilterEntityType('')
    setFilterDateFrom('')
    setFilterDateTo('')
    load(1, { userId: '', entityType: '', dateFrom: '', dateTo: '' })
  }

  const totalPages = Math.max(1, Math.ceil(total / limit))

  return (
    <AppShell title="Audit Log">
      <div className="max-w-7xl mx-auto px-4 py-6">
        <h1 className="text-2xl font-semibold text-gray-900 mb-6">Audit Log</h1>

        {/* Filter bar */}
        <div className="bg-white border border-gray-200 rounded-lg p-4 mb-4 flex flex-wrap gap-3 items-end">
          <div className="flex flex-col gap-1">
            <label className="text-xs text-gray-500">User ID</label>
            <input
              type="text"
              value={filterUserId}
              onChange={e => setFilterUserId(e.target.value)}
              placeholder="UUID"
              className="border border-gray-300 rounded px-2 py-1 text-sm w-52"
            />
          </div>

          <div className="flex flex-col gap-1">
            <label className="text-xs text-gray-500">Action type</label>
            <select
              value={filterEntityType}
              onChange={e => setFilterEntityType(e.target.value)}
              className="border border-gray-300 rounded px-2 py-1 text-sm"
            >
              <option value="">All</option>
              {ACTION_TYPES.map(a => (
                <option key={a} value={a.split('.')[0]}>{a}</option>
              ))}
            </select>
          </div>

          <div className="flex flex-col gap-1">
            <label className="text-xs text-gray-500">From</label>
            <input
              type="date"
              value={filterDateFrom}
              onChange={e => setFilterDateFrom(e.target.value)}
              className="border border-gray-300 rounded px-2 py-1 text-sm"
            />
          </div>

          <div className="flex flex-col gap-1">
            <label className="text-xs text-gray-500">To</label>
            <input
              type="date"
              value={filterDateTo}
              onChange={e => setFilterDateTo(e.target.value)}
              className="border border-gray-300 rounded px-2 py-1 text-sm"
            />
          </div>

          <button
            onClick={applyFilters}
            className="px-4 py-1.5 bg-blue-600 text-white text-sm rounded hover:bg-blue-700"
          >
            Apply
          </button>
          <button
            onClick={clearFilters}
            className="px-4 py-1.5 border border-gray-300 text-sm rounded hover:bg-gray-50"
          >
            Clear
          </button>
        </div>

        {error && (
          <p className="text-red-600 text-sm mb-4">{error}</p>
        )}

        {/* Table */}
        <div className="bg-white border border-gray-200 rounded-lg overflow-hidden">
          <table className="min-w-full text-sm">
            <thead className="bg-gray-50 text-xs text-gray-500 uppercase tracking-wide">
              <tr>
                <th className="px-4 py-3 text-left">Timestamp</th>
                <th className="px-4 py-3 text-left">User</th>
                <th className="px-4 py-3 text-left">Action</th>
                <th className="px-4 py-3 text-left">Entity</th>
                <th className="px-4 py-3 text-left">Details</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-100">
              {loading && (
                <tr>
                  <td colSpan={5} className="px-4 py-6 text-center text-gray-400">Loading…</td>
                </tr>
              )}
              {!loading && entries.length === 0 && (
                <tr>
                  <td colSpan={5} className="px-4 py-6 text-center text-gray-400">No entries found.</td>
                </tr>
              )}
              {!loading && entries.map(entry => (
                <React.Fragment key={entry.id}>
                  <tr
                    data-testid="data-row"
                    className="hover:bg-gray-50 cursor-pointer"
                    onClick={() => setExpandedId(expandedId === entry.id ? null : entry.id)}
                  >
                    <td className="px-4 py-3 whitespace-nowrap text-gray-600">
                      {formatTimestamp(entry.createdAt)}
                    </td>
                    <td className="px-4 py-3 text-gray-500 font-mono text-xs">
                      {entry.userId ? entry.userId.slice(0, 8) + '…' : '—'}
                    </td>
                    <td className="px-4 py-3">
                      <span className="inline-block px-2 py-0.5 rounded-full text-xs font-medium bg-blue-50 text-blue-700">
                        {entry.action}
                      </span>
                    </td>
                    <td className="px-4 py-3 text-gray-600">
                      <span className="font-medium">{entry.entityType}</span>
                      <span className="ml-1 text-gray-400 font-mono text-xs">
                        {entry.entityId.slice(0, 8)}…
                      </span>
                    </td>
                    <td className="px-4 py-3 text-gray-400 text-xs">
                      {(entry.beforeSnapshot || entry.afterSnapshot)
                        ? <span className="underline">View diff</span>
                        : '—'}
                    </td>
                  </tr>
                  {expandedId === entry.id && (
                    <tr className="bg-gray-50">
                      <td colSpan={5} className="px-6 py-4">
                        <JsonDiff before={entry.beforeSnapshot} after={entry.afterSnapshot} />
                        {entry.ipAddress && (
                          <p className="mt-2 text-xs text-gray-400">IP: {entry.ipAddress}</p>
                        )}
                      </td>
                    </tr>
                  )}
                </React.Fragment>
              ))}
            </tbody>
          </table>
        </div>

        {/* Pagination */}
        {totalPages > 1 && (
          <div className="flex items-center justify-between mt-4 text-sm text-gray-500">
            <span>{total} total entries</span>
            <div className="flex gap-2">
              <button
                disabled={page <= 1}
                onClick={() => load(page - 1)}
                className="px-3 py-1 border rounded disabled:opacity-40 hover:bg-gray-50"
              >
                Previous
              </button>
              <span className="px-2 py-1">Page {page} of {totalPages}</span>
              <button
                disabled={page >= totalPages}
                onClick={() => load(page + 1)}
                className="px-3 py-1 border rounded disabled:opacity-40 hover:bg-gray-50"
              >
                Next
              </button>
            </div>
          </div>
        )}
      </div>
    </AppShell>
  )
}
