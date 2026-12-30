import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ref } from 'vue'
import type { Provider, VirtualKey } from '@/api/types'
import { useAuthStore } from '@/stores/auth'
import { useProvidersStore } from '@/stores/providers'
import KeyFormDrawer from './KeyFormDrawer.vue'

const create = vi.fn()
const update = vi.fn()

vi.mock('@/composables/useModelOptions', () => ({
  useModelOptions: () => ({
    options: ref([
      { name: 'ollama-cloud/gpt-oss', source: 'model', residencies: ['External'], providers: ['ollama-cloud'] },
      { name: 'openai/gpt-4.1-mini', source: 'model', residencies: ['External'], providers: ['openai'] },
      { name: 'openai/GPT-Mini-2', source: 'model', residencies: ['External'], providers: ['openai'] },
      { name: 'fors/chat', source: 'route', residencies: ['External'], providers: ['ollama-cloud', 'openai'] },
      { name: 'fors/openai-only', source: 'route', residencies: ['External'], providers: ['openai'] },
    ]),
    loading: ref(false),
    error: ref(null),
    load: vi.fn(),
  }),
}))
vi.mock('@/stores/teams', () => ({ useTeamsStore: () => ({ items: [{ id: 't1', name: 'Team', departmentName: 'Dept' }], loading: false, error: null, load: vi.fn() }) }))
vi.mock('@/stores/keys', () => ({ useKeysStore: () => ({ create: (...a: unknown[]) => create(...a), update: (...a: unknown[]) => update(...a) }) }))
const integrations = vi.hoisted(() => ({ items: [] as unknown[], loaded: true, loading: false, load: () => Promise.resolve(null) }))
vi.mock('@/stores/integrations', () => ({ useIntegrationsStore: () => integrations }))

function provider(name: string): Provider {
  return { id: name, name, displayName: name, residency: 'External' } as Provider
}

function mountForm(existing: VirtualKey | null = null, role = 'gateway-admin', copyOf: VirtualKey | null = null, attachTo?: HTMLElement) {
  const pinia = createPinia()
  setActivePinia(pinia)
  const auth = useAuthStore()
  auth.user = { isAuthenticated: true, name: 'n', email: null, roles: [role], departmentCodes: [], sessionExpiresAt: null }
  auth.status = 'authenticated'
  const providers = useProvidersStore()
  providers.items = [provider('ollama-cloud'), provider('openai')]
  providers.loaded = true
  return mount(KeyFormDrawer, {
    props: { open: true, existing, copyOf },
    attachTo,
    global: {
      plugins: [pinia],
      stubs: { UiDrawer: { template: '<div><slot /><slot name="footer" /></div>' } },
    },
  })
}

const labels = (wrapper: ReturnType<typeof mountForm>, legend: string) =>
  wrapper.findAll(`fieldset:has(legend)`).filter((f) => f.find('legend').text() === legend).flatMap((f) => f.findAll('label').map((l) => l.text()))

async function checkbox(wrapper: ReturnType<typeof mountForm>, label: string) {
  const input = wrapper.findAll('label').find((l) => l.text().startsWith(label))!.find('input')
  await input.setValue(!(input.element as HTMLInputElement).checked)
}

