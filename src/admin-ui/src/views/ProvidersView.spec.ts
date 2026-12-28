import { describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { chooseFilter } from '@/test/helpers'
import type { Model, Provider } from '@/api/types'
import ProvidersView from './ProvidersView.vue'

const provider = (id: string, name: string, type: Provider['type']) =>
  ({ id, name, displayName: null, type, residency: 'Eu', baseUrl: 'https://example.test/v1', isEnabled: true, isDrained: false, deploymentCount: 1 }) as unknown as Provider
const model = (id: string, name: string, kind: Model['kind']) =>
  ({ id, name, publicName: name, upstreamModel: name, providerId: 'p1', providerName: 'eu', kind, residency: 'Eu', features: [], contextWindow: null, currentPrice: null, priceMode: 'Manual', isEnabled: true }) as unknown as Model

const listProviders = vi.fn(() => Promise.resolve([provider('p1', 'eu', 'OpenAICompatible'), provider('p2', 'claude', 'Anthropic')]))
const listModels = vi.fn(() => Promise.resolve([model('m1', 'eu/chat', 'Chat'), model('m2', 'eu/embed', 'Embedding')]))
vi.mock('@/api', () => ({
  api: {
    providers: { list: () => listProviders() },
    models: { list: () => listModels() },
  },
}))

async function mountView(address: string) {
  setActivePinia(createPinia())
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/providers', component: { render: () => null } }] })
  await router.push(address)
  const wrapper = mount(ProvidersView, { global: { plugins: [router], stubs: { ProviderFormDrawer: true, ModelFormDrawer: true, DiscoverModelsDialog: true } } })
  await flushPromises()
  return { wrapper, router }
}

const rows = (wrapper: Awaited<ReturnType<typeof mountView>>['wrapper']) => wrapper.findAll('tbody tr').length

describe('ProvidersView (layout rules 2 and 6)', () => {
  it('has Providers and Models as tabs kept in the address, and an older ?show=models link opens Models', async () => {
    const { wrapper, router } = await mountView('/providers?show=models')
    expect(router.currentRoute.value.query).toEqual({ tab: 'models' })
    expect(wrapper.get('[role=tab][aria-selected=true]').text()).toContain('Models (2)')
    expect(wrapper.get('[role=tabpanel]').attributes('aria-labelledby')).toBe('providers-tab-models')
  })

  it('filters with chips kept in the address, and the other tab drops the filters it does not have, keeping the search', async () => {
    const { wrapper, router } = await mountView('/providers?tab=models')
    await chooseFilter(wrapper, 'kind', 'Embedding')
    await flushPromises()
    expect(rows(wrapper)).toBe(1)
    expect(router.currentRoute.value.query).toEqual({ tab: 'models', kind: 'Embedding' })

    await wrapper.get('#model-search').setValue('e')
    await flushPromises()
    await wrapper.findAll('[role=tab]')[0]!.trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ q: 'e' })
    expect(rows(wrapper)).toBe(2)

    await chooseFilter(wrapper, 'type', 'Anthropic')
    await flushPromises()
    expect(rows(wrapper)).toBe(1)
    expect(router.currentRoute.value.query).toEqual({ q: 'e', type: 'Anthropic' })
  })

  it('says when a model that is on cannot be used because its provider is off, and what no capabilities mean', async () => {
    listProviders.mockResolvedValueOnce([{ ...provider('p1', 'eu', 'OpenAICompatible'), isEnabled: false }, provider('p2', 'claude', 'Anthropic')])
    listModels.mockResolvedValueOnce([
      { ...model('m1', 'a-off', 'Chat'), isEnabled: false },
      model('m2', 'b-provider-off', 'Embedding'),
      { ...model('m3', 'c-on', 'Chat'), providerId: 'p2' },
    ])
    const { wrapper } = await mountView('/providers?tab=models')
    const rowsText = wrapper.findAll('tbody tr').map((r) => r.text())
    const statuses = ['Provider disabled', 'Disabled', 'Enabled']
    expect(rowsText.map((t) => statuses.find((status) => t.includes(status)))).toEqual(['Disabled', 'Provider disabled', 'Enabled'])
    expect(rowsText.map((t) => t.includes('Not set'))).toEqual([true, false, true])
  })

  it('says so for the models of a drained provider too', async () => {
    listProviders.mockResolvedValueOnce([{ ...provider('p1', 'eu', 'OpenAICompatible'), isDrained: true }])
    listModels.mockResolvedValueOnce([model('m1', 'a', 'Chat')])
    const { wrapper } = await mountView('/providers?tab=models')
    expect(wrapper.get('tbody tr').text()).toContain('Provider drained')
  })

  it('marks models with a retirement date and finds them with the Retiring filter, which Providers does not have', async () => {
    // Far from today on both sides, so the clock does not matter.
    listModels.mockResolvedValueOnce([
      model('m1', 'stays', 'Chat'),
      { ...model('m2', 'later', 'Chat'), retiresOn: '2098-05-20' },
      { ...model('m3', 'passed', 'Chat'), retiresOn: '2020-05-20' },
    ])
    const { wrapper, router } = await mountView('/providers?tab=models')
    await chooseFilter(wrapper, 'status', 'retiring')
    await flushPromises()

    expect(router.currentRoute.value.query).toEqual({ tab: 'models', status: 'retiring' })
    expect(rows(wrapper)).toBe(2)
    expect(wrapper.text()).toContain('Retires 20 May 2098')
    expect(wrapper.text()).toContain('Retirement date passed 20 May 2020')

    await wrapper.findAll('[role=tab]')[0]!.trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({})
    expect(rows(wrapper)).toBe(2)
  })

  it('shows that it loads until both lists are there, never an empty list of models', async () => {
    let answer!: (models: Model[]) => void
    listModels.mockReturnValueOnce(new Promise((resolve) => (answer = resolve)))
    const { wrapper } = await mountView('/providers?tab=models')
    expect(wrapper.get('[role=status]').text()).toContain('Loading')
    expect(wrapper.text()).not.toContain('No models yet')

    answer([model('m1', 'eu/chat', 'Chat')])
    await flushPromises()
    expect(rows(wrapper)).toBe(1)
  })

  it('opens Discover models from the Models tab, for all providers', async () => {
    const { wrapper } = await mountView('/providers?tab=models')
    const dialog = wrapper.getComponent({ name: 'DiscoverModelsDialog' })
    expect(dialog.props('open')).toBe(false)
    await wrapper.findAll('button').find((b) => b.text().includes('Discover models'))!.trigger('click')
    expect(dialog.props('open')).toBe(true)
    expect((dialog.props('providers') as Provider[]).map((p) => p.name)).toEqual(['eu', 'claude'])

    await wrapper.findAll('[role=tab]')[0]!.trigger('click')
    await flushPromises()
    expect(wrapper.findAll('button').some((b) => b.text().includes('Discover models'))).toBe(false)
  })
})
