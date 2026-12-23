import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, RouterLinkStub } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { useUiStore } from '@/stores/ui'
import { signIn } from '@/test/helpers'
import { requestsLink } from '@/utils/requestsLink'
import UsageView from './UsageView.vue'

const summary = vi.fn()
const requests = vi.fn()
const lookup = vi.fn()
vi.mock('@/api', () => ({
  api: {
    usage: {
      summary: (...a: unknown[]) => summary(...a),
      requests: (...a: unknown[]) => requests(...a),
      exportCsvUrl: (query: object) => `/export?${new URLSearchParams(Object.entries(query))}`,
      request: (...a: unknown[]) => lookup(...a),
    },
    departments: { list: () => Promise.resolve([]) },
    teams: { list: () => Promise.resolve([]) },
    keys: { list: () => Promise.resolve([]) },
    catalog: { list: () => Promise.resolve([]) },
  },
}))

const emptySummary = { rows: [], totalRequests: 0, totalErrors: 0, totalCostUsd: 0, totalInputTokens: 0, totalOutputTokens: 0, monthlyTotalsBefore: null }

async function mountView(location: Parameters<ReturnType<typeof createRouter>['push']>[0]) {
  setActivePinia(createPinia())
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/usage', name: 'usage', component: { render: () => null } }] })
  await router.push(location)
  const wrapper = mount(UsageView, { global: { plugins: [router], stubs: { RouterLink: RouterLinkStub, UsageDashboard: true } } })
  await flushPromises()
  return { wrapper, router }
}

beforeEach(() => {
  summary.mockReset().mockResolvedValue(emptySummary)
  lookup.mockReset().mockRejectedValue(new Error('not found'))
  requests.mockReset().mockResolvedValue({ items: [], total: 3, page: 1, pageSize: 50 })
})

