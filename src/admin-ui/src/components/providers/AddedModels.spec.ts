import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { Model, Route, RouteTarget } from '@/api/types'
import { useModelsStore } from '@/stores/models'
import { button } from '@/test/helpers'
import { inlineOverlay } from '@/test/fixtures'
import AddedModels from './AddedModels.vue'

const listModels = vi.fn()
const setEnabled = vi.fn()
const addPrice = vi.fn()
const listRoutes = vi.fn()
const updateRoute = vi.fn()

vi.mock('@/api', () => ({
  api: {
    models: { list: () => listModels(), setEnabled: (...a: unknown[]) => setEnabled(...a), addPrice: (...a: unknown[]) => addPrice(...a) },
    routes: { list: () => listRoutes(), update: (...a: unknown[]) => updateRoute(...a) },
  },
}))

const price = { inputPerMillionUsd: 2, cachedInputPerMillionUsd: 2, outputPerMillionUsd: 8, effectiveFrom: '2026-01-01T00:00:00Z' }
const model = (id: string, overrides: Partial<Model> = {}) =>
  ({ id, name: id, publicName: id, providerId: 'p1', providerName: 'eu', kind: 'Chat', isEnabled: true, features: [], currentPrice: price, ...overrides }) as unknown as Model
const target = (modelId: string, priority: number): RouteTarget => ({ modelId, modelName: modelId, providerName: 'eu', residency: 'Eu', priority, weight: 1, problem: null })
const route = (id: string, overrides: Partial<Route> = {}): Route => ({ id, name: id, description: 'kept', kind: 'Chat', isEnabled: true, targets: [], ...overrides }) as Route

async function mountStep(items: Model[], ids = items.map((m) => m.id)) {
  const pinia = createPinia()
  setActivePinia(pinia)
  listModels.mockResolvedValue(items)
  await useModelsStore().load()
  const wrapper = mount(AddedModels, { props: { ids }, global: { plugins: [pinia], stubs: { UiDialog: inlineOverlay } } })
  await flushPromises()
  return wrapper
}

describe('AddedModels', () => {
  beforeEach(() => {
    for (const f of [listModels, setEnabled, addPrice, listRoutes, updateRoute]) f.mockReset()
    listRoutes.mockResolvedValue([])
  })

  it('says that the cost of a model without a price is not counted, before it is switched on, and switches it on', async () => {
    const wrapper = await mountStep([model('free', { currentPrice: null, isEnabled: false })])
    expect(wrapper.text()).toContain('Switched off')
    expect(wrapper.text()).toContain('the cost of its requests is not counted')

    setEnabled.mockResolvedValue({})
    listModels.mockResolvedValue([model('free', { currentPrice: null })])
    await button(wrapper, 'Switch on').trigger('click')
    await flushPromises()

    expect(setEnabled).toHaveBeenCalledWith('free', true)
    expect(wrapper.text()).toContain('Switched on')
  })

  it('sets a price, after which the notice is gone', async () => {
    const wrapper = await mountStep([model('m', { currentPrice: null })])
    await button(wrapper, 'Set price').trigger('click')
    await wrapper.get('#price-input').setValue('2')
    await wrapper.get('#price-cached').setValue('2')
    await wrapper.get('#price-output').setValue('8')
    addPrice.mockResolvedValue(price)
    listModels.mockResolvedValue([model('m')])
    await wrapper.get('#price-form').trigger('submit')
    await flushPromises()

    expect(addPrice).toHaveBeenCalledWith('m', expect.objectContaining({ inputPerMillionUsd: 2, outputPerMillionUsd: 8 }))
    expect(wrapper.text()).not.toContain('not counted')
    expect(wrapper.text()).toContain('Price:')
  })

  it('adds the model last to a route of the same kind, on top of what the route has now', async () => {
    listRoutes.mockResolvedValueOnce([route('chat', { targets: [target('old', 0)] }), route('has-it', { targets: [target('m', 0)] }), route('embed', { kind: 'Embedding' })])
    const wrapper = await mountStep([model('m')])
    const select = wrapper.get('select')
    expect(select.findAll('option').map((o) => o.text())).toEqual(['Choose a route', 'chat'])
    expect(wrapper.text()).toContain('or through has-it')
    expect(button(wrapper, 'Add as last fallback').attributes('aria-disabled')).toBe('true')

    // Someone added a target since the page read the routes.
    const now = route('chat', { targets: [target('old', 0), target('newer', 3)] })
    listRoutes.mockResolvedValue([now])
    updateRoute.mockImplementation(async (_id: string, body: { targets: { modelId: string; priority: number }[] }) => ({ ...now, targets: body.targets.map((t) => target(t.modelId, t.priority)) }))
    await select.setValue('chat')
    await button(wrapper, 'Add as last fallback').trigger('click')
    await flushPromises()

    expect(updateRoute).toHaveBeenCalledWith('chat', {
      name: 'chat', description: 'kept', kind: 'Chat', isEnabled: true,
      targets: [{ modelId: 'old', priority: 0, weight: 1 }, { modelId: 'newer', priority: 3, weight: 1 }, { modelId: 'm', priority: 4, weight: 1 }],
    })
    expect(wrapper.text()).toContain('or through chat')
  })
})
