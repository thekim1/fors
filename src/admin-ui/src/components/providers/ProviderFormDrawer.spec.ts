import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ApiError } from '@/api/client'
import type { Provider } from '@/api/types'
import { impact, inlineOverlay, use } from '@/test/fixtures'
import { chooseMenuItem } from '@/test/helpers'
import ProviderFormDrawer from './ProviderFormDrawer.vue'

const create = vi.fn()
const update = vi.fn()
const remove = vi.fn()
const loadModels = vi.fn()
const setDrained = vi.fn()
const readImpact = vi.fn()

vi.mock('@/stores/providers', () => ({
  useProvidersStore: () => ({ update: (...a: unknown[]) => update(...a), create: (...a: unknown[]) => create(...a), setDrained: (...a: unknown[]) => setDrained(...a), remove: (...a: unknown[]) => remove(...a) }),
}))
vi.mock('@/api', () => ({ api: { providers: { impact: (...a: unknown[]) => readImpact(...a) } } }))
vi.mock('@/stores/models', () => ({ useModelsStore: () => ({ loaded: true, load: () => loadModels() }) }))

const saved: Provider = {
  id: 'p1',
  name: 'ai-foundry',
  displayName: null,
  type: 'AzureAIFoundry',
  baseUrl: 'https://example-swc.services.ai.azure.com/openai/v1',
  authMode: 'ApiKeyHeader',
  residency: 'Eu',
  capabilities: ['ChatCompletions', 'Streaming'],
  timeoutSeconds: 120,
  isEnabled: true,
  isDrained: false,
  deploymentCount: 0,
  autoUpdatePrices: true,
  priceList: null,
} as unknown as Provider

beforeEach(() => {
  readImpact.mockReset()
  readImpact.mockResolvedValue(impact())
})

function mountForm(provider: Provider | null = saved) {
  const pinia = createPinia()
  setActivePinia(pinia)
  return mount(ProviderFormDrawer, {
    props: { open: true, provider },
    global: {
      plugins: [pinia],
      stubs: {
        UiDrawer: { template: '<div><slot /><slot name="footer" /></div>' },
        DiscoverModelsDialog: { props: ['open'], template: '<div data-test="discover" :data-open="String(open)" />' },
        UiDialog: inlineOverlay,
      },
    },
  })
}

const discoverButton = (wrapper: ReturnType<typeof mountForm>) => wrapper.findAll('button').find((b) => b.text().includes('iscover models'))!

describe('ProviderFormDrawer discovery', () => {
  beforeEach(() => {
    update.mockReset()
  })

  it('opens discovery directly when nothing is unsaved', async () => {
    const wrapper = mountForm()
    expect(discoverButton(wrapper).text()).not.toContain('Save')

    await discoverButton(wrapper).trigger('click')

    expect(update).not.toHaveBeenCalled()
    expect(wrapper.find('[data-test="discover"]').attributes('data-open')).toBe('true')
  })

  it('saves a new URL and key before discovering, because discovery uses the saved provider', async () => {
    const projectUrl = 'https://myres.services.ai.azure.com/api/projects/proj'
    update.mockResolvedValue({ ...saved, baseUrl: 'https://myres.services.ai.azure.com/openai/v1' })
    const wrapper = mountForm()
    await wrapper.find('#prov-url').setValue(projectUrl)
    await wrapper.find('#prov-credential').setValue('secret')
    expect(discoverButton(wrapper).text()).toContain('Save and discover models')

    await discoverButton(wrapper).trigger('click')
    await flushPromises()

    expect(update).toHaveBeenCalledWith('p1', expect.objectContaining({ baseUrl: projectUrl, credential: 'secret' }))
    expect(wrapper.find('[data-test="discover"]').attributes('data-open')).toBe('true')
    expect(wrapper.emitted('update:open')).toBeUndefined()
  })

  it('does not discover when saving fails', async () => {
    update.mockImplementation(async () => {
      throw new ApiError(400, 'PUT', { detail: 'Check the highlighted fields.' })
    })
    const wrapper = mountForm()
    await wrapper.find('#prov-url').setValue('https://other.services.ai.azure.com/openai/v1')

    await discoverButton(wrapper).trigger('click')
    await flushPromises()

    expect(wrapper.find('[data-test="discover"]').attributes('data-open')).toBe('false')
  })
})