describe('KeyFormDrawer provider then model selection', () => {
  beforeEach(() => {
    create.mockReset()
    update.mockReset()
  })

  it('lists every model while all providers are allowed', async () => {
    const wrapper = mountForm()
    await flushPromises()
    await checkbox(wrapper, 'Allow all models')
    const models = labels(wrapper, 'Allowed models').join(' ')
    for (const name of ['ollama-cloud/gpt-oss', 'openai/gpt-4.1-mini', 'fors/chat', 'fors/openai-only']) expect(models).toContain(name)
  })

  it('only shows models from the selected providers', async () => {
    const wrapper = mountForm()
    await flushPromises()
    await checkbox(wrapper, 'Allow all providers')
    await checkbox(wrapper, 'ollama-cloud')
    await checkbox(wrapper, 'Allow all models')
    const models = labels(wrapper, 'Allowed models').join(' ')
    expect(models).toContain('ollama-cloud/gpt-oss')
    expect(models).toContain('fors/chat') // a route that has a target on the selected provider
    expect(models).not.toContain('openai/gpt-4.1-mini')
    expect(models).not.toContain('fors/openai-only')
  })

  it('leaves out chosen models when their provider is deselected, says which, and takes them back with the provider', async () => {
    update.mockResolvedValue({})
    const existing = {
      id: 'k1', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'App', description: null, prefix: 'fors-sk-x', status: 'Active', isEnabled: true,
      allowedModels: ['ollama-cloud/gpt-oss', 'openai/gpt-4.1-mini'], allowedResidencies: [], allowedProviders: ['ollama-cloud', 'openai'], piiPolicy: 'Off',
      requestsPerMinute: null, tokensPerMinute: null, expiresAt: null,
    } as unknown as VirtualKey
    const wrapper = mountForm(existing)
    await flushPromises()
    const openai = wrapper.findAll('fieldset').find((f) => f.find('legend').text() === 'Allowed providers')!.findAll('label').find((l) => l.text().startsWith('openai'))!.get('input')
    await openai.setValue(false)
    expect(wrapper.text()).toContain('do not have it: openai/gpt-4.1-mini')
    expect(wrapper.text()).toContain('1 chosen')
    await openai.setValue(true)
    expect(wrapper.text()).toContain('2 chosen')
    await openai.setValue(false)
    await flushPromises()
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    const body = update.mock.calls[0]![1] as { allowedModels: string[]; allowedProviders: string[] }
    expect(body.allowedProviders).toEqual(['ollama-cloud'])
    expect(body.allowedModels).toEqual(['ollama-cloud/gpt-oss'])
  })

  it('requires at least one provider when not allowing all', async () => {
    const wrapper = mountForm()
    await flushPromises()
    await wrapper.find('input[autocomplete=off]').setValue('My key')
    await checkbox(wrapper, 'Allow all providers')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Select at least one provider')
  })

  it('does not touch providers for roles that cannot list them', async () => {
    update.mockResolvedValue({})
    const existing = {
      id: 'k1', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'App', description: null, prefix: 'fors-sk-x', status: 'Active', isEnabled: true,
      allowedModels: [], allowedResidencies: [], allowedProviders: ['openai'], piiPolicy: 'Off', requestsPerMinute: null, tokensPerMinute: null, expiresAt: null,
    } as unknown as VirtualKey
    const wrapper = mountForm(existing, 'department-admin')
    await flushPromises()
    expect(wrapper.text()).not.toContain('Allow all providers')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(update.mock.calls[0]![1]).not.toHaveProperty('allowedProviders')
  })

  it('sends the chosen attachment policy and keeps the existing one on edit', async () => {
    create.mockResolvedValue({ key: {}, secret: 's' })
    const wrapper = mountForm()
    await flushPromises()
    await wrapper.find('select').setValue('t1')
    await wrapper.find('input[autocomplete=off]').setValue('Sensitive key')
    expect(wrapper.find('[role=radiogroup][aria-label="Attached files"] [aria-checked=true]').text()).toBe('All files')
    expect(wrapper.text()).not.toContain('A safeguard, not a guarantee')
    await wrapper.findAll('[role=radiogroup][aria-label="Attached files"] [role=radio]').find((b) => b.text() === 'Text only')!.trigger('click')
    expect(wrapper.text()).toContain('Any attached file is rejected')
    expect(wrapper.text()).toContain('A safeguard, not a guarantee')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create.mock.calls[0]![0]).toMatchObject({ attachmentPolicy: 'None' })

    update.mockResolvedValue({})
    const existing = {
      id: 'k1', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'App', description: null, prefix: 'fors-sk-x', status: 'Active', isEnabled: true,
      allowedModels: [], allowedResidencies: [], allowedProviders: [], piiPolicy: 'Off', attachmentPolicy: 'ImagesOnly', requestsPerMinute: null, tokensPerMinute: null, expiresAt: null,
    } as unknown as VirtualKey
    const edit = mountForm(existing)
    await flushPromises()
    await edit.find('form').trigger('submit')
    await flushPromises()
    expect(update.mock.calls[0]![1]).toMatchObject({ attachmentPolicy: 'ImagesOnly' })
  })

  it('leaves provider tools and storage off for a new key and keeps them on edit', async () => {
    create.mockResolvedValue({ key: {}, secret: 's' })
    const wrapper = mountForm()
    await flushPromises()
    await wrapper.find('select').setValue('t1')
    await wrapper.find('input[autocomplete=off]').setValue('Plain key')
    expect(wrapper.text()).toContain('Allow provider tools')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create.mock.calls[0]![0]).toMatchObject({ allowProviderTools: false, allowProviderStorage: false, requireMaxResidency: false })

    update.mockResolvedValue({})
    const existing = {
      id: 'k1', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'App', description: null, prefix: 'fors-sk-x', status: 'Active', isEnabled: true,
      allowedModels: [], allowedResidencies: [], allowedProviders: [], piiPolicy: 'Off', attachmentPolicy: 'Allowed', requestsPerMinute: null, tokensPerMinute: null, expiresAt: null,
      allowProviderTools: true, allowProviderStorage: false, requireMaxResidency: true,
    } as unknown as VirtualKey
    const edit = mountForm(existing)
    await flushPromises()
    await edit.find('form').trigger('submit')
    await flushPromises()
    expect(update.mock.calls[0]![1]).toMatchObject({ allowProviderTools: true, allowProviderStorage: false, requireMaxResidency: true })
  })
})

