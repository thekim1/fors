import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ApiError } from '@/api/client'
import type { Model, Provider } from '@/api/types'
import { impact, inlineOverlay, use } from '@/test/fixtures'
import { chooseMenuItem } from '@/test/helpers'
import CheckField from '../ui/CheckField.vue'
import ModelFormDrawer from './ModelFormDrawer.vue'
import SharedNameDialog from './SharedNameDialog.vue'

const create = vi.fn()
const update = vi.fn()
const remove = vi.fn()
const readImpact = vi.fn()

vi.mock('@/stores/models', () => ({
  useModelsStore: () => ({
    create: (...a: unknown[]) => create(...a),
    update: (...a: unknown[]) => update(...a),
    remove: (...a: unknown[]) => remove(...a),
    prices: async () => [],
  }),
}))
vi.mock('@/api', () => ({ api: { models: { impact: (...a: unknown[]) => readImpact(...a) } } }))
vi.mock('@/stores/ui', () => ({ useUiStore: () => ({ notify: vi.fn() }) }))

const foundry = {
  id: 'p1',
  name: 'ai-foundry',
  displayName: null,
  type: 'AzureAIFoundry',
  baseUrl: 'https://umea-res.services.ai.azure.com/api/projects/umea',
  authMode: 'ApiKeyHeader',
  residency: 'External',
  priceList: 'azure',
  autoUpdatePrices: true,
} as unknown as Provider

const compatible = { ...foundry, id: 'p2', name: 'vllm', type: 'OpenAICompatible', residency: 'OnPrem', priceList: null } as unknown as Provider

const reranker = {
  id: 'm1',
  providerId: 'p1',
  providerName: 'ai-foundry',
  residency: 'Eu',
  version: 1,
  name: 'Cohere-rerank-v5-fast',
  upstreamModel: 'Cohere-rerank-v5-fast',
  kind: 'Rerank',
  parameterProfile: 'Standard',
  contextWindow: null,
  isEnabled: true,
  features: [],
  currentPrice: null,
  publicName: 'Cohere-rerank-v5-fast',
  description: null,
  autoUpdatePrice: false,
  priceMode: 'Manual',
  priceListKey: null,
  baseModel: null,
  residencyOverride: 'Eu',
  publisher: 'Cohere',
  requestBaseUrl: null,
  requestAuthMode: null,
  rerankBaseUrl: 'https://umea-res.services.ai.azure.com/providers/cohere/v2',
  maxOutputTokens: null,
  unlistedSince: null,
  unlistedAcknowledged: false,
  retiresOn: null,
  retiresOnOverride: null,
  providerRetiresOn: null,
} satisfies Model

beforeEach(() => {
  readImpact.mockReset()
  readImpact.mockResolvedValue(impact())
})

function mountForm(model: Model | null, providers: Provider[] = [foundry, compatible]) {
  const pinia = createPinia()
  setActivePinia(pinia)
  return mount(ModelFormDrawer, {
    props: { open: true, model, providers },
    global: {
      plugins: [pinia],
      stubs: {
        UiDrawer: { template: '<div><slot /><slot name="footer" /></div>' },
        AddPriceDialog: true,
        UiDialog: inlineOverlay,
      },
    },
  })
}

const submit = async (wrapper: ReturnType<typeof mountForm>) => {
  await wrapper.find('form').trigger('submit')
  await flushPromises()
}