describe('ProviderFormDrawer stored credential', () => {
  const withCredential = { ...saved, hasCredential: true } as Provider
  const submit = (wrapper: ReturnType<typeof mountForm>) => wrapper.find('form').trigger('submit')

  beforeEach(() => {
    update.mockReset()
    update.mockResolvedValue(withCredential)
  })

  it('asks for the credential again when the address moves to another host', async () => {
    const wrapper = mountForm(withCredential)
    await wrapper.find('#prov-url').setValue('https://elsewhere.example/openai/v1')

    await submit(wrapper)
    await flushPromises()

    expect(update).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Enter the credential again')
  })

  it('keeps the stored credential for another path on the same host', async () => {
    const wrapper = mountForm(withCredential)
    await wrapper.find('#prov-url').setValue('https://example-swc.services.ai.azure.com/api/projects/p')

    await submit(wrapper)
    await flushPromises()

    expect(update).toHaveBeenCalledWith('p1', expect.not.objectContaining({ credential: expect.anything() }))
  })

  it('saves a new host together with a newly entered credential', async () => {
    const wrapper = mountForm(withCredential)
    await wrapper.find('#prov-url').setValue('https://elsewhere.example/openai/v1')
    await wrapper.find('#prov-credential').setValue('new-secret')

    await submit(wrapper)
    await flushPromises()

    expect(update).toHaveBeenCalledWith('p1', expect.objectContaining({ baseUrl: 'https://elsewhere.example/openai/v1', credential: 'new-secret' }))
  })
})

describe('ProviderFormDrawer endpoints', () => {
  beforeEach(() => {
    update.mockReset()
    update.mockResolvedValue(saved)
  })

  it('shows what a known provider type supports and sends no endpoints for it', async () => {
    const wrapper = mountForm()
    expect(wrapper.find('#prov-capabilities').exists()).toBe(false)
    expect(wrapper.text()).toContain('Supports Chat completions')

    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(update.mock.lastCall?.[1]).not.toHaveProperty('capabilities')
  })

  it('says that an OpenAI-compatible server needs an endpoint, and what a name may hold', async () => {
    const wrapper = mountForm({ ...saved, type: 'OpenAICompatible', capabilities: [] } as unknown as Provider)
    await wrapper.find('#prov-name').setValue('My provider')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.get('#prov-capabilities-error').text()).toContain('Choose at least one endpoint')
    expect(wrapper.get('#prov-capabilities').attributes('aria-describedby')).toBe('prov-capabilities-error')
    expect(wrapper.text()).toContain('start with a letter or a digit')
    expect(update).not.toHaveBeenCalled()
  })

  it('lets an OpenAI-compatible server choose its endpoints', async () => {
    const wrapper = mountForm({ ...saved, type: 'OpenAICompatible', capabilities: ['ChatCompletions', 'Streaming'] } as Provider)
    expect(wrapper.find('#prov-capabilities').exists()).toBe(true)
    expect(wrapper.text()).toContain('Endpoints this server offers')

    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(update.mock.lastCall?.[1]).toMatchObject({ capabilities: ['ChatCompletions', 'Streaming'] })
  })
})

describe('ProviderFormDrawer Riksbanken rate', () => {
  const riksbank = (wrapper: ReturnType<typeof mountForm>) =>
    wrapper.findAll('label').find((l) => l.text().includes("Riksbanken's daily rate"))

  beforeEach(() => {
    update.mockReset()
    update.mockResolvedValue(saved)
  })

  it('is offered only for GDM, off by default, and sent when turned on', async () => {
    const wrapper = mountForm({ ...saved, type: 'Gdm', baseUrl: 'https://ai.gdm.se/api/v1', riksbankExchangeRate: false } as Provider)
    const field = riksbank(wrapper)!
    expect((field.find('input').element as HTMLInputElement).checked).toBe(false)

    await field.find('input').setValue(true)
    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(update.mock.lastCall?.[1]).toMatchObject({ riksbankExchangeRate: true })
  })

  it('is neither shown nor sent for other provider types', async () => {
    const wrapper = mountForm()
    expect(riksbank(wrapper)).toBeUndefined()

    await wrapper.find('form').trigger('submit')
    await flushPromises()

    expect(update.mock.lastCall?.[1]).not.toHaveProperty('riksbankExchangeRate')
  })
})

