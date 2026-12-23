import { describe, expect, it } from 'vitest'
import { formatUsdCost, lastDaysIso, quietZero } from './format'

describe('formatUsdCost', () => {
  it('keeps up to four decimals under one dollar, so small costs are visible', () => {
    expect(formatUsdCost(0.0035)).toBe('0,0035\u00A0US$')
    expect(formatUsdCost(0.125)).toBe('0,125\u00A0US$')
    expect(formatUsdCost(48210.3)).toBe('48\u00A0210,30\u00A0US$')
    expect(formatUsdCost(null)).toBe('—')
  })

  it('does not show a cost as 0 when there is one', () => {
    expect(formatUsdCost(0.00004)).toBe('<0,0001\u00A0US$')
    expect(formatUsdCost(0.00005)).toBe('0,0001\u00A0US$')
    expect(formatUsdCost(0)).toBe('0,00\u00A0US$')
  })
})

describe('lastDaysIso', () => {
  it('lists calendar days up to today, oldest first, also across a month end and a clock change', () => {
    expect(lastDaysIso(3, new Date('2026-11-01T10:00:00Z'))).toEqual(['2026-10-30', '2026-10-31', '2026-11-01'])
    expect(lastDaysIso(2, new Date('2026-03-30T00:30:00+02:00'))).toEqual(['2026-03-29', '2026-03-30'])
    expect(lastDaysIso(30, new Date('2026-10-24T12:00:00Z'))).toHaveLength(30)
  })
})

describe('quietZero', () => {
  it('greys a zero or a missing count and leaves the rest alone', () => {
    expect([0, null, undefined].map(quietZero)).toEqual(['text-fg-3', 'text-fg-3', 'text-fg-3'])
    expect(quietZero(3)).toBeUndefined()
  })
})