describe('KeyFormDrawer client addresses', () => {
  beforeEach(() => {
    create.mockReset()
    update.mockReset()
  })

  it('sends the address list one entry per line and shows the existing one on edit', async () => {
    update.mockResolvedValue({})
    const existing = {
      id: 'k1', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'App', description: null, prefix: 'fors-sk-x', status: 'Active', isEnabled: true,
      allowedModels: [], allowedResidencies: [], allowedProviders: [], allowedIpRanges: ['203.0.113.0/24'], piiPolicy: 'Off',
      requestsPerMinute: null, tokensPerMinute: null, expiresAt: null,
    } as unknown as VirtualKey
    const wrapper = mountForm(existing, 'department-admin')
    await flushPromises()
    expect(wrapper.findAll('[data-test=address-chip]').map((c) => c.find('span').text())).toEqual(['203.0.113.0/24'])
    const field = wrapper.get('input#key-addresses')
    await field.setValue('2001:db8::10')
    await field.trigger('keydown', { key: 'Enter' })
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect((update.mock.calls[0]![1] as { allowedIpRanges: string[] }).allowedIpRanges).toEqual(['203.0.113.0/24', '2001:db8::10'])
  })

  it('refuses an invalid entry before saving', async () => {
    const wrapper = mountForm()
    await flushPromises()
    await wrapper.find('input[autocomplete=off]').setValue('My key')
    await wrapper.get('input#key-addresses').setValue('10.20.1.5/16')
    await wrapper.get('input#key-addresses').trigger('keydown', { key: 'Enter' })
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Did you mean 10.20.0.0/16?')
  })

  it('sends an empty list when no addresses are entered', async () => {
    create.mockResolvedValue({ key: {}, secret: 's' })
    const wrapper = mountForm()
    await flushPromises()
    await wrapper.find('select').setValue('t1')
    await wrapper.find('input[autocomplete=off]').setValue('My key')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect((create.mock.calls[0]![0] as { allowedIpRanges: string[] }).allowedIpRanges).toEqual([])
  })
})

