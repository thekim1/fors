import { describe, expect, it } from 'vitest'
import { retirement } from './retirement'

const at = (retiresOn: string | null, isEnabled = true) => retirement({ retiresOn, isEnabled }, '2026-12-22')

describe('retirement', () => {
  it('says nothing without a date', () => {
    expect(at(null)).toBeNull()
  })

  it.each([
    ['2027-06-01', 'Retires 1 Jun 2027', 'neutral'],
    ['2027-02-21', 'Retires 21 Feb 2027', 'neutral'], // 61 days
    ['2027-02-20', 'Retires 20 Feb 2027', 'warn'], // 60 days
    ['2026-12-22', 'Retires 22 Dec 2026', 'warn'], // today
    ['2026-12-21', 'Retirement date passed 21 Dec 2026', 'warn'],
  ])('%s: %s (%s)', (date, label, tone) => {
    expect(at(date)).toEqual({ label, tone })
  })

  it('never warns about a disabled model', () => {
    expect(at('2026-12-27', false)).toEqual({ label: 'Retires 27 Dec 2026', tone: 'neutral' })
  })
})
