import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { useToast } from '../../contexts/ToastContext'

interface ReminderRule {
  id: string
  daysOffset: number
  isEnabled: boolean
  createdAt: string
}

const REMINDER_RULES_QUERY_KEY = ['reminder-rules'] as const

function describeOffset(daysOffset: number): string {
  if (daysOffset === 0) return 'On the due date'
  if (daysOffset < 0) return `${Math.abs(daysOffset)} day${Math.abs(daysOffset) === 1 ? '' : 's'} before due`
  return `${daysOffset} day${daysOffset === 1 ? '' : 's'} after due`
}

export function RemindersSettingsPage() {
  const toast = useToast()
  const queryClient = useQueryClient()
  const [newOffset, setNewOffset] = useState('')
  const [adding, setAdding] = useState(false)

  const { data: rules, isLoading } = useQuery({
    queryKey: REMINDER_RULES_QUERY_KEY,
    queryFn: async () => {
      const res = await apiClient.get<ReminderRule[]>('/api/settings/reminder-rules')
      return res.data
    },
  })

  const refresh = () => queryClient.invalidateQueries({ queryKey: REMINDER_RULES_QUERY_KEY })

  const toggleEnabled = async (rule: ReminderRule) => {
    try {
      await apiClient.patch(`/api/settings/reminder-rules/${rule.id}`, { isEnabled: !rule.isEnabled })
      await refresh()
    } catch {
      toast.error('Failed to update reminder rule.')
    }
  }

  const removeRule = async (rule: ReminderRule) => {
    try {
      await apiClient.delete(`/api/settings/reminder-rules/${rule.id}`)
      await refresh()
      toast.success('Reminder rule removed.')
    } catch {
      toast.error('Failed to remove reminder rule.')
    }
  }

  const addRule = async () => {
    const daysOffset = Number(newOffset)
    if (!Number.isInteger(daysOffset)) {
      toast.error('Enter a whole number of days.')
      return
    }

    setAdding(true)
    try {
      await apiClient.post('/api/settings/reminder-rules', { daysOffset, isEnabled: true })
      setNewOffset('')
      await refresh()
      toast.success('Reminder rule added.')
    } catch {
      toast.error('Failed to add reminder rule.')
    } finally {
      setAdding(false)
    }
  }

  return (
    <AppShell title="Settings" subtitle="Payment reminders">
      <div className="page-header">
        <div>
          <div className="page-title">Payment Reminders</div>
          <div className="page-subtitle">
            Automatically email clients when invoices are approaching or past their due date.
          </div>
        </div>
      </div>

      <div className="card" style={{ maxWidth: 600, padding: 0, overflow: 'hidden' }}>
        <div style={{ padding: '16px 20px', borderBottom: '0.5px solid var(--border)' }}>
          <div style={{ fontWeight: 600, fontSize: 13 }}>Reminder rules</div>
        </div>

        <div className="table-scroll">
          <table className="data-table">
            <thead>
              <tr>
                <th>Timing</th>
                <th className="col-center">Enabled</th>
                <th className="col-right">Actions</th>
              </tr>
            </thead>
            <tbody>
              {isLoading && (
                <tr><td colSpan={3}>Loading…</td></tr>
              )}
              {!isLoading && rules?.length === 0 && (
                <tr><td colSpan={3}>No reminder rules configured.</td></tr>
              )}
              {rules?.map((rule) => (
                <tr key={rule.id}>
                  <td>{describeOffset(rule.daysOffset)}</td>
                  <td className="col-center">
                    <button
                      className={`btn btn-sm ${rule.isEnabled ? 'btn-primary' : 'btn-ghost'}`}
                      onClick={() => toggleEnabled(rule)}
                    >
                      {rule.isEnabled ? 'Enabled' : 'Disabled'}
                    </button>
                  </td>
                  <td className="col-right">
                    <button className="btn btn-ghost btn-sm" onClick={() => removeRule(rule)}>
                      Remove
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>

        <div style={{
          padding: '12px 20px',
          borderTop: '0.5px solid var(--border)',
          display: 'flex', gap: 8, alignItems: 'center',
        }}>
          <input
            className="form-input"
            style={{ maxWidth: 160 }}
            type="number"
            placeholder="Days offset (e.g. -3, 1, 7)"
            value={newOffset}
            onChange={(e) => setNewOffset(e.target.value)}
          />
          <button className="btn btn-primary btn-sm" disabled={adding || newOffset === ''} onClick={addRule}>
            {adding ? 'Adding…' : 'Add rule'}
          </button>
          <span style={{ color: 'var(--muted)', fontSize: 11 }}>
            Negative = days before due date, positive = days after.
          </span>
        </div>
      </div>
    </AppShell>
  )
}
