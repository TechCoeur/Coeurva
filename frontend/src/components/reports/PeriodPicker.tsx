import { useState } from 'react'
import {
  PRESET_LABELS,
  endOfDay,
  parseDateParam,
  presetPeriod,
  startOfDay,
  toDateParam,
  type Period,
} from '../../utils/reportPeriod'

interface Props {
  period: Period
  onChange: (p: Period) => void
}

/** "Change period" button + popover with presets and a custom from/to range. Keyboard-operable (native buttons/inputs). */
export function PeriodPicker({ period, onChange }: Props) {
  const [open, setOpen] = useState(false)
  const [customFrom, setCustomFrom] = useState(toDateParam(period.from))
  const [customTo, setCustomTo] = useState(toDateParam(period.to))

  const apply = (p: Period) => {
    onChange(p)
    setCustomFrom(toDateParam(p.from))
    setCustomTo(toDateParam(p.to))
    setOpen(false)
  }

  const applyCustom = () => {
    const f = parseDateParam(customFrom)
    const t = parseDateParam(customTo)
    if (!f || !t || f > t) return
    apply({ from: startOfDay(f), to: endOfDay(t), preset: 'custom' })
  }

  return (
    <div style={{ position: 'relative' }}>
      <button
        className="btn btn-secondary btn-sm"
        aria-haspopup="dialog"
        aria-expanded={open}
        onClick={() => setOpen(o => !o)}
      >
        Change period
      </button>
      {open && (
        <div
          role="dialog"
          aria-label="Choose report period"
          className="card"
          style={{ position: 'absolute', right: 0, top: '100%', marginTop: 6, zIndex: 20, minWidth: 260, boxShadow: '0 4px 14px rgba(0,0,0,0.12)' }}
        >
          <div style={{ display: 'flex', flexDirection: 'column', gap: 4, marginBottom: 12 }}>
            {(Object.keys(PRESET_LABELS) as Array<keyof typeof PRESET_LABELS>).map(key => (
              <button
                key={key}
                className={`btn btn-sm ${period.preset === key ? 'btn-primary' : 'btn-ghost'}`}
                style={{ justifyContent: 'flex-start' }}
                onClick={() => apply(presetPeriod(key))}
              >
                {PRESET_LABELS[key]}
              </button>
            ))}
          </div>
          <div style={{ display: 'flex', gap: 8, alignItems: 'end' }}>
            <label style={{ fontSize: 11 }}>
              From
              <input type="date" value={customFrom} onChange={e => setCustomFrom(e.target.value)} style={{ display: 'block' }} />
            </label>
            <label style={{ fontSize: 11 }}>
              To
              <input type="date" value={customTo} onChange={e => setCustomTo(e.target.value)} style={{ display: 'block' }} />
            </label>
          </div>
          <button className="btn btn-primary btn-sm" style={{ marginTop: 10 }} onClick={applyCustom}>Apply</button>
        </div>
      )}
    </div>
  )
}
