import { useForm } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { apiClient } from '../../services/apiClient'
import { idempotencyHeaders, useIdempotencyKey } from '../../hooks/useIdempotencyKey'

interface Props {
  invoiceId: string
  invoiceNumber: string
  currency: string
  outstandingBalance: number
  onClose: () => void
  /** Called after a payment is saved (before the panel closes) so the host page can refetch its own data. */
  onRecorded?: () => void
}

const METHODS = [
  { value: 'cash', label: 'Cash' },
  { value: 'cheque', label: 'Cheque' },
  { value: 'bank_transfer', label: 'Bank Transfer' },
] as const

function buildSchema(outstanding: number) {
  return z
    .object({
      amount: z.coerce
        .number({ invalid_type_error: 'Enter an amount' })
        .gt(0, 'Amount must be greater than zero')
        .max(outstanding, `Amount cannot exceed the outstanding balance of ${outstanding.toFixed(2)}`),
      paymentDate: z.string().min(1, 'Payment date is required'),
      method: z.enum(['cash', 'cheque', 'bank_transfer']),
      referenceNumber: z.string().optional(),
      notes: z.string().optional(),
    })
    .refine(v => v.method !== 'cheque' || !!v.referenceNumber?.trim(), {
      path: ['referenceNumber'],
      message: 'Reference number is required for cheque payments',
    })
}

type FormValues = z.infer<ReturnType<typeof buildSchema>>

export function RecordPaymentSlideOver({ invoiceId, invoiceNumber, currency, outstandingBalance, onClose, onRecorded }: Props) {
  const queryClient = useQueryClient()
  const today = new Date().toISOString().slice(0, 10)

  const { register, handleSubmit, watch, formState: { errors } } = useForm<FormValues>({
    resolver: zodResolver(buildSchema(outstandingBalance)),
    defaultValues: {
      amount: outstandingBalance,
      paymentDate: today,
      method: 'cash',
      referenceNumber: '',
      notes: '',
    },
  })
  const method = watch('method')
  const idempotency = useIdempotencyKey()

  const mutation = useMutation({
    mutationFn: (v: FormValues) => {
      const payload = {
        amount: v.amount,
        method: v.method,
        paymentDate: new Date(v.paymentDate).toISOString(),
        referenceNumber: v.referenceNumber?.trim() || null,
        notes: v.notes?.trim() || null,
      }
      return apiClient.post(`/invoices/${invoiceId}/payments`, payload, idempotencyHeaders(idempotency.keyFor(payload)))
    },
    onSuccess: async () => {
      idempotency.reset()
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ['invoice', invoiceId] }),
        queryClient.invalidateQueries({ queryKey: ['invoice-payments', invoiceId] }),
        queryClient.invalidateQueries({ queryKey: ['invoices'] }),
      ])
      onRecorded?.()
      onClose()
    },
  })

  const serverError = (mutation.error as { response?: { data?: { error?: string } } } | null)?.response?.data?.error
    ?? (mutation.isError ? 'Failed to record payment. Please try again.' : null)

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-label={`Record payment for ${invoiceNumber}`}
      style={{ position: 'fixed', inset: 0, background: 'rgba(0,0,0,0.35)', display: 'flex', justifyContent: 'flex-end', zIndex: 50 }}
      onClick={onClose}
    >
      <form
        className="card"
        style={{ width: 400, maxWidth: '100%', height: '100%', borderRadius: 0, overflowY: 'auto' }}
        onClick={e => e.stopPropagation()}
        onSubmit={handleSubmit(v => mutation.mutate(v))}
      >
        <div className="page-title">Record payment</div>
        <div className="page-subtitle">{invoiceNumber} · {currency} {outstandingBalance.toFixed(2)} outstanding</div>

        <div style={{ display: 'grid', gap: 14, marginTop: 20 }}>
          <div>
            <label>
              <div className="form-label">Amount ({currency})</div>
              <input className="input" type="number" step="0.01" {...register('amount')} />
            </label>
            {errors.amount && <div role="alert" className="form-error">{errors.amount.message}</div>}
          </div>

          <div>
            <label>
              <div className="form-label">Payment date</div>
              <input className="input" type="date" {...register('paymentDate')} />
            </label>
            {errors.paymentDate && <div role="alert" className="form-error">{errors.paymentDate.message}</div>}
          </div>

          <label>
            <div className="form-label">Method</div>
            <select className="input" {...register('method')}>
              {METHODS.map(m => <option key={m.value} value={m.value}>{m.label}</option>)}
            </select>
          </label>

          {method === 'cheque' && (
            <div>
              <label>
                <div className="form-label">Cheque reference number</div>
                <input className="input" placeholder="CHK-20260601" {...register('referenceNumber')} />
              </label>
              {errors.referenceNumber && <div role="alert" className="form-error">{errors.referenceNumber.message}</div>}
            </div>
          )}
          {method === 'bank_transfer' && (
            <label>
              <div className="form-label">Reference number (optional)</div>
              <input className="input" {...register('referenceNumber')} />
            </label>
          )}

          <label>
            <div className="form-label">Notes (optional)</div>
            <textarea className="input" rows={2} {...register('notes')} />
          </label>
        </div>

        {serverError && <div role="alert" className="form-error" style={{ marginTop: 12 }}>{serverError}</div>}

        <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', marginTop: 24 }}>
          <button type="button" className="btn btn-secondary btn-sm" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn btn-primary btn-sm" disabled={mutation.isPending}>
            {mutation.isPending ? 'Saving…' : 'Record payment'}
          </button>
        </div>
      </form>
    </div>
  )
}