describe('ModelFormDrawer residency and request address', () => {
  beforeEach(() => {
    create.mockReset()
    update.mockReset()
    create.mockResolvedValue(reranker)
    update.mockResolvedValue(reranker)
  })

  it('shows a Foundry reranker’s own residency, publisher and where it is called', () => {
    const wrapper = mountForm(reranker)
    expect((wrapper.find('#model-residency').element as HTMLSelectElement).value).toBe('Eu')
    expect(wrapper.find('#model-residency').text()).toContain('Provider’s (External)')
    expect((wrapper.find('#model-publisher').element as HTMLInputElement).value).toBe('Cohere')
    expect(wrapper.find('#model-request-url').exists()).toBe(true)
    expect(wrapper.text()).toContain('Requests go to https://umea-res.services.ai.azure.com/providers/cohere/v2/rerank')
    expect(wrapper.find('#model-request-auth').text()).toContain('As the provider (API key header)')
  })

  it('saves the residency, publisher, request address and authentication the admin chose', async () => {
    const wrapper = mountForm(reranker)
    await wrapper.find('#model-residency').setValue('External')
    await wrapper.find('#model-request-url').setValue(' https://umea-res.services.ai.azure.com/providers/cohere/v2 ')
    await wrapper.find('#model-request-auth').setValue('Bearer')

    await submit(wrapper)

    expect(update).toHaveBeenCalledWith(
      'm1',
      expect.objectContaining({
        residency: 'External',
        publisher: 'Cohere',
        requestBaseUrl: 'https://umea-res.services.ai.azure.com/providers/cohere/v2',
        requestAuthMode: 'Bearer',
      }),
    )
  })

  it('sends null for the provider’s residency and authentication, so a PUT clears them', async () => {
    const wrapper = mountForm({ ...reranker, requestAuthMode: 'Bearer' })
    await wrapper.find('#model-residency').setValue('')
    await wrapper.find('#model-request-auth').setValue('')

    await submit(wrapper)

    expect(update).toHaveBeenCalledWith('m1', expect.objectContaining({ residency: null, requestAuthMode: null, requestBaseUrl: '' }))
  })

  it('says that the cost of a model without a price is not counted, until it has one', async () => {
    const notice = 'the cost of its requests is not counted'
    expect(mountForm(reranker).text()).toContain(notice)
    expect(mountForm({ ...reranker, currentPrice: { inputPerMillionUsd: 0, cachedInputPerMillionUsd: 0, outputPerMillionUsd: 0, effectiveFrom: '2026-01-01T00:00:00Z' } } as unknown as Model).text()).not.toContain(notice)

    const wrapper = mountForm(null)
    expect(wrapper.text()).toContain(notice)
    await wrapper.get('#model-price-input').setValue('0')
    expect(wrapper.text()).not.toContain(notice)
  })

  it('refuses a request address that is not absolute before sending', async () => {
    const wrapper = mountForm(reranker)
    await wrapper.find('#model-request-url').setValue('providers/cohere/v2')

    await submit(wrapper)

    expect(update).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Enter an absolute address')
  })

  it('warns when a saved Foundry reranker has no request address', () => {
    const wrapper = mountForm({ ...reranker, publisher: null, rerankBaseUrl: null })
    expect(wrapper.text()).toContain('has no request address, so it is not routed')
  })

  it('has no request address for a chat model and removes any left over', async () => {
    const wrapper = mountForm({ ...reranker, kind: 'Chat', residencyOverride: null, residency: 'External', rerankBaseUrl: null })
    expect(wrapper.find('#model-request-url').exists()).toBe(false)
    expect(wrapper.find('#model-publisher').exists()).toBe(true) // still a Foundry deployment

    await submit(wrapper)

    expect(update).toHaveBeenCalledWith('m1', expect.objectContaining({ kind: 'Chat', residency: null, requestBaseUrl: '', requestAuthMode: null }))
  })

  it('offers a residency for a model of any provider, but no publisher outside Foundry', async () => {
    const wrapper = mountForm(null, [compatible])
    expect(wrapper.find('#model-publisher').exists()).toBe(false)
    expect(wrapper.find('#model-residency').text()).toContain('Provider’s (On-prem)')
    await wrapper.find('#model-name').setValue('bge-reranker')
    await wrapper.find('#model-upstream').setValue('BAAI/bge-reranker-v2-m3')
    await wrapper.find('#model-kind').setValue('Rerank')
    await wrapper.find('#model-residency').setValue('Eu')
    expect(wrapper.find('#model-request-url').exists()).toBe(false) // an OpenAI-compatible reranker uses the provider's address

    await submit(wrapper)

    const body = create.mock.lastCall?.[0]
    expect(body).toMatchObject({ providerId: 'p2', kind: 'Rerank', residency: 'Eu', requestBaseUrl: '', requestAuthMode: null })
    expect(body).not.toHaveProperty('publisher')
  })
})

