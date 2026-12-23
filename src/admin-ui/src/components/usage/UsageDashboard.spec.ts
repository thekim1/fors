import { beforeEach, describe, expect, it, vi } from 'vitest'
import { reactive } from 'vue'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { UsageMetrics, UsageMetricsBucket } from '@/api/types'
import { useDepartmentsStore } from '@/stores/departments'
import { useKeysStore } from '@/stores/keys'
import { useTeamsStore } from '@/stores/teams'
import { periodInstants } from '@/utils/period'
import UsageDashboard, { type UsageFilters } from './UsageDashboard.vue'

const metrics = vi.fn()
vi.mock('@/api', () => ({
  api: {
    usage: { metrics: (...a: unknown[]) => metrics(...a) },
    departments: { list: () => Promise.resolve([{ id: 'd1', name: 'Socialtjänst' }]) },
    teams: { list: () => Promise.resolve([{ id: 't1', name: 'Mottagning', departmentId: 'd1' }]) },
    keys: { list: () => Promise.resolve([{ id: 'k1', name: 'Chat app', teamId: 't1', departmentId: 'd1' }]) },
    catalog: { get: () => Promise.resolve({ baseUrl: '', models: [{ name: 'eu/gpt', residency: 'Eu' }], routes: [] }) },
  },
}))

const stats = (avg: number | null) => ({ avg, p50: avg, p90: avg, p95: avg, p99: avg })
function bucket(start: string, requests: number): UsageMetricsBucket {
  return {
    start, requests, successes: requests, providerErrors: 0, refused: 0, cancelled: 0, fallbacks: 0, costUsd: requests / 100,
    inputTokens: requests * 10, cachedInputTokens: requests * 4, outputTokens: requests * 2,
    latency: stats(requests ? 1200 : null), overhead: stats(requests ? 9 : null), firstTokenAvgMs: null, firstTokenP95Ms: null, tokensPerSecond: requests ? 40 : null,
  }
}
function data(overrides: Partial<UsageMetrics> = {}): UsageMetrics {
  return {
    from: '2026-10-06T00:00:00Z', to: '2026-10-13T00:00:00Z', bucket: 'day', timeZone: 'Europe/Stockholm', recordsFrom: null,
    totals: {
      requests: 30, successes: 29, providerErrors: 1, refused: 0, cancelled: 0, fallbacks: 3, costUsd: 0.3, inputTokens: 300, cachedInputTokens: 120,
      outputTokens: 60, cacheHitRate: 0.4, latency: stats(1200), overhead: stats(9), firstToken: { avg: null, p50: null, p95: null }, tokensPerSecond: 40,
    },
    buckets: [bucket('2026-10-11T22:00:00Z', 10), bucket('2026-10-12T22:00:00Z', 20)],
    models: [{ model: 'eu/gpt', requests: 30, costUsd: 0.3, requestsPerBucket: [10, 20], costUsdPerBucket: [0.1, 0.2] }],
    ...overrides,
  }
}

/** The Usage page's filters, which it keeps in the address and hands to the dashboard (one set for both tabs). */
const filters = (overrides: Partial<UsageFilters> = {}): UsageFilters => reactive({
  period: '7d', from: '', to: '', departmentId: '', teamId: '', keyId: '', model: '', provider: '', outcome: '', endpoint: '', ...overrides,
})

async function mountDashboard(f: UsageFilters = filters()) {
  setActivePinia(createPinia())
  // The Usage page loads the organisation for both of its tabs.
  await Promise.all([useDepartmentsStore().load(), useTeamsStore().load(), useKeysStore().load()])
  const wrapper = mount(UsageDashboard, { props: { filters: f }, global: { stubs: { RouterLink: RouterLinkStub } } })
  await flushPromises()
  return wrapper
}

beforeEach(() => metrics.mockReset())