describe('KeyFormDrawer integrations', () => {
  const rag = { id: 'i1', name: 'Källa', isActive: true, ownerTeamId: 't1', ownerTeamName: 'Team' }

  beforeEach(() => {
    create.mockReset()
    update.mockReset()
    create.mockResolvedValue({ key: {}, secret: null })
    integrations.items = [rag, { id: 'i2', name: 'Paused', isActive: false, ownerTeamId: 't1', ownerTeamName: 'Team' }]
  })

  it('has no integration section when there are no integrations', async () => {
    integrations.items = []
    const wrapper = mountForm()
    await flushPromises()
    expect(wrapper.find('#key-integration').exists()).toBe(false)
  })

  it('lets a department admin assign a new key to an active integration, without a role choice', async () => {
    const wrapper = mountForm(null, 'department-admin')
    await flushPromises()
    const options = wrapper.findAll('#key-integration option').map((o) => o.text())
    expect(options).toEqual(['No integration', 'Källa']) // not the deactivated one
    await wrapper.find('#key-team').setValue('t1')
    await wrapper.find('input[autocomplete=off]').setValue('Chatbot')
    await wrapper.find('#key-integration').setValue('i1')
    expect(wrapper.find('[role=radiogroup][aria-label="Role in the integration"]').exists()).toBe(false)
    expect(wrapper.text()).toContain('It has no secret')
    expect(wrapper.text()).toContain('embedding and rerank models included')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    const body = create.mock.calls[0]![0]
    expect(body).toMatchObject({ teamId: 't1', integrationId: 'i1', integrationRole: 'Assigned' })
    expect(body).not.toHaveProperty('integrationScopes')
  })

  it('has no client addresses for an assigned key, also when it starts as a copy of a key with some', async () => {
    create.mockResolvedValue({ key: {}, secret: null })
    const source = {
      id: 'k1', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'App', description: null, prefix: 'fors-sk-x', status: 'Active', isEnabled: true,
      allowedModels: [], allowedResidencies: [], allowedProviders: [], allowedIpRanges: ['203.0.113.0/24'], piiPolicy: 'Off', requestsPerMinute: 60, tokensPerMinute: null, expiresAt: null,
      integrationRole: 'None', integrationScopes: [],
    } as unknown as VirtualKey
    const wrapper = mountForm(null, 'department-admin', source)
    await flushPromises()
    expect(wrapper.find('#key-addresses').exists()).toBe(true)
    await wrapper.get('#key-integration').setValue('i1')
    expect(wrapper.find('#key-addresses').exists()).toBe(false)
    expect(wrapper.text()).toContain('set on the integration’s credential key')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create.mock.calls[0]![0]).toMatchObject({ integrationId: 'i1', allowedIpRanges: [] })
  })

  it('lets a gateway admin make a credential key in the owner team with scopes', async () => {
    const wrapper = mountForm()
    await flushPromises()
    await wrapper.find('input[autocomplete=off]').setValue('Källa api')
    await wrapper.find('#key-integration').setValue('i1')
    await wrapper.findAll('[role=radiogroup][aria-label="Role in the integration"] [role=radio]').find((b) => b.text() === 'Credential')!.trigger('click')
    await flushPromises()
    expect((wrapper.find('#key-team').element as HTMLSelectElement).value).toBe('t1')
    expect((wrapper.find('#key-team').element as HTMLSelectElement).disabled).toBe(true)
    expect(wrapper.text()).toContain('an upper bound on every key this key is used for')
    expect(wrapper.text()).not.toContain('embedding and rerank models included')
    await checkbox(wrapper, 'Read usage')
    await checkbox(wrapper, 'Read the organisation')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create.mock.calls[0]![0]).toMatchObject({ teamId: 't1', integrationId: 'i1', integrationRole: 'Credential', integrationScopes: ['usage.read', 'organisation.read'] })
  })

  it('shows an assigned key’s integration on edit and does not send it again', async () => {
    update.mockResolvedValue({})
    const existing = {
      id: 'k1', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'Chatbot', description: null, prefix: 'fors-sk-x', status: 'Active', isEnabled: true,
      allowedModels: [], allowedResidencies: [], allowedProviders: [], piiPolicy: 'Off', requestsPerMinute: null, tokensPerMinute: null, expiresAt: null,
      integrationId: 'i1', integrationName: 'Källa', integrationRole: 'Assigned', integrationScopes: [],
    } as unknown as VirtualKey
    const wrapper = mountForm(existing, 'department-admin')
    await flushPromises()
    expect(wrapper.text()).toContain('Used through Källa as assigned key')
    expect(wrapper.find('#key-integration').exists()).toBe(false)
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    const body = update.mock.calls[0]![1]
    expect(body).not.toHaveProperty('integrationId')
    expect(body).not.toHaveProperty('integrationScopes')
  })

  it('does not let a department admin save an integration’s credential key', async () => {
    const existing = {
      id: 'k1', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'Källa api', description: null, prefix: 'fors-sk-x', status: 'Active', isEnabled: true,
      allowedModels: [], allowedResidencies: [], allowedProviders: [], piiPolicy: 'Off', requestsPerMinute: null, tokensPerMinute: null, expiresAt: null,
      integrationId: 'i1', integrationName: 'Källa', integrationRole: 'Credential', integrationScopes: ['usage.read'],
    } as unknown as VirtualKey
    const wrapper = mountForm(existing, 'department-admin')
    await flushPromises()
    expect(wrapper.text()).toContain('Only gateway admins can change it')
    expect(wrapper.find('button[type=submit]').attributes('aria-disabled')).toBe('true')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(update).not.toHaveBeenCalled()
  })
})