describe('ProviderFormDrawer delete', () => {
  const button = (wrapper: ReturnType<typeof mountForm>, text: string) => wrapper.findAll('button').find((b) => b.text() === text)!

  beforeEach(() => {
    remove.mockReset()
    remove.mockResolvedValue(undefined)
    loadModels.mockReset()
  })

  it('deletes a provider without models on its own', async () => {
    const wrapper = mountForm()
    await chooseMenuItem(wrapper, 'More actions for', 'Delete provider…')
    await flushPromises()
    await button(wrapper, 'Delete provider').trigger('click')
    await flushPromises()

    expect(remove).toHaveBeenCalledWith('p1', false)
    expect(loadModels).not.toHaveBeenCalled()
  })

  it('deletes a provider together with its models and reloads the models', async () => {
    const wrapper = mountForm({ ...saved, deploymentCount: 3 })
    await chooseMenuItem(wrapper, 'More actions for', 'Delete provider…')
    await flushPromises()
    expect(wrapper.text()).toContain('Its 3 models and their prices are removed too.')

    await button(wrapper, 'Delete provider and 3 models').trigger('click')
    await flushPromises()

    expect(remove).toHaveBeenCalledWith('p1', true)
    expect(loadModels).toHaveBeenCalled()
    expect(wrapper.emitted('deleted')).toHaveLength(1)
  })

  it('shows why the models cannot be deleted', async () => {
    remove.mockImplementation(async () => {
      throw new ApiError(409, 'DELETE', { detail: "The provider's models are used in the routes fors/chat. Remove them from the routes first." })
    })
    const wrapper = mountForm({ ...saved, deploymentCount: 2 })
    await chooseMenuItem(wrapper, 'More actions for', 'Delete provider…')
    await flushPromises()
    await button(wrapper, 'Delete provider and 2 models').trigger('click')
    await flushPromises()

    expect(wrapper.text()).toContain('used in the routes fors/chat')
    expect(wrapper.emitted('deleted')).toBeUndefined()
  })

  it('says that clients must change when the provider gets another name', async () => {
    const wrapper = mountForm()
    expect(wrapper.find('[data-test="rename-note"]').exists()).toBe(false)

    await wrapper.find('#prov-name').setValue('foundry-se')

    expect(wrapper.get('[data-test="rename-note"]').text()).toContain('ai-foundry/<model> must change to foundry-se/<model>')
  })

  it('offers no delete while a route uses one of its models', async () => {
    readImpact.mockResolvedValue(impact({ routes: [use('fors/chat')] }))
    const wrapper = mountForm({ ...saved, deploymentCount: 2 })
    await chooseMenuItem(wrapper, 'More actions for', 'Delete provider…')
    await flushPromises()

    expect(wrapper.text()).toContain('ai-foundry is still used')
    expect(button(wrapper, 'Delete provider and 2 models')).toBeUndefined()
  })

  it('says what stops before traffic is drained', async () => {
    readImpact.mockResolvedValue(impact({ routes: [use('fors/chat', { stops: true })] }))
    const wrapper = mountForm()
    await wrapper.findAll('button').find((b) => b.text().endsWith('Drain provider'))!.trigger('click')
    await flushPromises()

    expect(wrapper.text()).toMatch(/Stops working: every request failsRoute\s*fors\/chat/)
    expect(setDrained).not.toHaveBeenCalled()
    await wrapper.get('[data-test="confirm"]').trigger('click')
    await flushPromises()
    expect(setDrained).toHaveBeenCalledWith('p1', true)
  })
})

