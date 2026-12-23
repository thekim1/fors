import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { BudgetPeriod } from '@/api/types'
import { signIn } from '@/test/helpers'
import OverviewView from './OverviewView.vue'

const summary = vi.fn()
const budgets = vi.fn()
vi.mock('@/api', () => ({ api: { usage: { summary: (...a: unknown[]) => summary(...a) }, budgets: { list: () => budgets() } } }))

const budget = (period: BudgetPeriod, limitUsd: number, spentUsd: number) => ({ id: period, scope: 'Department', period, limitUsd, spentUsd, isActive: true, unit: 'Usd' })

describe('OverviewView', () => {
  beforeEach(() => vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-12-23T17:30:00Z') }))
  afterEach(() => vi.useRealTimers())

  async function mountView() {
    setActivePinia(createPinia())
    signIn('department-admin')
    summary.mockReset().mockResolvedValue({ rows: [], totalRequests: 10, totalErrors: 3, totalCostUsd: 50, totalInputTokens: 0, totalOutputTokens: 0, monthlyTotalsBefore: null })
    budgets.mockResolvedValue([budget('Monthly', 100, 50), budget('Daily', 1000, 0), budget('Yearly', 10, 10)])
    const wrapper = mount(OverviewView, { global: { stubs: { RouterLink: RouterLinkStub, AttentionSection: true, DailySpendChart: true } } })
    await flushPromises()
    return wrapper
  }

  it('asks for the whole first day of the daily spend and of the month', async () => {
    await mountView()
    const [month, daily, last24h] = summary.mock.calls.map((c) => new Date((c[0] as { from: string }).from))
    expect(month).toEqual(new Date('2026-12-01T00:00:00'))
    expect(daily).toEqual(new Date('2026-11-24T00:00:00'))
    expect(last24h).toEqual(new Date('2026-12-22T17:30:00Z'))
  })

  it('links the errors to the list of the same 24 hours', async () => {
    const wrapper = await mountView()
    const link = wrapper.findAllComponents(RouterLinkStub).find((l) => l.text().includes('3 errors'))!
    expect(link.props('to')).toEqual({ name: 'usage', query: { tab: 'requests', period: '24h', outcome: 'errors' } })
  })

  it("compares this month's spend with the monthly budgets only", async () => {
    expect((await mountView()).text()).toContain('50% of monthly department budgets')
  })
})
