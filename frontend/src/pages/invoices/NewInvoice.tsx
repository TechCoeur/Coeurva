import { useEffect, useRef, useState } from 'react'
import { useFieldArray, useForm, Controller } from 'react-hook-form'
import { zodResolver } from '@hookform/resolvers/zod'
import { z } from 'zod'
import { useNavigate } from 'react-router-dom'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'
import { idempotencyHeaders, useIdempotencyKey } from '../../hooks/useIdempotencyKey'
import { ClientSelector, type SelectableClient } from '../../components/invoices/ClientSelector'
import { formatCurrency } from '../../utils/currency'
import { useCurrency } from '../../contexts/CurrencyContext'

const CURRENCIES = ['PHP', 'USD', 'SGD', 'AUD', 'EUR', 'GBP']

const lineSchema = z.object({
  description: z.string().min(1, 'Description is required'),
  quantity: z.number().positive('Must be greater than 0'),
  unitPrice: z.number().min(0, 'Must be 0 or more'),
})

const schema = z.object({
  clientId: z.string().min(1, 'Select a client'),
  currency: z.string().min(1),
  vatEnabled: z.boolean(),
  discountAmount: z.number().min(0),
  dueDate: z.string().optional(),
  notes: z.string().optional(),
  lines: z.array(lineSchema).min(1, 'At least one line item is required'),
})

type FormValues = z.infer<typeof schema>

interface InvoiceResponse {
  id: string
  invoiceNumber: string
  clientId: string
  clientName: string | null
  status: string
  currency: string
  subtotal: number
  taxRate: number
  taxAmount: number
  discountAmount: number
  amount: number
  issuedDate: string
  dueDate: string | null
  notes: string | null
  lines: { id: string; description: string; quantity: number; unitPrice: number; amount: number }[]
  createdAt: string
  updatedAt: string
}

function buildPayload(values: FormValues, fxRateOverride: number | null = null) {
  return {
    clientId: values.clientId,
    currency: values.currency,
    taxRate: values.vatEnabled ? 0.12 : 0,
    discountAmount: values.discountAmount,
    dueDate: values.dueDate || null,
    notes: values.notes || null,
    // Only sent while an override is active and the invoice is in a foreign currency
    ...(fxRateOverride !== null && values.currency !== 'PHP' ? { fxRateOverride } : {}),
    lines: values.lines.map(l => ({
      description: l.description,
      quantity: l.quantity,
      unitPrice: l.unitPrice,
    })),
  }
}

