import { useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { AppShell } from '../../components/layout/AppShell'
import { apiClient } from '../../services/apiClient'

// ─── Types ───────────────────────────────────────────────────────────────────

interface BankTransaction {
  id: string
  bankAccountName: string
  transactionDate: string
  description: string
  amount: number
  reference: string | null
  importedAt: string
}

interface JournalLine {
  journalEntryId: string
  entryNumber: string
  entryDate: string
  description: string
  debitAmount: number
  creditAmount: number
}

interface MatchCandidate {
  journalEntryId: string
  entryNumber: string
  entryDate: string
  description: string
  amount: number
  confidence: 'exact' | 'likely' | 'possible'
  reason: string
}

interface UnmatchedData {
  bankTransactions: BankTransaction[]
  journalLines: JournalLine[]
}

// ─── Column mapping form ──────────────────────────────────────────────────────

interface MappingForm {
  bankAccountName: string
  dateColumn: string
  descriptionColumn: string
  amountColumn: string
  referenceColumn: string
}

function fmt(centavos: number) {
  const sign = centavos < 0 ? '-' : ''
  return sign + '₱' + (Math.abs(centavos) / 100).toLocaleString('en-PH', { minimumFractionDigits: 2 })
}

const CONFIDENCE_STYLES: Record<string, string> = {
  exact:    'bg-green-100 text-green-800',
  likely:   'bg-yellow-100 text-yellow-800',
  possible: 'bg-gray-100 text-gray-600',
}

// ─── Main component ───────────────────────────────────────────────────────────

export function Reconciliation() {
  // CSV import state
  const [step, setStep] = useState<'upload' | 'map' | 'reconcile'>('upload')
  const [csvHeaders, setCsvHeaders] = useState<string[]>([])
  const [selectedFile, setSelectedFile] = useState<File | null>(null)
  const [importing, setImporting] = useState(false)
  const [importResult, setImportResult] = useState<{ imported: number; skipped: number } | null>(null)
  const fileRef = useRef<HTMLInputElement>(null)

  const { register, handleSubmit, formState: { errors } } = useForm<MappingForm>({
    defaultValues: { bankAccountName: '', dateColumn: '', descriptionColumn: '', amountColumn: '', referenceColumn: '' }
  })

  // Reconciliation state
  const [data, setData] = useState<UnmatchedData | null>(null)
  const [loadingData, setLoadingData] = useState(false)
  const [selectedBankTx, setSelectedBankTx] = useState<BankTransaction | null>(null)
  const [matches, setMatches] = useState<MatchCandidate[]>([])
  const [loadingMatches, setLoadingMatches] = useState(false)
  const [confirmingMatch, setConfirmingMatch] = useState<string | null>(null)

  // ── CSV header sniff ──────────────────────────────────────────────────────

  function handleFileChange(e: React.ChangeEvent<HTMLInputElement>) {
    const file = e.target.files?.[0]
    if (!file) return
    setSelectedFile(file)
    const reader = new FileReader()
    reader.onload = (ev) => {
      const text = ev.target?.result as string
      const firstLine = text.split('\n')[0]
      const headers = firstLine.split(',').map(h => h.trim().replace(/^"|"$/g, ''))
      setCsvHeaders(headers)
      setStep('map')
    }
    reader.readAsText(file)
  }

  // ── Import ────────────────────────────────────────────────────────────────

  async function onImport(form: MappingForm) {
    if (!selectedFile) return
    setImporting(true)
    try {
      const fd = new FormData()
      fd.append('file', selectedFile)
      const res = await apiClient.post<{ imported: number; skipped: number }>(
        '/api/reconciliation/import',
        fd,
        {
          params: {
            bankAccountName: form.bankAccountName,
            dateColumn: form.dateColumn,
            descriptionColumn: form.descriptionColumn,
            amountColumn: form.amountColumn,
            referenceColumn: form.referenceColumn || undefined,
          },
          headers: { 'Content-Type': 'multipart/form-data' },
        }
      )
      setImportResult(res.data)
      await loadUnmatched()
      setStep('reconcile')
    } catch {
      alert('Import failed. Check that the column names are correct.')
    } finally {
      setImporting(false)
    }
  }

  // ── Load unmatched ────────────────────────────────────────────────────────

  async function loadUnmatched() {
    setLoadingData(true)
    try {
      const res = await apiClient.get<UnmatchedData>('/api/reconciliation/unmatched')
      setData(res.data)
    } catch {
      alert('Failed to load unreconciled data.')
    } finally {
      setLoadingData(false)
    }
  }

  // ── Select bank transaction → fetch matches ───────────────────────────────

  async function selectBankTx(tx: BankTransaction) {
    setSelectedBankTx(tx)
    setMatches([])
    setLoadingMatches(true)
    try {
      const res = await apiClient.get<MatchCandidate[]>(`/api/reconciliation/matches/${tx.id}`)
      setMatches(res.data)
    } catch {
      // non-fatal
    } finally {
      setLoadingMatches(false)
    }
  }

  // ── Confirm match ─────────────────────────────────────────────────────────

  async function confirmMatch(journalEntryId: string) {
    if (!selectedBankTx) return
    setConfirmingMatch(journalEntryId)
    try {
      await apiClient.post('/api/reconciliation/match', {
        bankTransactionId: selectedBankTx.id,
        journalEntryId,
      })
      await loadUnmatched()
      setSelectedBankTx(null)
      setMatches([])
    } catch {
      alert('Failed to confirm match.')
    } finally {
      setConfirmingMatch(null)
    }
  }

  // ── Summary numbers ───────────────────────────────────────────────────────

  const bankBalance = data?.bankTransactions.reduce((s, t) => s + t.amount, 0) ?? 0
  const bookBalance = data?.journalLines.reduce((s, l) => s + l.debitAmount - l.creditAmount, 0) ?? 0
  const difference  = bankBalance - bookBalance

  // ─────────────────────────────────────────────────────────────────────────

  return (
    <AppShell title="Bank Reconciliation">
      <div className="p-6 max-w-7xl mx-auto space-y-6">
        <h1 className="text-2xl font-semibold text-gray-900">Bank Reconciliation</h1>

        {/* ── Step: Upload ── */}
        {step === 'upload' && (
          <div className="bg-white rounded-xl border border-gray-200 p-8 text-center space-y-4 max-w-md mx-auto mt-12">
            <div className="text-gray-500 text-sm">Upload a CSV bank statement to begin reconciliation</div>
            <input
              ref={fileRef}
              type="file"
              accept=".csv"
              style={{ display: 'none' }}
              onChange={handleFileChange}
            />
            <button
              onClick={() => fileRef.current?.click()}
              className="px-4 py-2 bg-blue-600 text-white rounded-lg text-sm font-medium hover:bg-blue-700"
            >
              Choose CSV File
            </button>
            {data && (
              <div className="pt-2">
                <button
                  onClick={() => setStep('reconcile')}
                  className="text-sm text-blue-600 underline"
                >
                  Skip — go to reconciliation
                </button>
              </div>
            )}
          </div>
        )}

        {/* ── Step: Column mapping ── */}
        {step === 'map' && (
          <form onSubmit={handleSubmit(onImport)} className="bg-white rounded-xl border border-gray-200 p-6 space-y-4 max-w-lg">
            <h2 className="font-medium text-gray-800">Map CSV Columns</h2>
            <p className="text-xs text-gray-500">Detected headers: {csvHeaders.join(', ')}</p>

            <Field label="Bank Account Name">
              <input {...register('bankAccountName', { required: true })} placeholder="e.g. BDO Checking" className={inputCls} />
              {errors.bankAccountName && <Err />}
            </Field>

            {(['dateColumn', 'descriptionColumn', 'amountColumn'] as const).map(field => (
              <Field key={field} label={fieldLabel(field)}>
                <select {...register(field, { required: true })} className={inputCls}>
                  <option value="">— select —</option>
                  {csvHeaders.map(h => <option key={h} value={h}>{h}</option>)}
                </select>
                {errors[field] && <Err />}
              </Field>
            ))}

            <Field label="Reference Column (optional)">
              <select {...register('referenceColumn')} className={inputCls}>
                <option value="">— none —</option>
                {csvHeaders.map(h => <option key={h} value={h}>{h}</option>)}
              </select>
            </Field>

            <div className="flex gap-3 pt-2">
              <button type="button" onClick={() => setStep('upload')} className="px-4 py-2 border border-gray-300 rounded-lg text-sm">Back</button>
              <button type="submit" disabled={importing} className="px-4 py-2 bg-blue-600 text-white rounded-lg text-sm font-medium hover:bg-blue-700 disabled:opacity-50">
                {importing ? 'Importing…' : 'Import'}
              </button>
            </div>
          </form>
        )}

        {/* ── Step: Reconcile ── */}
        {step === 'reconcile' && (
          <>
            {importResult && (
              <div className="bg-green-50 border border-green-200 rounded-lg px-4 py-3 text-sm text-green-800">
                Import complete: <strong>{importResult.imported}</strong> rows imported, <strong>{importResult.skipped}</strong> skipped (duplicates or parse errors).
              </div>
            )}

            {/* Summary bar */}
            <div className="grid grid-cols-3 gap-4">
              {[
                { label: 'Unreconciled Bank Balance', value: bankBalance },
                { label: 'Unmatched Book Balance', value: bookBalance },
                { label: 'Difference', value: difference },
              ].map(({ label, value }) => (
                <div key={label} className="bg-white border border-gray-200 rounded-xl p-4">
                  <div className="text-xs text-gray-500 mb-1">{label}</div>
                  <div className={`text-xl font-semibold ${value !== 0 && label === 'Difference' ? 'text-red-600' : 'text-gray-900'}`}>
                    {fmt(value)}
                  </div>
                </div>
              ))}
            </div>

            <div className="flex gap-3 items-center">
              <button onClick={() => setStep('upload')} className="text-sm text-blue-600 underline">Import another CSV</button>
              <button onClick={loadUnmatched} disabled={loadingData} className="text-sm text-gray-500 underline">
                {loadingData ? 'Refreshing…' : 'Refresh'}
              </button>
            </div>

            {/* Two-panel layout */}
            <div className="grid grid-cols-2 gap-6">
              {/* Left: Unreconciled bank transactions */}
              <div className="bg-white border border-gray-200 rounded-xl overflow-hidden">
                <div className="px-4 py-3 border-b border-gray-100 font-medium text-sm text-gray-700">
                  Unreconciled Bank Transactions ({data?.bankTransactions.length ?? 0})
                </div>
                <div className="divide-y divide-gray-50 max-h-[560px] overflow-y-auto">
                  {data?.bankTransactions.length === 0 && (
                    <div className="p-4 text-sm text-gray-400 text-center">All transactions reconciled ✓</div>
                  )}
                  {data?.bankTransactions.map(tx => (
                    <button
                      key={tx.id}
                      onClick={() => selectBankTx(tx)}
                      className={`w-full text-left px-4 py-3 hover:bg-blue-50 transition-colors ${selectedBankTx?.id === tx.id ? 'bg-blue-50 border-l-2 border-blue-500' : ''}`}
                    >
                      <div className="flex justify-between items-start">
                        <div>
                          <div className="text-sm font-medium text-gray-900 truncate max-w-[200px]">{tx.description}</div>
                          <div className="text-xs text-gray-400">{tx.transactionDate}{tx.reference ? ` · ${tx.reference}` : ''}</div>
                        </div>
                        <div className={`text-sm font-semibold ${tx.amount < 0 ? 'text-red-600' : 'text-green-700'}`}>
                          {fmt(tx.amount)}
                        </div>
                      </div>
                    </button>
                  ))}
                </div>
              </div>

              {/* Right: Unmatched journal lines + suggested matches */}
              <div className="bg-white border border-gray-200 rounded-xl overflow-hidden">
                <div className="px-4 py-3 border-b border-gray-100 font-medium text-sm text-gray-700">
                  {selectedBankTx
                    ? `Suggested Matches for ${selectedBankTx.description}`
                    : `Unmatched Journal Lines (${data?.journalLines.length ?? 0})`}
                </div>
                <div className="divide-y divide-gray-50 max-h-[560px] overflow-y-auto">
                  {selectedBankTx ? (
                    loadingMatches ? (
                      <div className="p-4 text-sm text-gray-400 text-center">Finding matches…</div>
                    ) : matches.length === 0 ? (
                      <div className="p-4 space-y-3">
                        <div className="text-sm text-gray-400 text-center">No automatic matches found</div>
                        <div className="text-center">
                          <button
                            onClick={() => alert('Create journal entry — coming soon')}
                            className="px-3 py-1.5 text-xs bg-blue-600 text-white rounded-lg hover:bg-blue-700"
                          >
                            Create Journal Entry
                          </button>
                        </div>
                      </div>
                    ) : (
                      <>
                        {matches.map(m => (
                          <div key={m.journalEntryId} className={`px-4 py-3 ${m.confidence === 'exact' ? 'bg-green-50' : ''}`}>
                            <div className="flex justify-between items-start">
                              <div>
                                <div className="flex items-center gap-2 mb-0.5">
                                  <span className="text-sm font-medium text-gray-900">{m.entryNumber}</span>
                                  <span className={`text-xs px-1.5 py-0.5 rounded font-medium ${CONFIDENCE_STYLES[m.confidence]}`}>
                                    {m.confidence}
                                  </span>
                                </div>
                                <div className="text-xs text-gray-500">{m.entryDate} · {m.reason}</div>
                                <div className="text-xs text-gray-500 truncate max-w-[200px]">{m.description}</div>
                              </div>
                              <div className="flex flex-col items-end gap-1">
                                <div className="text-sm font-semibold text-gray-800">{fmt(m.amount)}</div>
                                <button
                                  onClick={() => confirmMatch(m.journalEntryId)}
                                  disabled={confirmingMatch !== null}
                                  className="text-xs px-2 py-1 bg-blue-600 text-white rounded hover:bg-blue-700 disabled:opacity-50"
                                >
                                  {confirmingMatch === m.journalEntryId ? 'Confirming…' : 'Confirm Match'}
                                </button>
                              </div>
                            </div>
                          </div>
                        ))}
                        <div className="px-4 py-3 bg-gray-50 text-center">
                          <button
                            onClick={() => alert('Create journal entry — coming soon')}
                            className="text-xs text-blue-600 underline"
                          >
                            None match — Create Journal Entry
                          </button>
                        </div>
                      </>
                    )
                  ) : (
                    <>
                      {data?.journalLines.length === 0 && (
                        <div className="p-4 text-sm text-gray-400 text-center">No unmatched journal lines</div>
                      )}
                      {data?.journalLines.map(l => (
                        <div key={l.journalEntryId} className="px-4 py-3">
                          <div className="flex justify-between items-start">
                            <div>
                              <div className="text-sm font-medium text-gray-900">{l.entryNumber}</div>
                              <div className="text-xs text-gray-400">{l.entryDate}</div>
                              <div className="text-xs text-gray-500 truncate max-w-[200px]">{l.description}</div>
                            </div>
                            <div className="text-right text-xs space-y-0.5">
                              {l.debitAmount > 0 && <div className="text-gray-700">Dr {fmt(l.debitAmount)}</div>}
                              {l.creditAmount > 0 && <div className="text-gray-500">Cr {fmt(l.creditAmount)}</div>}
                            </div>
                          </div>
                        </div>
                      ))}
                    </>
                  )}
                </div>
              </div>
            </div>
          </>
        )}
      </div>
    </AppShell>
  )
}

// ─── Helpers ─────────────────────────────────────────────────────────────────

const inputCls = 'w-full border border-gray-300 rounded-lg px-3 py-2 text-sm focus:outline-none focus:ring-2 focus:ring-blue-500'

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className="space-y-1">
      <label className="text-sm font-medium text-gray-700">{label}</label>
      {children}
    </div>
  )
}

function Err() {
  return <p className="text-xs text-red-600">Required</p>
}

function fieldLabel(field: string) {
  return field.replace('Column', '').replace(/([A-Z])/g, ' $1').trim() + ' Column'
}
