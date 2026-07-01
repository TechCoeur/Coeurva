import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'

interface RecurringScheduleItem {
  id: string
  templateInvoiceId: string
  clientName: string | null
  frequency: string
  nextRunDate: string
  status: string
  createdAt: string
}

const STATUS_TAG: Record<string, string> = {
  active: 'tag-paid',
  paused: 'tag-viewed',
  cancelled: 'tag-overdue',
}

function StatusBadge({ status }: { status: string }) {
  return (
    <span className={`tag ${STATUS_TAG[status] ?? 'tag-draft'}`}>
      {status.charAt(0).toUpperCase() + status.slice(1)}
    </span>
  )
}

const RECURRING_QUERY_KEY = ['recurring-schedules'] as const

export function RecurringSchedules() {
  const queryClient = useQueryClient()

  const { data: schedules, isLoading } = useQuery({
    queryKey: RECURRING_QUERY_KEY,
    queryFn: async () => {
      const res = await apiClient.get<RecurringScheduleItem[]>('/api/recurring')
      return res.data
    },
  })

  const updateStatus = async (id: string, status: string) => {
    await apiClient.patch(`/api/recurring/${id}`, { status })
    await queryClient.invalidateQueries({ queryKey: RECURRING_QUERY_KEY })
  }

  return (
    <AppShell title="Recurring invoices" subtitle="Schedules that auto-generate invoices">
      <div className="page-header">
        <div>
          <div className="page-title">Recurring invoices</div>
          <div className="page-subtitle">{schedules?.length ?? 0} total</div>
        </div>
      </div>

      <div className="card" style={{ padding: 0, overflow: 'hidden' }}>
        <div className="table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                <th>Client</th>
                <th>Frequency</th>
                <th>Next invoice date</th>
                <th className="col-center">Status</th>
                <th className="col-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {isLoading && (
                <tr><td colSpan={5}>Loading…</td></tr>
              )}
              {!isLoading && schedules?.length === 0 && (
                <tr><td colSpan={5}>No recurring invoices set up yet.</td></tr>
              )}
              {schedules?.map((schedule) => (
                <tr key={schedule.id}>
                  <td>{schedule.clientName ?? '—'}</td>
                  <td style={{ textTransform: 'capitalize' }}>{schedule.frequency}</td>
                  <td>{new Date(schedule.nextRunDate).toLocaleDateString()}</td>
                  <td className="col-center"><StatusBadge status={schedule.status} /></td>
                  <td className="col-right">
                    <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end' }}>
                      {schedule.status === 'active' && (
                        <button className="btn btn-ghost btn-sm" onClick={() => updateStatus(schedule.id, 'paused')}>
                          Pause
                        </button>
                      )}
                      {schedule.status === 'paused' && (
                        <button className="btn btn-ghost btn-sm" onClick={() => updateStatus(schedule.id, 'active')}>
                          Resume
                        </button>
                      )}
                      {schedule.status !== 'cancelled' && (
                        <button className="btn btn-ghost btn-sm" onClick={() => updateStatus(schedule.id, 'cancelled')}>
                          Cancel
                        </button>
                      )}
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </div>
    </AppShell>
  )
}
