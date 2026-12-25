import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ApiError } from '@/api/client'
import type { DiscoveredModel, Model, Provider, UnlistedModel } from '@/api/types'
import { inlineOverlay } from '@/test/fixtures'
import DiscoverModelsDialog from './DiscoverModelsDialog.vue'

const discoverModels = vi.fn()
const unlistedList = vi.fn()
const setEnabled = vi.fn()
const replace = vi.fn()
const acknowledgeUnlisted = vi.fn()
const create = vi.fn()
const update = vi.fn()
const addPrice = vi.fn()
const items: Model[] = []
const added = { props: ['ids'], template: '<p data-test="next">{{ ids.join() }}</p>' }

vi.mock('@/api', () => ({
  api: {
    providers: { discoverModels: (...a: unknown[]) => discoverModels(...a) },
    models: {
      unlisted: (...a: unknown[]) => unlistedList(...a),
      setEnabled: (...a: unknown[]) => setEnabled(...a),
      replace: (...a: unknown[]) => replace(...a),
      acknowledgeUnlisted: (...a: unknown[]) => acknowledgeUnlisted(...a),
    },
  },
}))
vi.mock('@/stores/models', () => ({
  useModelsStore: () => ({
    items,
    load: async () => undefined,
    create: (...a: unknown[]) => create(...a),
    update: (...a: unknown[]) => update(...a),
    addPrice: (...a: unknown[]) => addPrice(...a),
  }),
}))

const provider = { id: 'p1', name: 'ai-foundry', type: 'AzureAIFoundry', residency: 'Eu' } as unknown as Provider

const discovered = (overrides: Partial<DiscoveredModel>): DiscoveredModel => ({
  id: 'Cohere-rerank-v5-fast',
  displayName: 'Cohere-rerank-v5-fast, version 1',
  kind: 'Rerank',
  parameterProfile: 'Standard',
  contextWindow: null,
  features: [],
  price: null,
  alreadyAdded: false,
  priceSource: null,
  description: null,
  baseModel: 'Cohere-rerank-v5-fast',
  publisher: 'Cohere',
  residency: 'Eu',
  upstreamModel: null,
  retiresOn: null,
  ...overrides,
})

/** Opened after mounting, as the provider drawer does: opening starts discovery. */
async function mountDialog(of: Provider = provider) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const wrapper = mount(DiscoverModelsDialog, { props: { open: false, provider: of }, global: { plugins: [pinia], stubs: { UiDialog: inlineOverlay, AddedModels: added } } })
  await wrapper.setProps({ open: true })
  await flushPromises()
  return wrapper
}

const button = (wrapper: Awaited<ReturnType<typeof mountDialog>>, text: string) => wrapper.findAll('button').find((b) => b.text().startsWith(text))!

describe('DiscoverModelsDialog', () => {
  // The list once scrolled inside the scrolling dialog: in a low window it was squeezed to nothing over an empty dialog.
  it('has one scrolling area, and the list is not one of its own', async () => {
    discoverModels.mockResolvedValue({ models: [discovered({})], unlisted: [] })
    const wrapper = await mountDialog()
    expect(wrapper.getComponent(inlineOverlay).attributes()).toHaveProperty('fill')
    const list = wrapper.get('ul:has([id^=discover-])')
    expect(list.classes().filter((c) => /^(max-h-|overflow-)/.test(c))).toEqual([])
    expect(list.classes()).toContain('shrink-0')
  })
})