describe('UsageView requests and costs', () => {
  it('opens a link from another page with its filters set as chips', async () => {
    const { wrapper } = await mountView(requestsLink({ from: '2026-11-24', to: '2026-11-25', outcome: 'errors' }))
    expect(requests).toHaveBeenLastCalledWith(expect.objectContaining({ errors: true, page: 1 }))
    expect(new Date(requests.mock.lastCall![0].from).getDate()).toBe(24)
    expect(wrapper.get<HTMLSelectElement>('[data-test=outcome] select').element.value).toBe('errors')
    expect(wrapper.get('[data-test=request-count]').text()).toBe('3 requests')
  })

  it('keeps a changed filter in the address and loads again, and Clear filters empties it', async () => {
    const { wrapper, router } = await mountView('/usage?tab=requests&outcome=Success')
    await wrapper.get('[data-test=outcome] select').setValue('ProviderError')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ tab: 'requests', outcome: 'ProviderError' })
    expect(requests).toHaveBeenLastCalledWith(expect.objectContaining({ outcome: 'ProviderError' }))

    expect(summary.mock.lastCall![0]).not.toHaveProperty('outcome') // the summary keeps the total

    await wrapper.get('[data-test=clear-filters]').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ tab: 'requests' })
    expect(requests.mock.lastCall![0]).not.toHaveProperty('outcome')
  })

  it('gives every filter in the bar to the summary, the request list and the export', async () => {
    const id = (n: number) => `00000000-0000-4000-8000-00000000000${n}`
    const scope = { departmentId: id(1), teamId: id(2), keyId: id(3), model: 'chat', provider: 'eu' }
    const { wrapper } = await mountView(`/usage?tab=requests&outcome=errors&${new URLSearchParams(scope)}`)
    expect(summary).toHaveBeenLastCalledWith(expect.objectContaining(scope))
    expect(requests).toHaveBeenLastCalledWith(expect.objectContaining(scope))
    const link = new URL(wrapper.get('header a').attributes('href')!, 'https://x')
    expect(Object.fromEntries(link.searchParams)).toEqual({ ...scope, from: expect.any(String), to: expect.any(String) }) // not the list's outcome
    expect(wrapper.text()).not.toContain('only filter')
  })

  it('shows the billed parts of the tokens in the details only when there are any', async () => {
    const request = {
      requestId: 'r1', timestamp: '2026-12-22T10:00:00Z', keyPrefix: 'fors-sk-a', keyName: 'Key', teamName: 'Team', departmentName: 'Department', endpoint: '/v1/messages',
      requestedModel: 'claude', providerName: 'anthropic', upstreamModel: 'claude', inputTokens: 1700, cachedInputTokens: 500, outputTokens: 400, latencyMs: 10, statusCode: 200,
      outcome: 'Success', fallbackCount: 0, streamed: false, piiActionApplied: null, piiCategories: null, errorCode: null, routingRuleId: null, routingRuleName: null, costUsd: 0.01,
      upstreamMs: null, timeToFirstTokenMs: null, providerFirstTokenMs: null, cacheWriteInputTokens: 200, reasoningTokens: 250, audioInputTokens: 0, audioOutputTokens: 0, images: 0,
    }
    requests.mockResolvedValue({ items: [request], total: 1, page: 1, pageSize: 50 })
    const { wrapper, router } = await mountView('/usage?tab=requests')
    await wrapper.get('tbody tr').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ tab: 'requests', request: 'r1' }) // can be shared
    expect(lookup).not.toHaveBeenCalled()
    const text = wrapper.text() + document.body.textContent
    expect(text).toMatch(/Written to cache\s*200/)
    expect(text).toMatch(/Reasoning\s*250/)
    expect(text).not.toContain('Audio input')
    expect(text).not.toContain('Images')
    wrapper.unmount()
  })

  it('looks up the request of a link, and keeps its tab when the details close', async () => {
    lookup.mockResolvedValue({ requestId: 'r9', keyName: 'Key', outcome: 'Success', upstreamMs: null, timeToFirstTokenMs: null, timestamp: '2026-12-22T10:00:00Z' })
    const { wrapper, router } = await mountView('/usage?request=r9')
    expect(lookup).toHaveBeenCalledWith('r9')
    const drawer = wrapper.findAllComponents({ name: 'UiDrawer' }).find((d) => d.props('subtitle') === 'r9')!
    expect(drawer.props('open')).toBe(true)
    drawer.vm.$emit('update:open', false)
    await flushPromises()
    expect(drawer.props('open')).toBe(false)
    expect(router.currentRoute.value.query).toEqual({ tab: 'requests' })
  })

  it('shows the totals as tiles, and lists the failed requests from the one with errors', async () => {
    summary.mockResolvedValue({ ...emptySummary, totalRequests: 9, totalErrors: 2, totalInputTokens: 30, totalOutputTokens: 12 })
    const { wrapper, router } = await mountView('/usage?tab=requests')
    expect(wrapper.findAll('[data-test=usage-totals] [data-test=summary-tile-value]').map((v) => v.text().replace(/\s/g, ' '))).toEqual(['9', expect.stringContaining('0'), '42', '2'])
    await wrapper.get('[data-test=usage-totals] button').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ tab: 'requests', outcome: 'errors' })
  })

  it("filters by a summary row's name, and says how many requests are left", async () => {
    const row = { key: 'eu', label: 'eu', requests: 7, inputTokens: 0, outputTokens: 0, costUsd: 0, errors: 0 }
    summary.mockResolvedValue({ ...emptySummary, totalRequests: 7, rows: [row] })
    const { wrapper, router } = await mountView('/usage?tab=requests&group=provider')
    expect(wrapper.get('[data-test=filter-count]').text()).toBe('7 requests')
    await wrapper.get('[data-test=filter-by]').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ tab: 'requests', group: 'provider', provider: 'eu' })
    expect(summary).toHaveBeenLastCalledWith(expect.objectContaining({ provider: 'eu' }))
  })

  it('cannot filter by a month of totals, which has no days', async () => {
    const row = { key: '2025-01', label: '2025-01', requests: 7, inputTokens: 0, outputTokens: 0, costUsd: 0, errors: 1 }
    summary.mockResolvedValue({ ...emptySummary, rows: [row] })
    const { wrapper } = await mountView('/usage?tab=requests&group=day')
    expect(wrapper.find('[data-test=filter-by]').exists()).toBe(false)
  })

  it('has one filter row for both tabs: the dashboard gets the filters, and the request list drops the endpoint', async () => {
    const { wrapper, router } = await mountView('/usage?departmentId=00000000-0000-4000-8000-000000000001&endpoint=Embeddings')
    expect(wrapper.find('[data-test="chip-Endpoint"]').exists()).toBe(true)
    const dashboard = wrapper.findComponent({ name: 'UsageDashboard' })
    expect(dashboard.props('filters')).toMatchObject({ period: '7d', endpoint: 'Embeddings' })

    await wrapper.findAll('[role=tab]')[1]!.trigger('click')
    await flushPromises()
    expect(wrapper.find('[data-test="chip-Endpoint"]').exists()).toBe(false)
    expect(useUiStore().toasts.map((t) => t.message)).toEqual([expect.stringContaining('Endpoint filter removed')])
    expect(router.currentRoute.value.query).toEqual({ tab: 'requests', departmentId: '00000000-0000-4000-8000-000000000001' })
  })
})

describe('UsageView for a viewer', () => {
  it('offers no key filter, but names the key chosen in the summary', async () => {
    summary.mockResolvedValue({ ...emptySummary, totalRequests: 1, rows: [{ key: 'k1', label: 'Chat app', requests: 1, errors: 0, costUsd: 0, inputTokens: 1, outputTokens: 1 }] })
    setActivePinia(createPinia())
    signIn('viewer')
    const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/usage', name: 'usage', component: { render: () => null } }] })
    await router.push('/usage?tab=requests&group=key')
    const wrapper = mount(UsageView, { global: { plugins: [router], stubs: { RouterLink: RouterLinkStub, UsageDashboard: true } } })
    await flushPromises()
    await wrapper.get('[data-test=filter-input]').trigger('click')
    expect(wrapper.find('[data-option="filter-keyId"]').exists()).toBe(false)

    await wrapper.findAll('table')[0]!.get('tbody th button').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query.keyId).toBe('k1')
    expect(wrapper.get('[data-test=filters]').text()).toContain('Chat app')
  })
})
