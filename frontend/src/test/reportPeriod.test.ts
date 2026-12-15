import { describe, expect, it } from 'vitest'
import {
  parseDateParam, periodFromParams, periodLabel, periodToParams, presetPeriod, previousPeriod, toDateParam,
} from '../utils/reportPeriod'

const NOW = new Date(2026, 2, 15, 10, 0, 0) // 15 Mar 2026

describe('reportPeriod', () => {
  it('this-month spans the first to the last day inclusive', () => {
    const p = presetPeriod('this-month', NOW)
    expect(toDateParam(p.from)).toBe('2026-03-01')
    expect(toDateParam(p.to)).toBe('2026-03-31')
    expect(p.to.getHours()).toBe(23)
  })

  it('this-quarter is Jan–Mar for March', () => {
    const p = presetPeriod('this-quarter', NOW)
    expect([toDateParam(p.from), toDateParam(p.to)]).toEqual(['2026-01-01', '2026-03-31'])
  })

  it('ytd runs from 1 Jan to today; last-12-months covers 12 whole months', () => {
    expect(toDateParam(presetPeriod('ytd', NOW).from)).toBe('2026-01-01')
    const l12 = presetPeriod('last-12-months', NOW)
    expect([toDateParam(l12.from), toDateParam(l12.to)]).toEqual(['2025-04-01', '2026-03-31'])
  })

  it('previous period of March is February (calendar-aware, not 31 days back)', () => {
    const prev = previousPeriod(presetPeriod('this-month', NOW))!
    expect([toDateParam(prev.from), toDateParam(prev.to)]).toEqual(['2026-02-01', '2026-02-28'])
  })

  it('previous period of a quarter is the previous quarter; custom has none', () => {
    const prev = previousPeriod(presetPeriod('this-quarter', NOW))!
    expect([toDateParam(prev.from), toDateParam(prev.to)]).toEqual(['2025-10-01', '2025-12-31'])
    expect(previousPeriod({ from: NOW, to: NOW, preset: 'custom' })).toBeNull()
  })

  it('round-trips through URL params and falls back to this month on garbage', () => {
    const p = presetPeriod('last-month', NOW)
    const back = periodFromParams(new URLSearchParams(periodToParams(p)), NOW)
    expect(toDateParam(back.from)).toBe('2026-02-01')
    expect(back.preset).toBe('last-month')

    const bad = periodFromParams(new URLSearchParams('from=nope&to=2026-13-40'), NOW)
    expect(bad.preset).toBe('this-month')
    expect(parseDateParam('2026-02-30')).toBeNull()
  })

  it('labels a whole month by name and ranges by dates', () => {
    expect(periodLabel(presetPeriod('this-month', NOW))).toBe('March 2026')
    expect(periodLabel(presetPeriod('this-quarter', NOW))).toContain('–')
  })
})