export function NewInvoice() {
  const idempotency = useIdempotencyKey()
  const navigate = useNavigate()

  const { register, control, handleSubmit, watch, setValue, getValues, formState: { errors, isSubmitting } } =
    useForm<FormValues>({
      resolver: zodResolver(schema),
      defaultValues: {
        clientId: '',
        currency: 'PHP',
        vatEnabled: true,
        discountAmount: 0,
        dueDate: '',
        notes: '',
        lines: [{ description: '', quantity: 1, unitPrice: 0 }],
      },
    })

  const { rates } = useCurrency()
  const { fields, append, remove } = useFieldArray({ control, name: 'lines' })

  const lines = watch('lines')
  const discountAmount = watch('discountAmount') || 0
  const vatEnabled = watch('vatEnabled')
  const currency = watch('currency')

  const subtotal = lines.reduce((s, l) => s + (Number(l.quantity) || 0) * (Number(l.unitPrice) || 0), 0)
  const taxAmount = Math.max(subtotal - discountAmount, 0) * (vatEnabled ? 0.12 : 0)
  const total = subtotal - discountAmount + taxAmount

  const formatMoney = (n: number) =>
    formatCurrency(Math.round(n * 100), currency || 'PHP')

  // ---- Manual rate override (invoice-scoped; never persisted globally) ----
  const [overrideActive, setOverrideActive] = useState(false)
  const [overrideInput, setOverrideInput] = useState('')

  const liveRate = currency && currency !== 'PHP' ? rates[currency] : undefined
  const parsedOverride = Number(overrideInput)
  const overrideValid = overrideActive && Number.isFinite(parsedOverride) && parsedOverride >= 0.01
  const overrideRate = overrideValid ? parsedOverride : null
  const fxRate = overrideRate ?? liveRate
  const phpEquivalent = fxRate ? total * fxRate : null

  function enableOverride() {
    setOverrideInput(liveRate ? liveRate.toFixed(2) : '')
    setOverrideActive(true)
  }

  function resetToLiveRate() {
    setOverrideInput('')
    setOverrideActive(false)
  }

  // Switching currency invalidates any override entered for the previous one
  useEffect(() => {
    setOverrideActive(false)
    setOverrideInput('')
  }, [currency])

  // ---- Client selector ----
  const [selectedClient, setSelectedClient] = useState<SelectableClient | null>(null)

  function selectClient(client: SelectableClient) {
    setValue('clientId', client.id, { shouldValidate: true, shouldDirty: true })
    setSelectedClient(client)
  }

  // ---- Create + autosave ----
  const [invoiceId, setInvoiceId] = useState<string | null>(null)
  const [saveState, setSaveState] = useState<'idle' | 'saving' | 'saved' | 'error'>('idle')
  const [errorMessage, setErrorMessage] = useState<string | null>(null)
  const autosaveTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null)
  const invoiceIdRef = useRef<string | null>(null)
  const autosaveEnabledRef = useRef(true)
  const overrideRateRef = useRef<number | null>(null)
  overrideRateRef.current = overrideRate

  useEffect(() => {
    invoiceIdRef.current = invoiceId
  }, [invoiceId])

  // Watch all fields to trigger debounced autosave once an invoice exists
  const watchedValues = watch()

  useEffect(() => {
    if (!invoiceIdRef.current || !autosaveEnabledRef.current) return

    if (autosaveTimerRef.current) clearTimeout(autosaveTimerRef.current)
    autosaveTimerRef.current = setTimeout(async () => {
      const currentId = invoiceIdRef.current
      if (!currentId) return
      const values = getValues()
      const parsed = schema.safeParse(values)
      if (!parsed.success) return

      setSaveState('saving')
      try {
        await apiClient.patch(`/invoices/${currentId}`, buildPayload(parsed.data, overrideRateRef.current))
        setSaveState('saved')
      } catch (err: any) {
        const status = err?.response?.status
        if (status === 409 || status === 422) {
          autosaveEnabledRef.current = false
          setErrorMessage('This invoice is no longer a draft. Autosave has been stopped.')
        } else {
          setErrorMessage('Failed to save changes.')
        }
        setSaveState('error')
      }
    }, 30000)

    return () => {
      if (autosaveTimerRef.current) clearTimeout(autosaveTimerRef.current)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [JSON.stringify(watchedValues), overrideRate])

  const onSubmit = async (values: FormValues) => {
    setErrorMessage(null)
    if (overrideActive && overrideRate === null) {
      setErrorMessage('Enter a custom rate of at least 0.01, or reset to the live rate.')
      return
    }
    try {
      const payload = buildPayload(values, overrideRate)
      const res = await apiClient.post<InvoiceResponse>('/invoices', payload, idempotencyHeaders(idempotency.keyFor(payload)))
      idempotency.reset()
      setInvoiceId(res.data.id)
      autosaveEnabledRef.current = true
      setSaveState('saved')
    } catch {
      setErrorMessage('Failed to create invoice.')
      setSaveState('error')
    }
  }

  return (
    <AppShell title="Invoices" subtitle="New invoice">
      <div className="page-header">
        <div>
          <div className="page-title">New Invoice</div>
          <div className="page-subtitle">
            {invoiceId ? 'Editing draft — changes autosave' : 'Draft a new invoice'}
          </div>
        </div>
        <div style={{ display: 'flex', alignItems: 'center', gap: 12 }}>
          {invoiceId && (
            <span style={{ fontSize: 12, color: 'var(--muted)' }}>
              {saveState === 'saving' && 'Saving…'}
              {saveState === 'saved' && 'Saved'}
              {saveState === 'error' && 'Save failed'}
            </span>
          )}
          <button type="button" className="btn btn-secondary btn-sm" onClick={() => navigate('/invoices')}>
            {invoiceId ? 'Done' : 'Cancel'}
          </button>
        </div>
      </div>

      {errorMessage && (
        <div className="card" style={{ marginBottom: 16, borderColor: 'var(--danger)', color: 'var(--danger)' }}>
          {errorMessage}
        </div>
      )}

      <form onSubmit={handleSubmit(onSubmit)}>
        <div className="card" style={{ marginBottom: 16 }}>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 140px 160px', gap: 16 }}>
            <div className="field" style={{ position: 'relative' }}>
              <label className="field-label">Client</label>
              <ClientSelector value={selectedClient} onClientSelect={selectClient} />
              <input type="hidden" {...register('clientId')} />
              {errors.clientId && <div className="field-error">{errors.clientId.message}</div>}
            </div>

            <div className="field">
              <label className="field-label">Currency</label>
              <select className="form-input" {...register('currency')}>
                {CURRENCIES.map(c => (
                  <option key={c} value={c}>{c}</option>
                ))}
              </select>
            </div>

            <div className="field">
              <label className="field-label">Due date</label>
              <input type="date" className="form-input" {...register('dueDate')} />
            </div>
          </div>
        </div>

        <div className="card" style={{ padding: 0, overflow: 'hidden', marginBottom: 16 }}>
          <div className="table-scroll">
            <table className="data-table">
              <thead>
                <tr>
                  <th style={{ width: '45%' }}>Description</th>
                  <th className="col-right" style={{ width: 110 }}>Qty</th>
                  <th className="col-right" style={{ width: 140 }}>Unit Price</th>
                  <th className="col-right" style={{ width: 140 }}>Amount</th>
                  <th style={{ width: 40 }}></th>
                </tr>
              </thead>
              <tbody>
                {fields.map((field, i) => {
                  const qty = Number(lines[i]?.quantity) || 0
                  const unitPrice = Number(lines[i]?.unitPrice) || 0
                  const amount = qty * unitPrice
                  return (
                    <tr key={field.id}>
                      <td>
                        <input
                          type="text"
                          className={`form-input${errors.lines?.[i]?.description ? ' input-error' : ''}`}
                          placeholder="Item description"
                          {...register(`lines.${i}.description`)}
                        />
                        {errors.lines?.[i]?.description && (
                          <div className="field-error">{errors.lines[i]?.description?.message}</div>
                        )}
                      </td>
                      <td>
                        <input
                          type="number"
                          step="1"
                          min="0"
                          className={`form-input text-right${errors.lines?.[i]?.quantity ? ' input-error' : ''}`}
                          {...register(`lines.${i}.quantity`, { valueAsNumber: true })}
                        />
                        {errors.lines?.[i]?.quantity && (
                          <div className="field-error">{errors.lines[i]?.quantity?.message}</div>
                        )}
                      </td>
                      <td>
                        <input
                          type="number"
                          step="0.01"
                          min="0"
                          className={`form-input text-right${errors.lines?.[i]?.unitPrice ? ' input-error' : ''}`}
                          {...register(`lines.${i}.unitPrice`, { valueAsNumber: true })}
                        />
                        {errors.lines?.[i]?.unitPrice && (
                          <div className="field-error">{errors.lines[i]?.unitPrice?.message}</div>
                        )}
                      </td>
                      <td className="mono text-right">{formatMoney(amount)}</td>
                      <td>
                        <button
                          type="button"
                          disabled={fields.length <= 1}
                          onClick={() => remove(i)}
                          style={{
                            background: 'none',
                            border: 'none',
                            cursor: fields.length <= 1 ? 'not-allowed' : 'pointer',
                            color: 'var(--muted)',
                            padding: 4,
                            opacity: fields.length <= 1 ? 0.4 : 1,
                          }}
                          title="Remove line"
                        >
                          <svg width="14" height="14" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg>
                        </button>
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>

          <div style={{ padding: '10px 16px' }}>
            <button
              type="button"
              className="btn btn-secondary btn-sm"
              onClick={() => append({ description: '', quantity: 1, unitPrice: 0 })}
            >
              <svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>
              Add line
            </button>
          </div>
        </div>

        <div className="card" style={{ marginBottom: 16 }}>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 200px 200px', gap: 16, alignItems: 'end' }}>
            <div className="field">
              <label className="field-label">Notes</label>
              <input type="text" className="form-input" placeholder="Optional notes…" {...register('notes')} />
            </div>

            <div className="field">
              <label className="field-label">VAT</label>
              <Controller
                control={control}
                name="vatEnabled"
                render={({ field: f }) => (
                  <div style={{ display: 'flex', border: '1px solid var(--border, #ddd)', borderRadius: 6, overflow: 'hidden' }}>
                    <button
                      type="button"
                      onClick={() => f.onChange(false)}
                      className={`btn btn-sm${!f.value ? ' btn-primary' : ' btn-secondary'}`}
                      style={{ flex: 1, borderRadius: 0 }}
                    >
                      0%
                    </button>
                    <button
                      type="button"
                      onClick={() => f.onChange(true)}
                      className={`btn btn-sm${f.value ? ' btn-primary' : ' btn-secondary'}`}
                      style={{ flex: 1, borderRadius: 0 }}
                    >
                      12%
                    </button>
                  </div>
                )}
              />
            </div>

            <div className="field">
              <label className="field-label">Discount</label>
              <input
                type="number"
                step="0.01"
                min="0"
                className={`form-input text-right${errors.discountAmount ? ' input-error' : ''}`}
                {...register('discountAmount', { valueAsNumber: true })}
              />
            </div>
          </div>
        </div>

        {/* Totals bar */}
        <div className="card" style={{ marginBottom: 24 }}>
          <div style={{ display: 'flex', gap: 32, alignItems: 'center', justifyContent: 'flex-end' }}>
            <div style={{ textAlign: 'right' }}>
              <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Subtotal</div>
              <div className="mono" style={{ fontSize: 15 }}>{formatMoney(subtotal)}</div>
            </div>
            <div style={{ textAlign: 'right' }}>
              <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Discount</div>
              <div className="mono" style={{ fontSize: 15 }}>{formatMoney(discountAmount)}</div>
            </div>
            <div style={{ textAlign: 'right' }}>
              <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Tax {vatEnabled ? '(12%)' : '(0%)'}</div>
              <div className="mono" style={{ fontSize: 15 }}>{formatMoney(taxAmount)}</div>
            </div>
            <div style={{ textAlign: 'right' }}>
              <div style={{ fontSize: 11, color: 'var(--muted)', marginBottom: 2 }}>Total</div>
              <div className="mono" style={{ fontSize: 17, fontWeight: 600 }}>{formatMoney(total)}</div>
            </div>
          </div>

          {currency !== 'PHP' && liveRate && (
            <div style={{ marginTop: 12, paddingTop: 12, borderTop: '1px solid var(--border, #ddd)', display: 'flex', justifyContent: 'flex-end', alignItems: 'center', gap: 8, flexWrap: 'wrap' }}>
              {overrideActive ? (
                <>
                  <span className="badge" style={{ fontSize: 11, fontWeight: 600 }}>Custom Rate</span>
                  <span style={{ fontSize: 12, color: 'var(--muted)' }}>1 {currency} = ₱</span>
                  <input
                    type="number"
                    step="0.01"
                    min="0.01"
                    aria-label="Custom exchange rate"
                    className="form-input text-right"
                    style={{ width: 110 }}
                    value={overrideInput}
                    onChange={e => setOverrideInput(e.target.value)}
                  />
                  <span style={{ fontSize: 12, color: 'var(--muted)' }}>
                    PHP equivalent: {formatCurrency(Math.round((phpEquivalent ?? 0) * 100), 'PHP')}
                  </span>
                  <button type="button" className="btn btn-secondary btn-sm" onClick={resetToLiveRate}>
                    Reset to live rate
                  </button>
                </>
              ) : (
                <>
                  <span style={{ fontSize: 12, color: 'var(--muted)' }}>
                    1 {currency} = ₱{liveRate.toFixed(2)} (live rate) — PHP equivalent: {formatCurrency(Math.round((phpEquivalent ?? 0) * 100), 'PHP')}
                  </span>
                  <button type="button" className="btn btn-secondary btn-sm" onClick={enableOverride}>
                    Override rate
                  </button>
                </>
              )}
            </div>
          )}
        </div>

        {errors.lines && !Array.isArray(errors.lines) && (
          <div className="field-error" style={{ marginBottom: 16 }}>{errors.lines.message as string}</div>
        )}

        <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
          <button type="button" className="btn btn-secondary" onClick={() => navigate('/invoices')}>
            {invoiceId ? 'Done' : 'Cancel'}
          </button>
          <button type="submit" className="btn btn-primary" disabled={isSubmitting || !!invoiceId}>
            {isSubmitting ? 'Saving…' : invoiceId ? 'Draft Saved' : 'Save Draft'}
          </button>
        </div>
      </form>
    </AppShell>
  )
}