describe('ModelFormDrawer on Amazon Bedrock', () => {
  const bedrock = { ...foundry, id: 'p3', name: 'bedrock', type: 'AmazonBedrock', baseUrl: 'https://bedrock-runtime.eu-north-1.amazonaws.com', residency: 'Eu', priceList: 'amazon-bedrock' } as unknown as Provider

  it('asks which model an ARN stands for, and nothing for a name that says so', async () => {
    create.mockReset()
    create.mockResolvedValue(reranker)
    const wrapper = mountForm(null, [bedrock])
    await wrapper.find('#model-name').setValue('finance')
    await wrapper.find('#model-upstream').setValue('eu.anthropic.claude-opus-5-5')
    expect(wrapper.find('#model-base').exists()).toBe(false)

    await wrapper.find('#model-upstream').setValue('arn:aws:bedrock:eu-north-1:123456789012:application-inference-profile/ab12cd34')
    await wrapper.find('#model-base').setValue('anthropic.claude-opus-5-5')
    expect(wrapper.text()).toContain('The model behind the ARN')
    await submit(wrapper)

    expect(create.mock.lastCall?.[0]).toMatchObject({ providerId: 'p3', baseModel: 'anthropic.claude-opus-5-5' })
  })
})

describe('ModelFormDrawer output limit', () => {
  beforeEach(() => {
    update.mockReset()
    update.mockResolvedValue(reranker)
  })

  it('sends the output limit and refuses one larger than the context window', async () => {
    const wrapper = mountForm({ ...reranker, contextWindow: 8000, maxOutputTokens: 2000 })
    expect((wrapper.find('#model-max-output').element as HTMLInputElement).value).toBe('2000')
    await wrapper.find('#model-max-output').setValue('9000')
    await submit(wrapper)
    expect(update).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('The output limit cannot be larger than the context window.')

    await wrapper.find('#model-max-output').setValue('4000')
    await submit(wrapper)
    expect(update).toHaveBeenCalledWith('m1', expect.objectContaining({ contextWindow: 8000, maxOutputTokens: 4000 }))
  })

  it('sends null when the output limit is cleared, so a PUT removes it', async () => {
    const wrapper = mountForm({ ...reranker, maxOutputTokens: 2000 })
    await wrapper.find('#model-max-output').setValue('')
    await submit(wrapper)
    expect(update).toHaveBeenCalledWith('m1', expect.objectContaining({ maxOutputTokens: null }))
  })

  it('asks before it takes a name another provider has', async () => {
    update.mockRejectedValueOnce(
      new ApiError(409, 'POST', { code: 'model_name_shared', name: 'rerank', existing: 'vllm/rerank', added: 'ai-foundry/rerank', routingRules: [], keys: 0 }),
    )
    const wrapper = mountForm(reranker)
    await wrapper.find('#model-name').setValue('rerank')
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    const dialog = wrapper.getComponent(SharedNameDialog)
    expect(dialog.props('open')).toBe(true)
    expect(dialog.props('problems').map((p) => p.existing)).toEqual(['vllm/rerank'])
    expect(wrapper.emitted('update:open')).toBeUndefined()

    update.mockResolvedValue({})
    await dialog.props('action')()

    expect(update).toHaveBeenCalledTimes(2)
    expect(update).toHaveBeenLastCalledWith('m1', expect.objectContaining({ name: 'rerank', confirmSharedName: true }))
    expect(wrapper.emitted('update:open')).toEqual([[false]])
  })
})

describe('ModelFormDrawer retirement date', () => {
  beforeEach(() => {
    update.mockReset()
    update.mockResolvedValue(reranker)
  })

  it('says what the provider publishes, and sends nothing of its own until the admin does', async () => {
    const wrapper = mountForm({ ...reranker, retiresOn: '2031-05-20', retiresOnOverride: null, providerRetiresOn: '2031-05-20' })
    expect((wrapper.find('#model-retires-on').element as HTMLInputElement).value).toBe('')
    expect(wrapper.text()).toContain('ai-foundry says 20 May 2031, checked every night.')

    await submit(wrapper)
    expect(update).toHaveBeenCalledWith('m1', expect.objectContaining({ retiresOn: '' }))
  })

  it('uses the admin’s date, still says the provider’s, and an emptied field goes back to it', async () => {
    const wrapper = mountForm({ ...reranker, retiresOn: '2031-03-01', retiresOnOverride: '2031-03-01', providerRetiresOn: '2031-05-20' })
    expect((wrapper.find('#model-retires-on').element as HTMLInputElement).value).toBe('2031-03-01')
    expect(wrapper.text()).toContain('Your date is used. ai-foundry says 20 May 2031')

    await wrapper.find('#model-retires-on').setValue('2031-04-01')
    await submit(wrapper)
    expect(update).toHaveBeenLastCalledWith('m1', expect.objectContaining({ retiresOn: '2031-04-01' }))

    await wrapper.find('#model-retires-on').setValue('')
    await submit(wrapper)
    expect(update).toHaveBeenLastCalledWith('m1', expect.objectContaining({ retiresOn: '' }))
  })
})