describe('KeyFormDrawer Advanced', () => {
  beforeEach(() => {
    create.mockReset()
    create.mockResolvedValue({ key: {}, secret: 's' })
    integrations.items = []
  })

  const advanced = (wrapper: ReturnType<typeof mountForm>) => wrapper.get<HTMLDetailsElement>('[data-test=advanced]')
  const summary = (wrapper: ReturnType<typeof mountForm>) => advanced(wrapper).get('summary').text()
  const source = {
    id: 'k9', teamId: 't1', teamName: 'Team', departmentName: 'Dept', name: 'Chat', description: 'For chat', prefix: 'fors-sk-x', status: 'Revoked', isEnabled: false,
    allowedModels: ['ollama-cloud/gpt-oss'], allowedResidencies: ['Eu'], allowedProviders: ['ollama-cloud'], allowedIpRanges: ['203.0.113.0/24'], piiPolicy: 'Block',
    contentGuardPolicy: 'Off', attachmentPolicy: 'Allowed', allowProviderTools: true, allowProviderStorage: false, requireMaxResidency: true,
    requestsPerMinute: 10, tokensPerMinute: null, maxConcurrentRequests: 2, requestPolicy: { maxOutputTokens: 500 }, expiresAt: '2098-05-20T21:59:59Z',
  } as unknown as VirtualKey

  it('creates a key from the first fields alone with the settings a new key has always had', async () => {
    const wrapper = mountForm()
    await flushPromises()
    await wrapper.get('#key-team').setValue('t1')
    await wrapper.get('#key-name').setValue('My key')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(create.mock.calls[0]![0]).toEqual({
      teamId: 't1', name: 'My key', description: null, expiresAt: null, allowedModels: [], allowedResidencies: [], allowedProviders: [], allowedIpRanges: [],
      piiPolicy: 'RerouteToOnPrem', contentGuardPolicy: 'Off', attachmentPolicy: 'Allowed', allowProviderTools: false, allowProviderStorage: false,
      requireMaxResidency: false, requestsPerMinute: 60, tokensPerMinute: null, maxConcurrentRequests: null, requestPolicy: {},
    })
  })

  it('has team, name, expiry and models outside the closed section, and everything else in it', async () => {
    const wrapper = mountForm()
    await flushPromises()
    expect(advanced(wrapper).element.open).toBe(false)
    const outside = wrapper.findAll('label').filter((l) => !advanced(wrapper).element.contains(l.element)).map((l) => l.text())
    expect(outside).toEqual(['Team', 'Name', 'Expiry date', expect.stringContaining('Allow all models')])
  })

  it('says what differs from the defaults while it is closed', async () => {
    const wrapper = mountForm()
    await flushPromises()
    expect(summary(wrapper)).toContain('Default settings: any residency and provider')
    await wrapper.get('#key-rpm').setValue('')
    await wrapper.get('#key-addresses').setValue('203.0.113.0/24')
    await wrapper.get('#key-addresses').trigger('keydown', { key: 'Enter' })
    expect(summary(wrapper)).toContain('Changed from the default: 1 client address, no request limit.')

    const existing = mountForm(source)
    await flushPromises()
    expect(summary(existing)).toMatch(/description, EU, residency header required, PII policy .+, provider tools allowed, only ollama-cloud, 1 client address, 10 requests per minute, 2 requests at once, request policy\./)
  })

  it.each([
    ['a limit', '#key-tpm', '0'],
    ['the request policy', '#key-policy-defaults', 'not json'],
  ])('opens for an error in %s and moves the focus there', async (_what, field, value) => {
    const wrapper = mountForm(null, 'gateway-admin', null, document.body)
    await flushPromises()
    await wrapper.get('#key-team').setValue('t1')
    await wrapper.get('#key-name').setValue('My key')
    await wrapper.get(field).setValue(value)
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(create).not.toHaveBeenCalled()
    expect(advanced(wrapper).element.open).toBe(true)
    expect(document.activeElement?.id).toBe(field.slice(1))
    wrapper.unmount()
  })

  it('stays closed for an error in the first fields', async () => {
    const wrapper = mountForm()
    await flushPromises()
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('Choose the team that owns this key.')
    expect(advanced(wrapper).element.open).toBe(false)
  })

  it('finds a model by name, and keeps what was chosen before the search', async () => {
    const wrapper = mountForm()
    await flushPromises()
    await checkbox(wrapper, 'Allow all models')
    await checkbox(wrapper, 'fors/chat')
    await wrapper.get('#key-model-search').setValue('MINI')
    expect(labels(wrapper, 'Allowed models')).toEqual([expect.stringContaining('openai/gpt-4.1-mini'), expect.stringContaining('openai/GPT-Mini-2')])
    await checkbox(wrapper, 'openai/gpt-4.1-mini')
    await wrapper.get('#key-team').setValue('t1')
    await wrapper.get('#key-name').setValue('My key')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(create.mock.calls[0]![0].allowedModels).toEqual(['fors/chat', 'openai/gpt-4.1-mini'])
  })

  it('never saves a key without a model limit when every chosen model is left out', async () => {
    const wrapper = mountForm({ ...source, allowedModels: ['openai/gpt-4.1-mini'], allowedProviders: ['ollama-cloud'] } as VirtualKey)
    await flushPromises()
    update.mockReset()
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(update).not.toHaveBeenCalled()
    expect(wrapper.text()).toContain('Select at least one model')
  })

  it.each(['gateway-admin', 'department-admin'])('duplicates every setting of a key as a new key, also for a %s who cannot pick providers', async (role) => {
    const wrapper = mountForm(null, role, source)
    await flushPromises()
    expect(wrapper.get<HTMLInputElement>('#key-name').element.value).toBe('Chat (copy)')
    await wrapper.get('form').trigger('submit')
    await flushPromises()
    expect(create.mock.calls[0]![0]).toEqual({
      teamId: 't1', name: 'Chat (copy)', description: 'For chat', expiresAt: expect.stringMatching(/^2098-05-20/), allowedModels: ['ollama-cloud/gpt-oss'], allowedResidencies: ['Eu'],
      allowedProviders: ['ollama-cloud'], allowedIpRanges: ['203.0.113.0/24'], piiPolicy: 'Block', contentGuardPolicy: 'Off', attachmentPolicy: 'Allowed',
      allowProviderTools: true, allowProviderStorage: false, requireMaxResidency: true, requestsPerMinute: 10, tokensPerMinute: null, maxConcurrentRequests: 2,
      requestPolicy: { maxOutputTokens: 500 },
    })
  })
})