describe('ProviderFormDrawer at Amazon and Google', () => {
  const value = (wrapper: ReturnType<typeof mountForm>, id: string) => (wrapper.find(`#${id}`).element as HTMLInputElement).value
  const disabled = (wrapper: ReturnType<typeof mountForm>) => wrapper.findAll('#prov-residency option').filter((o) => (o.element as HTMLOptionElement).disabled).map((o) => o.attributes('value'))

  async function mountNew(type: string) {
    const wrapper = mountForm(null)
    await wrapper.find('#prov-name').setValue('cloud')
    await wrapper.find('#prov-type').setValue(type)
    return wrapper
  }

  async function submit(wrapper: ReturnType<typeof mountForm>) {
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    return create.mock.lastCall?.[0]
  }

  beforeEach(() => {
    create.mockReset()
    create.mockResolvedValue(saved)
  })

  it('asks for the AWS region and works out the address and the residency', async () => {
    const wrapper = await mountNew('AmazonBedrock')
    expect(wrapper.findAll('#prov-auth option').map((o) => o.text())).toEqual(['Amazon Bedrock API key', 'AWS access key'])
    expect(wrapper.text()).toContain('A short-term key stops working')
    expect(disabled(wrapper)).toEqual(['OnPrem'])

    await wrapper.find('#prov-region').setValue('eu-north-1')
    expect(value(wrapper, 'prov-url')).toBe('https://bedrock-runtime.eu-north-1.amazonaws.com')
    expect(value(wrapper, 'prov-residency')).toBe('Eu')
    await wrapper.find('#prov-auth').setValue('AwsAccessKey')
    expect(wrapper.text()).toContain('ACCESS_KEY_ID:SECRET_ACCESS_KEY')
    await wrapper.find('#prov-credential').setValue('AKIAIOSFODNN7EXAMPLE:secret')

    expect(await submit(wrapper)).toMatchObject({
      type: 'AmazonBedrock', baseUrl: 'https://bedrock-runtime.eu-north-1.amazonaws.com', authMode: 'AwsAccessKey', residency: 'Eu', credential: 'AKIAIOSFODNN7EXAMPLE:secret',
    })
  })

  it('asks for the project and location of Vertex AI', async () => {
    const wrapper = await mountNew('VertexAI')
    expect(wrapper.find('#prov-auth').exists()).toBe(false) // there is one way only
    expect(wrapper.text()).toContain('JSON key file')
    expect(wrapper.text()).not.toContain('Disable models the provider no longer offers')

    await submit(wrapper)
    expect(create).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Enter the ID of the Google Cloud project.')

    await wrapper.find('#prov-project').setValue('my-project')
    await wrapper.find('#prov-location').setValue('eu')
    expect(await submit(wrapper)).toMatchObject({
      type: 'VertexAI', baseUrl: 'https://aiplatform.eu.rep.googleapis.com/v1/projects/my-project/locations/eu', authMode: 'GoogleServiceAccount', residency: 'Eu',
    })
  })

  it('knows the address of the Gemini API, which has no residency but External', async () => {
    const wrapper = await mountNew('Gemini')
    expect(disabled(wrapper)).toEqual(['OnPrem', 'Eu'])
    expect(wrapper.text()).toContain('Supports Chat completions, Embeddings, Image generation, with streaming.')
    expect(await submit(wrapper)).toMatchObject({ type: 'Gemini', baseUrl: 'https://generativelanguage.googleapis.com/v1beta/openai', authMode: 'Bearer', residency: 'External' })
  })

  it('shows the region and project of a saved provider and takes an address of another kind', async () => {
    const wrapper = mountForm({ ...saved, type: 'AmazonBedrock', baseUrl: 'https://bedrock-runtime.eu-west-1.amazonaws.com', authMode: 'Bearer' } as Provider)
    expect(value(wrapper, 'prov-region')).toBe('eu-west-1')
    await wrapper.find('#prov-url').setValue('https://proxy.example.se/bedrock')
    expect(value(wrapper, 'prov-region')).toBe('')
    expect(value(wrapper, 'prov-residency')).toBe('Eu')

    const vertex = mountForm({ ...saved, type: 'VertexAI', baseUrl: 'https://aiplatform.googleapis.com/v1/projects/p/locations/global', authMode: 'GoogleServiceAccount' } as Provider)
    expect([value(vertex, 'prov-project'), value(vertex, 'prov-location')]).toEqual(['p', 'global'])
  })

  it('has none of this for other types', () => {
    const wrapper = mountForm()
    for (const id of ['prov-region', 'prov-project', 'prov-location']) expect(wrapper.find(`#${id}`).exists()).toBe(false)
    expect(wrapper.findAll('#prov-auth option')).toHaveLength(4)
    expect(disabled(wrapper)).toEqual([])
  })
})
