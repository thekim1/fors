import { lastDaysIso, todayIso } from './format'

/** The period chip's presets (layout rule 2): PeriodPicker offers them, `?period=` holds one. */
export const PERIODS = ['24h', '7d', '30d', '90d', 'month', 'custom'] as const
export type Period = (typeof PERIODS)[number]

/**
 * The days a period covers, as `yyyy-mm-dd` (Stockholm), both included: the last 7, 30 or 90 days up to today (the last
 * 24 hours: the two days they touch; periodInstants has the exact time), this month up to today, or the custom range. A
 * custom range written backwards is read forwards; an empty end is open and reads as today (`to`) or the start of the last
 * 30 days (`from`). An unknown value reads as the last 30 days.
 */
export function periodRange(period: string, from = '', to = '', now: Date = new Date()): { from: string; to: string } {
  const today = todayIso(now)
  const last = (days: number) => ({ from: lastDaysIso(days, now)[0]!, to: today })
  if (period === '24h') return last(2)
  if (period === '7d') return last(7)
  if (period === '90d') return last(90)
  if (period === 'month') return { from: `${today.slice(0, 8)}01`, to: today }
  if (period === 'custom') {
    const start = from || last(30).from
    const end = to || today
    return start > end ? { from: end, to: start } : { from: start, to: end }
  }
  return last(30)
}

/**
 * The instants a report asks for: *Last 24 hours* ends now, every other period is whole days, today included. Usage,
 * PII incidents, missing costs and provider stability use this, so that the same period gives the same figures.
 */
export function periodInstants(period: string, from = '', to = '', now: Date = new Date()): { from: string; to: string } {
  if (period === '24h') return { from: new Date(now.getTime() - 86_400_000).toISOString(), to: now.toISOString() }
  const days = periodRange(period, from, to, now)
  return { from: new Date(`${days.from}T00:00:00`).toISOString(), to: new Date(`${days.to}T23:59:59.999`).toISOString() }
}