describe('DiscoverModelsDialog on Azure AI Foundry', () => {
  beforeEach(() => {
    items.length = 0
    discoverModels.mockReset()
    create.mockReset()
    update.mockReset()
    create.mockResolvedValue({})
    update.mockResolvedValue({})
  })

  it('adds a reranker with the kind, publisher and residency discovery suggests', async () => {
    discoverModels.mockResolvedValue({ models: [discovered({}), discovered({ id: 'gpt-4.1', kind: 'Chat', baseModel: 'gpt-4.1', publisher: 'OpenAI', residency: null })], unlisted: [] })
    const wrapper = await mountDialog()
    expect(wrapper.text()).toContain('EU (from the deployment type)')

    await wrapper.find('input[aria-label="Select Cohere-rerank-v5-fast"]').setValue(true)
    await wrapper.find('input[aria-label="Select gpt-4.1"]').setValue(true)
    await button(wrapper, 'Add 2 selected').trigger('click')
    await flushPromises()

    expect(create).toHaveBeenCalledWith(expect.objectContaining({ name: 'Cohere-rerank-v5-fast', kind: 'Rerank', publisher: 'Cohere', residency: 'Eu' }))
    const chat = create.mock.calls.map((c) => c[0]).find((b) => b.name === 'gpt-4.1')
    expect(chat).toMatchObject({ kind: 'Chat', publisher: 'OpenAI' })
    expect(chat).not.toHaveProperty('residency') // a regional deployment: the provider's
  })

  it('says what the lists of Amazon Bedrock and Vertex AI mean', async () => {
    discoverModels.mockResolvedValue({ models: [discovered({ id: 'global.anthropic.claude-opus-5-5', kind: 'Chat', baseModel: null, publisher: null, residency: 'External' })], unlisted: [] })
    const bedrock = await mountDialog({ ...provider, type: 'AmazonBedrock' } as Provider)
    expect(bedrock.text()).toContain('External (from the inference profile)')
    expect(bedrock.text()).toContain('one that starts with global. may run in any region')
    expect(bedrock.text()).not.toContain('Foundry')

    discoverModels.mockResolvedValue({ models: [discovered({ id: 'claude-opus-5-5', kind: 'Chat', baseModel: null, publisher: null, residency: null })], unlisted: [] })
    const vertex = await mountDialog({ ...provider, type: 'VertexAI' } as Provider)
    expect(vertex.text()).toContain('Turn on Claude in Google Cloud’s Model Garden first')
  })

  it('says when a model retires, and adds it with the date the provider publishes', async () => {
    items.push({ id: 'm9', providerId: 'p1', upstreamModel: 'own', name: 'own', baseModel: null, features: [], currentPrice: null, contextWindow: 1, description: 'x', publisher: 'x', isEnabled: true, retiresOn: '2098-01-02' } as unknown as Model)
    const saved = discovered({ id: 'own', alreadyAdded: true, retiresOn: '2098-05-20', baseModel: null })
    discoverModels.mockResolvedValue({ models: [discovered({ id: 'old', retiresOn: '2098-05-20' }), discovered({ id: 'new' }), saved], unlisted: [] })
    const wrapper = await mountDialog()
    expect(wrapper.findAll('li').map((li) => li.text().match(/Retires \S+ \S+ \S+?(?=\D|$)/)?.[0])).toEqual([undefined, 'Retires 20 May 2098', 'Retires 2 Jan 2098']) // new, old, own (the admin's date)

    await wrapper.find('input[aria-label="Select old"]').setValue(true)
    await wrapper.find('input[aria-label="Select new"]').setValue(true)
    await button(wrapper, 'Add 2 selected').trigger('click')
    await flushPromises()

    const added = Object.fromEntries(create.mock.calls.map((c) => [c[0].name, c[0].providerRetiresOn]))
    expect(added).toEqual({ old: '2098-05-20', new: undefined })
  })

  it('updates a saved model from the provider without losing the residency and authentication the admin set', async () => {
    items.push({
      id: 'm1', providerId: 'p1', providerName: 'ai-foundry', name: 'Cohere-rerank-v5-fast', upstreamModel: 'Cohere-rerank-v5-fast', kind: 'Rerank',
      parameterProfile: 'Standard', contextWindow: null, isEnabled: true, features: [], currentPrice: null, description: null, baseModel: null,
      residency: 'External', residencyOverride: 'External', publisher: null, requestBaseUrl: null, requestAuthMode: 'Bearer', rerankBaseUrl: null,
    } as unknown as Model)
    discoverModels.mockResolvedValue({ models: [discovered({ alreadyAdded: true })], unlisted: [] })
    const wrapper = await mountDialog()
    expect(wrapper.text()).toContain('Publisher: Cohere')

    await button(wrapper, 'Update').trigger('click')
    await flushPromises()

    expect(update).toHaveBeenCalledWith('m1', expect.objectContaining({ publisher: 'Cohere', residency: 'External', requestAuthMode: 'Bearer' }))
  })

  it('shows the models the provider no longer lists and disables or replaces one', async () => {
    const model = (id: string, overrides: Partial<Model> = {}) =>
      ({ id, providerId: 'p1', providerName: 'ai-foundry', name: id, publicName: id, upstreamModel: id, kind: 'Chat', isEnabled: true, features: [], ...overrides }) as unknown as Model
    items.push(model('gpt-old'), model('gpt-new'), model('embed', { kind: 'Embedding' }), model('gone-too', { unlistedSince: '2026-12-18T02:00:00Z' }))
    const gone: UnlistedModel = {
      id: 'gpt-old', name: 'gpt-old', publicName: 'gpt-old', providerId: 'p1', providerName: 'ai-foundry', upstreamModel: 'gpt-old', kind: 'Chat',
      isEnabled: true, unlistedSince: '2026-12-18T02:00:00Z', acknowledged: false, severity: 'Critical',
      routes: [{ id: 'r1', name: 'chat-default', isEnabled: true, hasWorkingTarget: false }], routingRules: [], keys: 2, requests7d: 40,
    }
    discoverModels.mockResolvedValue({ models: [discovered({ id: 'gpt-new', kind: 'Chat', alreadyAdded: true })], unlisted: [gone] })
    unlistedList.mockResolvedValue([{ ...gone, isEnabled: false }])
    setEnabled.mockResolvedValue({})
    replace.mockResolvedValue({ routes: [{ id: 'r1', name: 'chat-default' }], routingRules: [], keys: [] })
    const wrapper = await mountDialog()

    expect(wrapper.text()).toContain('No longer offered')
    expect(wrapper.text()).toContain('Requests fail')
    expect(wrapper.text()).toContain('chat-default (no working target)')
    expect(wrapper.text()).toContain('Named by 2 keys')

    await button(wrapper, 'Disable').trigger('click')
    await flushPromises()
    expect(setEnabled).toHaveBeenCalledWith('gpt-old', false)
    expect(unlistedList).toHaveBeenCalled()

    await button(wrapper, 'Replace').trigger('click')
    // Only enabled models of the same kind that their provider still lists.
    const label = wrapper.findAll('label').find((l) => l.text() === 'Replace gpt-old with')!
    const select = wrapper.find(`select#${label.attributes('for')}`)
    expect(select.findAll('option').map((o) => o.text())).toEqual(['Choose a model', 'gpt-new (ai-foundry)'])
    await select.setValue('gpt-new')
    await flushPromises()
    await button(wrapper, 'Replace model').trigger('click')
    await flushPromises()
    expect(replace).toHaveBeenLastCalledWith('gpt-old', { replacementId: 'gpt-new', updateKeys: false })
    expect(wrapper.text()).toContain('gpt-old is replaced')
  })

  const saved = (overrides: Partial<Model> = {}): Model => ({
    id: 'm1', providerId: 'p1', providerName: 'ai-foundry', name: 'gpt-4.1', publicName: 'gpt-4.1', upstreamModel: 'gpt-4.1', kind: 'Chat',
    parameterProfile: 'Standard', contextWindow: 8000, maxOutputTokens: 4096, isEnabled: true, features: [], currentPrice: null, description: null,
    baseModel: null, residency: 'Eu', residencyOverride: null, publisher: null, requestBaseUrl: null, requestAuthMode: null, rerankBaseUrl: null, ...overrides,
  }) as unknown as Model

  it('keeps the output limit of a saved model, both when it is edited in the list and when it is updated from the provider', async () => {
    items.push(saved())
    discoverModels.mockResolvedValue({ models: [discovered({ id: 'gpt-4.1', kind: 'Chat', alreadyAdded: true, baseModel: null, publisher: 'OpenAI' })], unlisted: [] })
    const wrapper = await mountDialog()

    await button(wrapper, 'Update').trigger('click')
    await flushPromises()
    await wrapper.get('button[aria-expanded]').trigger('click')
    await button(wrapper, 'Save changes').trigger('click')
    await flushPromises()

    expect(update.mock.calls.map((c) => c[1].maxOutputTokens)).toEqual([4096, 4096])
  })

  it('adds the other models and asks once about the names another provider has', async () => {
    const taken = (name: string) =>
      new ApiError(409, 'POST', { code: 'model_name_shared', name, existing: `openai/${name}`, added: `ai-foundry/${name}`, routingRules: ['Premium'], keys: 1 })
    create.mockImplementation(async (body: { name: string; confirmSharedName?: boolean }) => {
      if (body.name !== 'free' && !body.confirmSharedName) throw taken(body.name)
      return {}
    })
    discoverModels.mockResolvedValue({ models: ['gpt-4.1', 'free', 'gpt-4o'].map((id) => discovered({ id, kind: 'Chat' })), unlisted: [] })
    const wrapper = await mountDialog()
    for (const id of ['gpt-4.1', 'free', 'gpt-4o']) await wrapper.find(`input[aria-label="Select ${id}"]`).setValue(true)

    await button(wrapper, 'Add 3 selected').trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('Added 1 model.')
    expect(wrapper.text()).toContain('Other providers already have 2 of these names')
    expect(wrapper.text()).toContain('openai/gpt-4o')
    expect(wrapper.text()).toContain('1 routing rule and 2 keys will name the provider')

    await button(wrapper, 'Use the name anyway').trigger('click')
    await flushPromises()

    expect(create.mock.calls.filter((c) => c[0].confirmSharedName).map((c) => c[0].name)).toEqual(['gpt-4.1', 'gpt-4o'])
    expect(wrapper.text()).toContain('Added 3 models.')
    expect(wrapper.text()).not.toContain('Use the name anyway')
  })

  const priced = { inputPerMillionUsd: 2, cachedInputPerMillionUsd: 1, outputPerMillionUsd: 8 } as DiscoveredModel['price']
  const select = (wrapper: Awaited<ReturnType<typeof mountDialog>>, id: string) => wrapper.find(`input[aria-label="Select ${id}"]`).setValue(true)
  const row = (wrapper: Awaited<ReturnType<typeof mountDialog>>, id: string) => wrapper.findAll('li').find((li) => li.text().startsWith(id))!
  const startsOn = (wrapper: Awaited<ReturnType<typeof mountDialog>>, id: string) =>
    row(wrapper, id).findAll('label').find((l) => l.text().startsWith('Switched on when added'))!.get<HTMLInputElement>('input')

  it('adds a model with a price switched on and one without switched off, says so first, and lets the admin choose', async () => {
    create.mockImplementation(async (body: { name: string }) => ({ id: `id-${body.name}` }))
    discoverModels.mockResolvedValue({ models: [discovered({ id: 'priced', price: priced }), discovered({ id: 'bare' }), discovered({ id: 'chosen-on' }), discovered({ id: 'chosen-off', price: priced })], unlisted: [] })
    const wrapper = await mountDialog()
    for (const id of ['priced', 'bare', 'chosen-on', 'chosen-off']) await select(wrapper, id)

    expect(startsOn(wrapper, 'priced').element.checked).toBe(true)
    expect(startsOn(wrapper, 'bare').element.checked).toBe(false)
    expect(row(wrapper, 'bare').text()).toContain('the cost of its requests is not counted')
    expect(row(wrapper, 'priced').text()).not.toContain('not counted')
    expect(wrapper.text()).toContain('2 of 4 will be added switched off.')
    await startsOn(wrapper, 'chosen-on').setValue(true)
    await startsOn(wrapper, 'chosen-off').setValue(false)

    await button(wrapper, 'Add 4 selected').trigger('click')
    await flushPromises()

    expect(Object.fromEntries(create.mock.calls.map((c) => [c[0].name, c[0].isEnabled]))).toEqual({ priced: true, bare: false, 'chosen-on': true, 'chosen-off': false })
    expect(wrapper.get('[data-test=next]').text().split(',').sort()).toEqual(['id-bare', 'id-chosen-off', 'id-chosen-on', 'id-priced'])
    expect(wrapper.find('input[type=search]').exists()).toBe(false)
  })

  it('follows a price the admin enters or empties before adding', async () => {
    discoverModels.mockResolvedValue({ models: [discovered({ id: 'bare', kind: 'Chat' }), discovered({ id: 'priced', kind: 'Chat', price: priced })], unlisted: [] })
    const wrapper = await mountDialog()
    const inputs = async (id: string, values: string[]) => {
      await row(wrapper, id).get('button[aria-expanded]').trigger('click')
      const fields = row(wrapper, id).findAll('input[inputmode=decimal]')
      for (const [i, value] of values.entries()) await fields[i]!.setValue(value)
    }
    await select(wrapper, 'bare')
    await select(wrapper, 'priced')
    await inputs('bare', ['2', '1', '8'])
    await inputs('priced', [])
    expect(row(wrapper, 'priced').text()).toContain('out per 1M') // opened, not changed
    await row(wrapper, 'priced').get('button[aria-expanded]').trigger('click')
    await inputs('priced', ['', '', ''])
    expect(startsOn(wrapper, 'bare').element.checked).toBe(true)
    expect(startsOn(wrapper, 'priced').element.checked).toBe(false)
    expect(row(wrapper, 'bare').text()).toContain('Price entered')
    expect(row(wrapper, 'priced').text()).toContain('No price')
    expect(row(wrapper, 'priced').text()).not.toContain('out per 1M')

    await button(wrapper, 'Add 2 selected').trigger('click')
    await flushPromises()
    const sent = Object.fromEntries(create.mock.calls.map((c) => [c[0].name, c[0]]))
    expect(sent.bare).toMatchObject({ isEnabled: true, price: { inputPerMillionUsd: 2, outputPerMillionUsd: 8 } })
    expect(sent.priced.isEnabled).toBe(false)
    expect(sent.priced).not.toHaveProperty('price')
  })

  it('shows the price per picture and keeps it when another price of the model is changed', async () => {
    const currentPrice = { inputPerMillionUsd: 0, cachedInputPerMillionUsd: 0, outputPerMillionUsd: 0, perImageUsd: 0.04, perMegapixelUsd: 0 }
    items.push({ id: 'm1', providerId: 'p1', name: 'flux', upstreamModel: 'flux', kind: 'Image', features: [], isEnabled: true, currentPrice } as unknown as Model)
    discoverModels.mockResolvedValue({ models: [discovered({ id: 'flux', kind: 'Image', alreadyAdded: true, publisher: null, baseModel: null })], unlisted: [] })
    const wrapper = await mountDialog()
    const field = (label: string) => wrapper.findAll('label').find((l) => l.text().startsWith(label))!
    const input = (label: string) => wrapper.get<HTMLInputElement>(`#${field(label).attributes('for')}`)
    await wrapper.get('button[aria-expanded]').trigger('click')
    expect(input('Image').element.value).toBe('0.04')

    await input('Image megapixel').setValue('0.02')
    await button(wrapper, 'Save changes').trigger('click')
    await flushPromises()
    expect(addPrice).toHaveBeenLastCalledWith('m1', expect.objectContaining({ perImageUsd: 0.04, perMegapixelUsd: 0.02 }))

    await input('Image').setValue('0.05')
    await button(wrapper, 'Save changes').trigger('click')
    await flushPromises()
    expect(addPrice).toHaveBeenLastCalledWith('m1', expect.objectContaining({ perImageUsd: 0.05 }))
  })

  it('adds a model with only a price per picture', async () => {
    discoverModels.mockResolvedValue({ models: [discovered({ id: 'flux', kind: 'Image', publisher: null, baseModel: null })], unlisted: [] })
    create.mockResolvedValue({ id: 'id-flux' })
    const wrapper = await mountDialog()
    await wrapper.get('button[aria-expanded]').trigger('click')
    const label = wrapper.findAll('label').find((l) => l.text().startsWith('Image'))!
    await wrapper.get(`#${label.attributes('for')}`).setValue('0.04')
    await select(wrapper, 'flux')
    await button(wrapper, 'Add 1 selected').trigger('click')
    await flushPromises()

    expect(create).toHaveBeenLastCalledWith(expect.objectContaining({ price: expect.objectContaining({ inputPerMillionUsd: 0, perImageUsd: 0.04 }) }))
  })

  it('asks for the provider when it is not given one, and drops the answer of a provider the admin has left', async () => {
    const answers: Record<string, (value: unknown) => void> = {}
    discoverModels.mockImplementation((id: string) => new Promise((resolve) => (answers[id] = resolve)))
    const pinia = createPinia()
    setActivePinia(pinia)
    const providers = [provider, { ...provider, id: 'p2', name: 'openai', type: 'OpenAI' }, { ...provider, id: 'p3', name: 'azure', type: 'AzureOpenAI' }] as Provider[]
    const wrapper = mount(DiscoverModelsDialog, { props: { open: false, providers }, global: { plugins: [pinia], stubs: { UiDialog: inlineOverlay, AddedModels: added } } })
    await wrapper.setProps({ open: true })
    await flushPromises()
    expect(discoverModels).not.toHaveBeenCalled()
    const choice = wrapper.get('#discover-provider')
    expect(choice.findAll('option').map((o) => o.text())).toEqual(['Choose a provider', 'ai-foundry', 'openai'])

    await choice.setValue('p1')
    await choice.setValue('p2')
    answers.p2!({ models: [discovered({ id: 'from-openai' })], unlisted: [] })
    await flushPromises()
    answers.p1!({ models: [discovered({ id: 'from-foundry' })], unlisted: [] })
    await flushPromises()
    expect(wrapper.text()).toContain('from-openai')
    expect(wrapper.text()).not.toContain('from-foundry')

    await select(wrapper, 'from-openai')
    await button(wrapper, 'Add 1 selected').trigger('click')
    await flushPromises()
    expect(create).toHaveBeenCalledWith(expect.objectContaining({ providerId: 'p2', name: 'from-openai' }))

    // Opened again, it starts over.
    await wrapper.setProps({ open: false })
    await wrapper.setProps({ open: true })
    await flushPromises()
    expect(wrapper.find('[data-test=next]').exists()).toBe(false)
    expect(wrapper.text()).not.toContain('Added 1 model')
  })
})