describe('ModelFormDrawer asks before a change that something depends on', () => {
  const button = (wrapper: ReturnType<typeof mountForm>, text: string) => wrapper.findAll('button').find((b) => b.text() === text)
  const used = impact({
    routes: [use('fors/rerank', { stops: true }), use('fors/spread')],
    routingRules: [use('Premium', { id: 'r1' })],
    keys: [{ id: 'k1', name: 'E-archive', team: 'Records', onlyThese: true }],
    keyCount: 1,
    requests7d: 1200,
  })

  beforeEach(() => {
    update.mockReset()
    update.mockResolvedValue({})
    remove.mockReset()
    remove.mockResolvedValue(undefined)
  })

  async function open() {
    const wrapper = mountForm(reranker)
    await flushPromises()
    return wrapper
  }
  async function saveSwitchedOff(wrapper: ReturnType<typeof mountForm>) {
    await wrapper.findAllComponents(CheckField).find((c) => c.props('label') === 'Enabled')!.get('input').setValue(false)
    await wrapper.find('form').trigger('submit')
    await flushPromises()
  }

  it('shows what uses the model, with links', async () => {
    readImpact.mockResolvedValue(used)
    const section = (await open()).get('section[aria-labelledby="model-used-by"]')

    expect(section.text()).toContain('fors/rerank (opens in a new tab) (has no other working target)')
    expect(section.findAll('a').map((a) => a.attributes('href'))).toEqual(['/routes/fors%2Frerank', '/routes/fors%2Fspread', '/routing-rules/r1', '/keys?key=k1'])
  })

  it('says what stops before it is disabled, and saves only when confirmed', async () => {
    readImpact.mockResolvedValue(used)
    const wrapper = await open()
    await saveSwitchedOff(wrapper)

    expect(update).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Disable Cohere-rerank-v5-fast?')
    expect(wrapper.text()).toMatch(/Stops working: every request failsRoute\s*fors\/rerank/)

    await button(wrapper, 'Disable model')!.trigger('click')
    await flushPromises()
    expect(update).toHaveBeenCalledWith('m1', expect.objectContaining({ isEnabled: false }))
    expect(wrapper.emitted('update:open')).toEqual([[false]])
  })

  it('disables an unused model at once', async () => {
    const wrapper = await open()
    await saveSwitchedOff(wrapper)

    expect(update).toHaveBeenCalledExactlyOnceWith('m1', expect.objectContaining({ isEnabled: false }))
  })

  it('says so when it cannot check, and lets the admin go on', async () => {
    readImpact.mockRejectedValue(new ApiError(500, 'GET', null))
    const wrapper = await open()
    await saveSwitchedOff(wrapper)

    expect(update).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Couldn’t check what uses it')
    expect(button(wrapper, 'Disable model')).toBeDefined()
  })

  it('names what must be changed first instead of offering a delete or rename the server refuses', async () => {
    readImpact.mockResolvedValue(used)
    const wrapper = await open()
    await chooseMenuItem(wrapper, 'More actions for', 'Delete model…')
    await flushPromises()
    expect(wrapper.text()).toContain('Cohere-rerank-v5-fast is still used')
    expect(button(wrapper, 'Delete model')).toBeUndefined()
    await button(wrapper, 'Close')!.trigger('click')

    await wrapper.find('#model-name').setValue('another')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('is still used')
    expect(button(wrapper, 'Rename model')).toBeUndefined()
    expect([update.mock.calls, remove.mock.calls]).toEqual([[], []])
  })

  it('links to the routes in the way when the server refuses', async () => {
    update.mockRejectedValue(new ApiError(409, 'PUT', { code: 'in_use', detail: 'The model cannot be changed to another kind.', routes: [{ id: 'a', name: 'fors/rerank' }], routingRules: [] }))
    const wrapper = await open()
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(wrapper.get('[role=alert] a').attributes('href')).toBe('/routes/fors%2Frerank')
  })
})
