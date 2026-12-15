/**
 * Report period helpers shared by the Reports hub and the individual statements.
 * Periods are calendar-day based in the user's local time (the tenant timezone defaults to Asia/Manila).
 * Both bounds are inclusive: `from` = 00:00:00.000 of the first day, `to` = 23:59:59.999 of the last day.
 */
export type PresetKey = 'this-month' | 'last-month' | 'this-quarter' | 'ytd' | 'last-12-months' | 'custom'

export interface Period {
  from: Date
  to: Date
  preset: PresetKey
}

export const PRESET_LABELS: Record<Exclude<PresetKey, 'custom'>, string> = {
  'this-month': 'This month',
  'last-month': 'Last month',
  'this-quarter': 'This quarter',
  'ytd': 'Year to date',
  'last-12-months': 'Last 12 months',
}

export const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate(), 0, 0, 0, 0)
export const endOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate(), 23, 59, 59, 999)

const pad = (n: number) => String(n).padStart(2, '0')

/** Local calendar date as YYYY-MM-DD. */
export function toDateParam(d: Date): string {
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`
}

/** Parses YYYY-MM-DD into a local Date; returns null for anything else (incl. impossible dates). */
export function parseDateParam(s: string | null | undefined): Date | null {
  const m = /^(\d{4})-(\d{2})-(\d{2})$/.exec(s ?? '')
  if (!m) return null
  const [y, mo, d] = [Number(m[1]), Number(m[2]), Number(m[3])]
  const date = new Date(y, mo - 1, d)
  return date.getFullYear() === y && date.getMonth() === mo - 1 && date.getDate() === d ? date : null
}

export function presetPeriod(key: Exclude<PresetKey, 'custom'>, now: Date = new Date()): Period {
  const y = now.getFullYear()
  const m = now.getMonth()
  switch (key) {
    case 'this-month':
      return { preset: key, from: new Date(y, m, 1), to: endOfDay(new Date(y, m + 1, 0)) }
    case 'last-month':
      return { preset: key, from: new Date(y, m - 1, 1), to: endOfDay(new Date(y, m, 0)) }
    case 'this-quarter': {
      const q = Math.floor(m / 3) * 3
      return { preset: key, from: new Date(y, q, 1), to: endOfDay(new Date(y, q + 3, 0)) }
    }
    case 'ytd':
      return { preset: key, from: new Date(y, 0, 1), to: endOfDay(now) }
    case 'last-12-months':
      return { preset: key, from: new Date(y, m - 11, 1), to: endOfDay(new Date(y, m + 1, 0)) }
  }
}

/** Reads ?from=&to=&preset= — invalid or missing values fall back to the current month. */
export function periodFromParams(params: URLSearchParams, now: Date = new Date()): Period {
  const from = parseDateParam(params.get('from'))
  const to = parseDateParam(params.get('to'))
  if (from && to && from <= to) {
    const preset = params.get('preset') as PresetKey | null
    return {
      from: startOfDay(from),
      to: endOfDay(to),
      preset: preset && preset in PRESET_LABELS ? preset : 'custom',
    }
  }
  return presetPeriod('this-month', now)
}

export function periodToParams(p: Period): Record<string, string> {
  const out: Record<string, string> = { from: toDateParam(p.from), to: toDateParam(p.to) }
  if (p.preset !== 'custom') out.preset = p.preset
  return out
}

/** The comparison period for a preset (calendar-aware). Null for custom ranges → the API uses an equal-length period. */
export function previousPeriod(p: Period): { from: Date; to: Date } | null {
  const { from, to } = p
  switch (p.preset) {
    case 'this-month':
    case 'last-month':
      return { from: new Date(from.getFullYear(), from.getMonth() - 1, 1), to: endOfDay(new Date(from.getFullYear(), from.getMonth(), 0)) }
    case 'this-quarter':
      return { from: new Date(from.getFullYear(), from.getMonth() - 3, 1), to: endOfDay(new Date(from.getFullYear(), from.getMonth(), 0)) }
    case 'ytd':
      return { from: new Date(from.getFullYear() - 1, 0, 1), to: endOfDay(new Date(to.getFullYear() - 1, to.getMonth(), to.getDate())) }
    case 'last-12-months':
      return { from: new Date(from.getFullYear(), from.getMonth() - 12, 1), to: endOfDay(new Date(from.getFullYear(), from.getMonth(), 0)) }
    default:
      return null
  }
}

const MONTH_YEAR = new Intl.DateTimeFormat('en-PH', { month: 'long', year: 'numeric' })
const DAY = new Intl.DateTimeFormat('en-PH', { day: 'numeric', month: 'short', year: 'numeric' })

/** "March 2026" for a whole calendar month, otherwise "1 Jan 2026 – 31 Mar 2026". */
export function periodLabel(p: { from: Date; to: Date }): string {
  const isWholeMonth =
    p.from.getDate() === 1 &&
    p.from.getFullYear() === p.to.getFullYear() &&
    p.from.getMonth() === p.to.getMonth() &&
    p.to.getDate() === new Date(p.to.getFullYear(), p.to.getMonth() + 1, 0).getDate()
  return isWholeMonth ? MONTH_YEAR.format(p.from) : `${DAY.format(p.from)} – ${DAY.format(p.to)}`
}