describe('DiscoverModelsDialog: finding, choosing and pricing models in the list', () => {
  type Wrapper = Awaited<ReturnType<typeof mountDialog>>
  const price = (input: number) => ({ inputPerMillionUsd: input, cachedInputPerMillionUsd: input, outputPerMillionUsd: input }) as DiscoveredModel['price']
  const names = (wrapper: Wrapper) => wrapper.findAll('li input[id^=discover-]').map((i) => i.attributes('id')!.replace('discover-', ''))
  const filterBy = (wrapper: Wrapper, label: string, value: string) =>
    wrapper.findAll('label').find((l) => l.text().startsWith(label) && l.find('select').exists())!.get('select').setValue(value)
  const row = (wrapper: Wrapper, id: string) => wrapper.findAll('li').find((li) => li.find(`[id="discover-${id}"]`).exists())!
  const edit = (wrapper: Wrapper, id: string) => row(wrapper, id).get('button[aria-expanded]').trigger('click')
  const field = (wrapper: Wrapper, id: string, label: string) =>
    row(wrapper, id).get<HTMLInputElement>(`#${row(wrapper, id).findAll('label').find((l) => l.text() === label)!.attributes('for')}`)

  beforeEach(() => {
    items.length = 0
    for (const mock of [discoverModels, create, update, addPrice]) mock.mockReset().mockResolvedValue({})
    discoverModels.mockResolvedValue({
      models: [
        discovered({ id: 'chat-10', kind: 'Chat', contextWindow: 1000, price: price(3), features: ['tools'] }),
        discovered({ id: 'chat-2', kind: 'Chat', contextWindow: 9000, price: price(1), features: ['vision', 'made-up'] }),
        discovered({ id: 'embed', kind: 'Embedding' }),
        discovered({ id: 'saved', kind: 'Chat', alreadyAdded: true, price: price(2) }),
      ],
      unlisted: [],
    })
  })

  it('finds models by name or capability, kind, capability and whether they are added', async () => {
    const wrapper = await mountDialog()
    expect(names(wrapper)).toEqual(['chat-2', 'chat-10', 'embed', 'saved'])

    const search = wrapper.get('#discover-search')
    await search.setValue('CHAT')
    expect(names(wrapper)).toEqual(['chat-2', 'chat-10'])
    await search.setValue('tool')
    expect(names(wrapper)).toEqual(['chat-10'])
    await search.setValue('nothing')
    expect(wrapper.text()).toContain('No models match your filters.')
    await search.setValue('')

    await filterBy(wrapper, 'Kind', 'Embedding')
    expect(names(wrapper)).toEqual(['embed'])
    await filterBy(wrapper, 'Kind', 'all')
    await filterBy(wrapper, 'Capability', 'made-up') // a tag the console does not know can be chosen too
    expect(names(wrapper)).toEqual(['chat-2'])
    await filterBy(wrapper, 'Capability', 'all')
    await filterBy(wrapper, 'Show', 'new')
    expect(names(wrapper)).toEqual(['chat-2', 'chat-10', 'embed'])
    await filterBy(wrapper, 'Show', 'added')
    expect(names(wrapper)).toEqual(['saved'])
  })

  it('sorts by context and price, with what is unknown last', async () => {
    const wrapper = await mountDialog()
    await filterBy(wrapper, 'Sort by', 'context')
    expect(names(wrapper)).toEqual(['chat-2', 'chat-10', 'embed', 'saved'])
    await filterBy(wrapper, 'Sort by', 'priceAsc')
    expect(names(wrapper)).toEqual(['chat-2', 'saved', 'chat-10', 'embed'])
    await filterBy(wrapper, 'Sort by', 'priceDesc')
    expect(names(wrapper)).toEqual(['chat-10', 'saved', 'chat-2', 'embed'])
  })

  it('selects all that are shown and not added, and keeps what was chosen before a filter hid it', async () => {
    const wrapper = await mountDialog()
    const all = () => wrapper.findAll('label').find((l) => l.text().startsWith('Select all shown'))!
    await row(wrapper, 'embed').get('#discover-embed').setValue(true)
    await filterBy(wrapper, 'Kind', 'Chat')
    expect(all().text()).toContain('(2 of 3 not yet added)')
    await all().get('input').setValue(true)
    await button(wrapper, 'Add 3 selected').trigger('click')
    await flushPromises()
    expect(create.mock.calls.map((c) => c[0].name)).toEqual(['chat-10', 'chat-2', 'embed'])
  })

  it('does not add anything while a price is wrong, and opens the model that has it', async () => {
    const wrapper = await mountDialog()
    await edit(wrapper, 'embed')
    await field(wrapper, 'embed', 'Input').setValue('abc')
    await edit(wrapper, 'embed')
    for (const id of ['chat-2', 'embed']) await row(wrapper, id).get(`#discover-${id}`).setValue(true)
    await button(wrapper, 'Add 2 selected').trigger('click')
    await flushPromises()
    expect(create).not.toHaveBeenCalled()
    expect(row(wrapper, 'embed').text()).toContain('Enter a price of 0 or more.')

    // An empty cached price is the input price.
    await field(wrapper, 'embed', 'Input').setValue('0,2')
    await field(wrapper, 'embed', 'Output').setValue('0')
    await button(wrapper, 'Add 2 selected').trigger('click')
    await flushPromises()
    expect(create).toHaveBeenLastCalledWith(expect.objectContaining({ name: 'embed', price: expect.objectContaining({ inputPerMillionUsd: 0.2, cachedInputPerMillionUsd: 0.2, outputPerMillionUsd: 0 }) }))
  })

  it('saves capabilities of a saved model, a price only when it changed, and none that follows the price list', async () => {
    const model = (overrides: Partial<Model>) =>
      items.splice(0, items.length, { id: 'm1', providerId: 'p1', name: 'saved', upstreamModel: 'saved', kind: 'Chat', features: ['tools'], isEnabled: true, currentPrice: price(2), ...overrides } as unknown as Model)
    model({})
    let wrapper = await mountDialog()
    await edit(wrapper, 'saved')
    await row(wrapper, 'saved').findAll('button').find((b) => b.text() === 'Vision')!.trigger('click')
    await button(wrapper, 'Save changes').trigger('click')
    await flushPromises()
    expect(update).toHaveBeenLastCalledWith('m1', expect.objectContaining({ features: ['tools', 'vision'] }))
    expect(addPrice).not.toHaveBeenCalled()
    expect(row(wrapper, 'saved').text()).toContain('Saved.')

    update.mockRejectedValueOnce(new ApiError(409, 'PUT', { detail: 'Someone else changed it.' }))
    await button(wrapper, 'Save changes').trigger('click')
    await flushPromises()
    expect(row(wrapper, 'saved').text()).toContain('Someone else changed it.')

    model({ priceMode: 'List' })
    wrapper = await mountDialog()
    await edit(wrapper, 'saved')
    expect(row(wrapper, 'saved').text()).toContain('The price follows the provider')
    expect(row(wrapper, 'saved').findAll('input[inputmode=decimal]')).toHaveLength(0)
  })

  it('says why the provider could not be listed and tries again', async () => {
    discoverModels.mockRejectedValueOnce(new ApiError(502, 'POST', { detail: 'The provider answered 401. Check the API key.' }))
    const wrapper = await mountDialog()
    expect(wrapper.text()).toContain('Check the API key.')
    await button(wrapper, 'Try again').trigger('click')
    await flushPromises()
    expect(wrapper.text()).toContain('4 models found')
  })
})