describe('UsageDashboard', () => {
  it('asks for everything that did not succeed as errors, and for one outcome by its name', async () => {
    metrics.mockResolvedValue(data())
    await mountDashboard(filters({ outcome: 'errors' }))
    expect(metrics.mock.lastCall![0]).toMatchObject({ errors: true })
    expect(metrics.mock.lastCall![0]).not.toHaveProperty('outcome')
    await mountDashboard(filters({ outcome: 'ProviderError' }))
    expect(metrics.mock.lastCall![0]).toMatchObject({ outcome: 'ProviderError' })
  })

  it("sets a filter from the name in a chart's legend, but not for models or outcomes that are several", async () => {
    metrics.mockResolvedValue(data({ models: [...data().models, { model: null, requests: 1, costUsd: 0, requestsPerBucket: [1, 0], costUsdPerBucket: [0, 0] }] }))
    const wrapper = await mountDashboard()
    const names = wrapper.findAll('[data-test=legend-filter]').map((b) => b.text())
    expect(names.map((n) => n.replace(': show only this', '').trim())).toEqual(['eu/gpt', 'Success', 'Provider error', 'Cancelled', 'eu/gpt'])
    await wrapper.findAll('[data-test=legend-filter]')[0]!.trigger('click')
    await wrapper.findAll('[data-test=legend-filter]')[2]!.trigger('click')
    expect(wrapper.emitted('filter')).toEqual([['model', 'eu/gpt'], ['outcome', 'ProviderError']])
  })

  it('shows what the page has for filters that leave nothing, instead of empty charts', async () => {
    metrics.mockResolvedValue(data({ totals: { ...data().totals, requests: 0 } }))
    setActivePinia(createPinia())
    const wrapper = mount(UsageDashboard, { props: { filters: filters({ model: 'x' }) }, slots: { 'no-requests': 'Nothing here' }, global: { stubs: { RouterLink: RouterLinkStub } } })
    await flushPromises()
    expect(wrapper.text()).toBe('Nothing here')
  })

  it('says it is loading until the first answer, then keeps the cards while a filter reloads them', async () => {
    let answer!: (value: UsageMetrics) => void
    metrics.mockReturnValue(new Promise<UsageMetrics>((resolve) => (answer = resolve)))
    const f = filters()
    const wrapper = await mountDashboard(f)
    expect(wrapper.find('[role=status]').text()).toContain('Loading')

    answer(data())
    await flushPromises()
    expect(wrapper.find('[role=status]').exists()).toBe(false)
    expect(wrapper.text()).toContain('Cost')

    let reload!: (value: UsageMetrics) => void
    metrics.mockReturnValue(new Promise<UsageMetrics>((resolve) => (reload = resolve))) // a reload that has not answered yet
    f.period = '30d'
    await flushPromises()
    expect(wrapper.find('[role=status]').exists()).toBe(false)
    expect(wrapper.text()).toContain('Cost')
    reload(data())
    await flushPromises()
  })

  it('loads the last seven days and shows the headline of every card', async () => {
    metrics.mockResolvedValue(data())
    const wrapper = await mountDashboard()

    const query = metrics.mock.lastCall![0] as { from: string; to: string }
    expect(query).toEqual(periodInstants('7d')) // whole days, like the Requests and costs tab
    const titles = wrapper.findAll('h3').map((h) => h.text())
    expect(titles).toEqual(['Cost', 'Requests', 'Tokens', 'Provider cache hit rate', 'Requests by model', 'Latency', 'Gateway overhead', 'Time to first token', 'Throughput'])
    expect(wrapper.text()).toMatch(/Total 0,30\sUS\$/)
    expect(wrapper.text()).toContain('3,3% errors · 10% fell back')
    expect(wrapper.find('[role="meter"]').attributes('aria-valuenow')).toBe('40')
    expect(wrapper.text()).toContain('No streamed answers in this period.')
  })

  it('reloads at once when the page\'s filters or period change: the last 24 hours end now, a custom period is whole days', async () => {
    metrics.mockResolvedValue(data())
    const f = filters()
    await mountDashboard(f)
    f.departmentId = 'd1'
    f.endpoint = 'Embeddings'
    await flushPromises()
    expect(metrics).toHaveBeenLastCalledWith(expect.objectContaining({ departmentId: 'd1', endpoint: 'Embeddings' }))

    f.period = '24h'
    await flushPromises()
    let query = metrics.mock.lastCall![0] as { from: string; to: string }
    expect(new Date(query.to).getTime() - new Date(query.from).getTime()).toBe(86_400_000)

    Object.assign(f, { period: 'custom', from: '2026-11-01', to: '2026-11-03', departmentId: '', endpoint: '' })
    await flushPromises()
    query = metrics.mock.lastCall![0] as { from: string; to: string }
    expect(new Date(query.from).getDate()).toBe(1)
    expect(new Date(query.to).getDate()).toBe(3)
    expect(metrics).toHaveBeenLastCalledWith(expect.not.objectContaining({ departmentId: expect.anything() }))
  })

  it('says where the charts start when older usage is only kept as monthly totals', async () => {
    metrics.mockResolvedValue(data({ recordsFrom: '2026-10-01T00:00:00Z' }))
    const wrapper = await mountDashboard()
    expect(wrapper.text()).toContain('The charts start on 1 Oct 2026')
  })

  it('switches a card to its table view', async () => {
    metrics.mockResolvedValue(data())
    const wrapper = await mountDashboard()
    await wrapper.findAll('button[aria-label="Table"]')[0]!.trigger('click')
    expect(wrapper.find('table caption').text()).toBe('Cost')
  })

  it('links to the failed requests of exactly the same period', async () => {
    metrics.mockResolvedValue(data())
    const link = async (f: UsageFilters) => {
      const wrapper = await mountDashboard(f)
      return wrapper.findAllComponents(RouterLinkStub).find((l) => l.text().includes('Show failed requests'))!.props('to')
    }
    expect(await link(filters({ period: '24h' }))).toEqual({ name: 'usage', query: { tab: 'requests', period: '24h', outcome: 'errors' } })
    expect(await link(filters({ period: 'custom', from: '2026-10-06', to: '2026-10-13' }))).toMatchObject({ query: { period: 'custom', from: '2026-10-06', to: '2026-10-13' } })
  })
})
