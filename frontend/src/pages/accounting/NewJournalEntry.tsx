import { useFieldArray, useForm, Controller } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useNavigate } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { AccountSelector } from '../../components/accounting/AccountSelector'
import { apiClient } from '../../services/apiClient'
import { idempotencyHeaders, useIdempotencyKey } from '../../hooks/useIdempotencyKey'

const lineSchema = z.object({
  accountId:    z.string().uuid('Select an account'),
  debitAmount:  z.string(),
  creditAmount: z.string(),
  description:  z.string().optional(),
}).refine(
  d => {
    const debit  = parseCentavos(d.debitAmount)
    const credit = parseCentavos(d.creditAmount)
    return (debit > 0) !== (credit > 0) || (debit === 0 && credit === 0)
  },
  { message: 'Enter either a debit or a credit, not both', path: ['debitAmount'] }
)

const schema = z.object({
  entryDate:   z.string().min(1, 'Date is required'),
  description: z.string().optional(),
  lines: z.array(lineSchema).min(2, 'At least two lines required'),
})

type FormValues = z.infer<typeof schema>

function parseCentavos(v: string): number {
  const n = parseFloat(v.replace(/,/g, ''))
  return isNaN(n) ? 0 : Math.round(n * 100)
}

export function NewJournalEntry() {
  const idempotency = useIdempotencyKey()
  const navigate = useNavigate()

  const { register, control, handleSubmit, watch, setValue, formState: { errors, isSubmitting } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      entryDate: new Date().toISOString().slice(0, 10),
      description: '',
      lines: [
        { accountId: '', debitAmount: '', creditAmount: '', description: '' },
        { accountId: '', debitAmount: '', creditAmount: '', description: '' },
      ],
    },
  })

  const { fields, append, remove } = useFieldArray({ control, name: 'lines' })

  const lines = watch('lines')
  const totalDebit  = lines.reduce((s, l) => s + parseCentavos(l.debitAmount),  0)
  const totalCredit = lines.reduce((s, l) => s + parseCentavos(l.creditAmount), 0)
  const difference  = totalDebit - totalCredit
  const balanced    = difference === 0 && totalDebit > 0

  const onSubmit = async (values: FormValues) => {
    const payload = {
      entryDate:   values.entryDate,
      description: values.description || null,
      referenceNumber: null,
      lines: values.lines.map(l => ({
        accountId:    l.accountId,
        debitAmount:  parseCentavos(l.debitAmount),
        creditAmount: parseCentavos(l.creditAmount),
        description:  l.description || null,
      })),
    }

    const res = await apiClient.post<{ id: string; entryNumber: string }>('/journal-entries', payload, idempotencyHeaders(idempotency.keyFor(payload)))
    idempotency.reset()
    navigate(`/accounting/${res.data.id}`)
  }

  return (
    <AppShell title="Accounting" subtitle="New journal entry">
      <div className="page-header">
        <div>
          <div className="page-title">New Journal Entry</div>
          <div className="page-subtitle">Manual double-entry posting</div>
        </div>
        <button type="button" className="btn btn-secondary btn-sm" onClick={() => navigate('/accounting')}>
          Cancel
        </button>
      </div>

      <form onSubmit={handleSubmit(onSubmit)}>
        <div className="card" style={{ marginBottom: 16 }}>
          <div style={{ display: 'grid', gridTemplateColumns: '200px 1fr', gap: 16 }}>
            <div className="field">
              <label className="field-label">Date</label>
              <input type="date" className={`form-input${errors.entryDate ? ' input-error' : ''}`} {...register('entryDate')} />
              {errors.entryDate && <div className="field-error">{errors.entryDate.message}</div>}
            </div>
            <div className="field">
              <label className="field-label">Description</label>
              <input type="text" className="form-input" placeholder="Optional memo…" {...register('description')} />
            </div>
          </div>
        </div>

        <div className="card" style={{ padding: 0, overflow: 'hidden', marginBottom: 16 }}>
          <div className="table-scroll">
            <table className="data-table">
              <thead>
                <tr>
                  <th style={{ width: '35%' }}>Account</th>
                  <th>Line description</th>
                  <th className="col-right" style={{ width: 130 }}>Debit (₱)</th>
                  <th className="col-right" style={{ width: 130 }}>Credit (₱)</th>
                  <th style={{ width: 40 }}></th>
                </tr>
              </thead>
              <tbody>
                {fields.map((field, i) => (
                  <tr key={field.id}>
                    <td>
                      <Controller
                        control={control}
                        name={`lines.${i}.accountId`}
                        render={({ field: f, fieldState }) => (
                          <AccountSelector
                            value={f.value}
                            onChange={f.onChange}
                            error={fieldState.error?.message}
                          />
                        )}
                      />
                    </td>
                    <td>
                      <input
                        type="text"
                        className="form-input"
                        placeholder="Optional…"
                        {...register(`lines.${i}.description`)}
                      />
                    </td>
                    <td>
                      <input
                        type="number"
                        step="0.01"
                        min="0"
                        className={`form-input text-right${errors.lines?.[i]?.debitAmount ? ' input-error' : ''}`}
                        placeholder="0.00"
                        {...register(`lines.${i}.debitAmount`, {
                          onChange: () => setValue(`lines.${i}.creditAmount`, ''),
                        })}
                      />
                    </td>
                    <td>
                      <input
                        type="number"
                        step="0.01"
                        min="0"
                        className="form-input text-right"
                        placeholder="0.00"
                        {...register(`lines.${i}.creditAmount`, {
                          onChange: () => setValue(`lines.${i}.debitAmount`, ''),
                        })}
                      />
                    </td>
                    <td>
                      {fields.length > 2 && (
                        <button
                          type="button"
                          onClick={() => remove(i)}
                          style={{ background: 'none', border: 'none', cursor: 'pointer', color: 'var(--muted)', padding: 4 }}
                          title="Remove line"
                        >
                          <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg>
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          <div style={{ padding: '10px 16px' }}>
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => append({ accountId: '', debitAmount: '', creditAmount: '', description: '' })}
            >
              <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
              Add line
            </button>
          </div>
        </div>

        {/* Totals bar */}
        <div className="card" style={{ marginBottom: 24 }}>
          <div style={{ display: 'flex', gap: 32, alignItems: 'center', justifyContent: 'flex-end' }}>
            <div style={{ textAlign: 'right' }}>
              <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Total Debits</div>
              <div className="mono" style={{ fontSize: 15 }}>₱{(totalDebit / 100).toLocaleString('en-PH', { minimumFractionDigits: 2 })}</div>
            </div>
            <div style={{ textAlign: 'right' }}>
              <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Total Credits</div>
              <div className="mono" style={{ fontSize: 15 }}>₱{(totalCredit / 100).toLocaleString('en-PH', { minimumFractionDigits: 2 })}</div>
            </div>
            <div style={{ textAlign: 'right' }}>
              <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Difference</div>
              <div className="mono" style={{ fontSize: 15, color: difference !== 0 ? 'var(--danger)' : 'var(--success)' }}>
                {difference !== 0 ? `₱${(Math.abs(difference) / 100).toLocaleString('en-PH', { minimumFractionDigits: 2 })}` : '—'}
              </div>
            </div>
          </div>
        </div>

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
          <button type="button" className="btn btn-secondary" onClick={() => navigate('/accounting')}>Cancel</button>
          <button
            type="submit"
            className="btn btn-primary"
            disabled={!balanced || isSubmitting}
          >
            {isSubmitting ? 'Posting…' : 'Post Entry'}
          </button>
        </div>
      </form>
    </AppShell>
  )
}
