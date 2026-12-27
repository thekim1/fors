import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { ApiError } from '@/api/client'
import type { Model, ReplaceModelRequest, ReplaceModelResult } from '@/api/types'
import { inlineOverlay } from '@/test/fixtures'
import CheckField from '../ui/CheckField.vue'
import ReplaceModelDialog from './ReplaceModelDialog.vue'

const replace = vi.fn<(id: string, body: ReplaceModelRequest) => Promise<ReplaceModelResult>>()
const model = (id: string, overrides: Partial<Model> = {}) => ({ id, publicName: id, providerId: 'p1', providerName: 'openai', kind: 'Chat', isEnabled: true, ...overrides }) as Model

vi.mock('@/api', () => ({ api: { models: { replace: (id: string, body: ReplaceModelRequest) => replace(id, body) } } }))
vi.mock('@/stores/models', () => ({
  useModelsStore: () => ({ items: [model('old'), model('new'), model('newer'), model('off', { isEnabled: false }), model('embed', { kind: 'Embedding' }), model('drained', { providerId: 'p2' }), model('providerOff', { providerId: 'p3' })] }),
}))
vi.mock('@/stores/providers', () => ({
  useProvidersStore: () => ({ loaded: true, items: [{ id: 'p1', isEnabled: true, isDrained: false }, { id: 'p2', isEnabled: true, isDrained: true }, { id: 'p3', isEnabled: false, isDrained: false }] }),
}))

/** Answers as the server does: the same items for the preview and the change; `updated` follows the choice. */
const answer = (body: ReplaceModelRequest): ReplaceModelResult => ({
  routes: [{ id: 'r', name: 'fors/chat' }],
  routingRules: [{ id: 'u', name: 'Premium' }],
  keys: [
    { id: 'k1', name: 'E-archive', team: 'Records', limit: 'Model', updated: !!body.updateKeys },
    { id: 'k2', name: 'Journal', team: 'Care', limit: 'Residency', updated: false },
  ],
})

const mountDialog = () =>
  mount(ReplaceModelDialog, { props: { open: true, model: { id: 'old', publicName: 'old', kind: 'Chat' } }, global: { stubs: { UiDialog: inlineOverlay } } })
const button = (wrapper: ReturnType<typeof mountDialog>, text: string) => wrapper.findAll('button').find((b) => b.text() === text)!
const links = (wrapper: ReturnType<typeof mountDialog>) => wrapper.findAll('[data-test="changes"] a').map((a) => a.attributes('href'))

async function choose(wrapper: ReturnType<typeof mountDialog>, id: string) {
  await wrapper.get('select').setValue(id)
  await flushPromises()
}

describe('ReplaceModelDialog', () => {
  beforeEach(() => {
    replace.mockReset()
    replace.mockImplementation(async (_, body) => answer(body))
  })

  it('offers enabled models of the same kind whose provider is in use, and nothing to confirm before the preview', async () => {
    const wrapper = mountDialog()
    expect(wrapper.findAll('option').map((o) => o.text())).toEqual(['Choose a model', 'new (openai)', 'newer (openai)'])
    expect(button(wrapper, 'Replace model').attributes('aria-disabled')).toBe('true')
    await button(wrapper, 'Replace model').trigger('click')
    expect(replace).not.toHaveBeenCalled()
  })

  it('previews without changing anything, then lists the same items as the result', async () => {
    const wrapper = mountDialog()
    await choose(wrapper, 'new')
    expect(replace.mock.calls).toEqual([['old', { replacementId: 'new', dryRun: true }]])
    const previewed = links(wrapper)
    expect(previewed).toEqual(['/routes/fors%2Fchat', '/routing-rules/u', '/keys?key=k1', '/keys?key=k2'])
    expect(wrapper.text()).toContain('its data residency')

    await button(wrapper, 'Replace model').trigger('click')
    await flushPromises()
    expect(replace).toHaveBeenLastCalledWith('old', { replacementId: 'new', updateKeys: false }) // off by default
    expect(wrapper.text()).toContain('old is replaced')
    expect(wrapper.text()).toContain('1 key may use old but not new')
    expect(links(wrapper)).toEqual(previewed)

    expect(wrapper.emitted('replaced')).toBeUndefined() // the result is read first
    await button(wrapper, 'Close').trigger('click')
    expect(wrapper.emitted('replaced')).toHaveLength(1)
  })

  it('lets the limited keys use the new model when asked to', async () => {
    const wrapper = mountDialog()
    await choose(wrapper, 'new')
    await wrapper.findComponent(CheckField).get('input').setValue(true)
    await button(wrapper, 'Replace model').trigger('click')
    await flushPromises()

    expect(replace).toHaveBeenLastCalledWith('old', { replacementId: 'new', updateKeys: true })
    expect(wrapper.text()).toContain('1 key can now use new')
  })

  it('shows only the preview of the model chosen last', async () => {
    const pending: Record<string, (r: ReplaceModelResult) => void> = {}
    replace.mockImplementation((_, body) => new Promise((resolve) => (pending[body.replacementId] = resolve)))
    const wrapper = mountDialog()
    await choose(wrapper, 'new')
    await choose(wrapper, 'newer')
    const only = (name: string): ReplaceModelResult => ({ routes: [{ id: name, name }], routingRules: [], keys: [] })
    pending.newer!(only('of-newer'))
    pending.new!(only('of-new'))
    await flushPromises()

    expect(links(wrapper)).toEqual(['/routes/of-newer'])
  })

  it('cannot go on when the server refuses the model', async () => {
    replace.mockRejectedValue(new ApiError(400, 'POST', { title: 'One or more validation errors occurred.', errors: { replacementId: ['The replacement must be enabled.'] } }))
    const wrapper = mountDialog()
    await choose(wrapper, 'new')

    expect(wrapper.text()).toContain('The replacement must be enabled.')
    expect(button(wrapper, 'Replace model').attributes('aria-disabled')).toBe('true')
  })
})
