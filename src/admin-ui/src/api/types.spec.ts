import { describe, expect, it } from 'vitest'
import { BUDGET_PERIOD_VALUES, GATEWAY_ENDPOINT_VALUES } from './generated'
import { BUDGET_PERIODS, GATEWAY_ENDPOINTS } from './types'

// These lists are written by hand for their order, so a value the API adds must be added to them.
describe('lists in the order they are shown', () => {
  it('has every budget period', () => {
    expect([...BUDGET_PERIODS].sort()).toEqual([...BUDGET_PERIOD_VALUES].sort())
  })

  it('has every endpoint usage is recorded for', () => {
    const withUsage = GATEWAY_ENDPOINT_VALUES.filter((e) => e !== 'Models' && e !== 'Context')
    expect([...GATEWAY_ENDPOINTS].sort()).toEqual([...withUsage].sort())
  })
})
