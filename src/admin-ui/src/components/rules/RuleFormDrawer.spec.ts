import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { ref } from 'vue'
import { ApiError } from '@/api/client'
import { useRoutingRulesStore } from '@/stores/routingRules'
import { useUiStore } from '@/stores/ui'
import { inlineOverlay, rule } from '@/test/fixtures'
import { button, buttonByLabel } from '@/test/helpers'
import RuleFormDrawer from './RuleFormDrawer.vue'
import RuleTestDialog from './RuleTestDialog.vue'

const create = vi.fn()
const update = vi.fn()
const validate = vi.fn()
vi.mock('@/api', () => ({
  api: { routingRules: { create: (...a: unknown[]) => create(...a), update: (...a: unknown[]) => update(...a), validate: (...a: unknown[]) => validate(...a) } },
}))
vi.mock('@/composables/useModelOptions', () => ({
  useModelOptions: () => ({
    options: ref([
      { name: 'fors/chat-standard', source: 'route', residencies: [], providers: [] },
      { name: 'fors/chat-advanced', source: 'route', residencies: [], providers: [] },
    ]),
    loading: ref(false),
    error: ref(null),
    load: vi.fn(),
  }),
}))
vi.mock('@/stores/teams', () => ({ useTeamsStore: () => ({ items: [{ id: 't1', name: 'Service desk', departmentName: 'KS' }, { id: 't2', name: 'Ny grupp', departmentName: 'KS' }], load: vi.fn() }) }))
vi.mock('@/stores/departments', () => ({ useDepartmentsStore: () => ({ items: [{ id: 'd1', name: 'Kommunstyrelsen' }], load: vi.fn() }) }))
vi.mock('@/stores/keys', () => ({ useKeysStore: () => ({ items: [{ id: 'k1', name: 'CRM', prefix: 'fors-sk-ab' }], load: vi.fn() }) }))

/** The conditions of the four templates, of the demo rules, of the examples in the form and of those in docs/routing-rules.md. */
const KNOWN_CONDITIONS = [
  'pii_detected && endpoint == "chat_completions"', 'headers["x-fors-route"] == "local"', 'prompt_tokens > 30000', 'budget_used > 90',
  'model == "gpt-4"', 'headers["x-fors-tier"] == "premium" && model == "fors/chat-standard"', 'budget_used > 90 && model == "fors/chat-standard"',
  'headers["x-tier"] == "premium"', 'model.startsWith("claude-")', 'pii_detected', 'prompt_tokens > 20000',
  'headers["x-fors-tier"] == "premium"', 'team_name == "ml-research" && model.startsWith("claude-")', 'model in ["gpt-4", "gpt-4-turbo"]',
  'prompt_tokens > 20000 || params["max_tokens"] > 8000', 'headers["x-fors-max-residency"] == "OnPrem"',
]
const ok = { valid: true, errors: [], variables: [], available: [] }

function mountForm(existing = null as ReturnType<typeof rule> | null) {
  const pinia = createPinia()
  setActivePinia(pinia)
  return { pinia, wrapper: mount(RuleFormDrawer, { props: { open: true, rule: existing }, global: { plugins: [pinia], stubs: { UiDrawer: inlineOverlay } } }) }
}

const ownerBox = (wrapper: ReturnType<typeof mountForm>['wrapper'], name: string) =>
  wrapper.findAll('label').find((l) => l.text().includes(name))!.find('input[type="checkbox"]')

async function fillBasics(wrapper: ReturnType<typeof mountForm>['wrapper'], name = 'Premium', model = 'fors/chat-advanced') {
  await wrapper.find('#rule-name').setValue(name)
  await wrapper.find('#rule-target-0').setValue(model)
}

describe('RuleFormDrawer', () => {
  beforeEach(() => {
    create.mockReset()
    update.mockReset()
    validate.mockReset().mockResolvedValue(ok)
  })

  it('asks for the missing pieces without calling the server', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    await wrapper.find('form').trigger('submit')
    expect(wrapper.text()).toContain('Give the rule a title.')
    expect(wrapper.text()).toContain('Choose a model or route for target 1.')
    expect(create).not.toHaveBeenCalled()
  })

  it('creates a global rule with trimmed values, placed first, switched off', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    await fillBasics(wrapper, '  Premium  ', ' fors/chat-advanced ')
    create.mockResolvedValue(rule({ name: 'Premium', isEnabled: false }))
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create).toHaveBeenCalledWith({
      name: 'Premium', description: null, scope: 'Global', scopeIds: [], isEnabled: false, priority: 0, condition: '', chain: false,
      targets: [{ model: 'fors/chat-advanced', weight: 1 }], fallbacks: [],
    })
    expect(wrapper.emitted('saved')).toHaveLength(1)
    expect(wrapper.emitted('update:open')?.at(-1)).toEqual([false])
    expect(useUiStore().toasts.map((t) => t.message)).toContain('Rule created, switched off')
  })

  it('says that a rule switched on without owner or condition applies to every request', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    const warning = () => wrapper.find('[data-test=every-request]').exists()
    expect(warning()).toBe(false)
    await wrapper.get('[role=switch]').trigger('click')
    expect(warning()).toBe(true)
    await wrapper.findAll('[role="radio"]').find((r) => r.text() === 'Team')!.trigger('click')
    expect(warning()).toBe(false)
  })

  it('needs an owner for a team rule and puts the new rule after that team’s existing ones', async () => {
    const { wrapper, pinia } = mountForm()
    useRoutingRulesStore(pinia).items = [rule({ scope: 'Team', scopeIds: ['t1'], owners: [{ id: 't1', name: 'Service desk' }], priority: 20 })]
    await flushPromises()
    await wrapper.findAll('[role="radio"]').find((r) => r.text() === 'Team')!.trigger('click')
    await fillBasics(wrapper)
    await wrapper.find('form').trigger('submit')
    expect(wrapper.text()).toContain('Choose at least one team this rule applies to.')
    expect(create).not.toHaveBeenCalled()

    await ownerBox(wrapper, 'Service desk').setValue(true)
    create.mockResolvedValue(rule())
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create).toHaveBeenCalledWith(expect.objectContaining({ scope: 'Team', scopeIds: ['t1'], priority: 30 }))
  })

  it('does not save while the condition is known to be invalid', async () => {
    vi.useFakeTimers() // the check waits for a pause in the typing
    try {
      const { wrapper } = mountForm()
      await flushPromises()
      await fillBasics(wrapper)
      await button(wrapper, 'Write as code').trigger('click')
      validate.mockResolvedValue({ valid: false, errors: [{ position: 0, length: 3, message: 'Unknown variable.' }], variables: [], available: [] })
      await wrapper.find('textarea').setValue('bad')
      await vi.runAllTimersAsync()
      expect(wrapper.text()).toContain('Unknown variable.')
      await wrapper.find('form').trigger('submit')
      expect(wrapper.text()).toContain('Fix the condition first.')
      expect(create).not.toHaveBeenCalled()
    } finally {
      vi.useRealTimers()
    }
  })

  it('does not save or test a rule with an unfinished condition row', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    await fillBasics(wrapper)
    await button(wrapper, 'Add condition').trigger('click')
    await wrapper.find('form').trigger('submit')
    expect(wrapper.text()).toContain('Fill in every condition, or remove it.')
    await button(wrapper, 'Test').trigger('click')
    expect(wrapper.text()).not.toContain('Test this rule')
    expect(create).not.toHaveBeenCalled()
  })

  it.each([...KNOWN_CONDITIONS, "headers['x']=='y'  &&  pii_detected", ''])('saves the condition %j exactly as it was when nothing was edited', async (condition) => {
    const existing = rule({ condition })
    update.mockResolvedValue(existing)
    const { wrapper } = mountForm(existing)
    await flushPromises()
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(update).toHaveBeenCalledWith(existing.id, expect.objectContaining({ condition }))
  })

  it('tests the rule as it is in the form, without saving it', async () => {
    const existing = rule({ name: 'Old', condition: 'budget_used > 90', isEnabled: false })
    const { wrapper } = mountForm(existing)
    await flushPromises()
    await wrapper.find('#rule-condition-value-0').setValue('50')
    await button(wrapper, 'Test').trigger('click')
    const dialog = wrapper.findComponent(RuleTestDialog)
    expect(dialog.props()).toMatchObject({ open: true, draftId: existing.id, draft: { name: 'Old', condition: 'budget_used > 50', isEnabled: false } })
    expect(update).not.toHaveBeenCalled()
  })

  it('validates weights and shows each target’s share of the traffic', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    await fillBasics(wrapper)
    await buttonByLabel(wrapper, 'Remove target 1').exists()
    await button(wrapper, 'Add target').trigger('click')
    await wrapper.find('#rule-target-1').setValue('fors/chat-standard')
    const weights = wrapper.findAll('input[type="number"]')
    await weights[0]!.setValue('70')
    await weights[1]!.setValue('30')
    expect(wrapper.text()).toContain('70% of the traffic')
    expect(wrapper.text()).toContain('30% of the traffic')
    await weights[1]!.setValue('0')
    await wrapper.find('form').trigger('submit')
    expect(wrapper.text()).toContain('Weight for target 2 must be a whole number, 1 or higher.')
    expect(create).not.toHaveBeenCalled()
  })

  it('warns about a name that is not a model or route unless the rule is chained', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    await wrapper.find('#rule-target-0').setValue('gpt-4-turbo')
    expect(wrapper.text()).toContain('Not an existing model or route yet.')
    await wrapper.findAll('label').find((l) => l.text().startsWith('Chain'))!.find('input').setValue(true)
    expect(wrapper.text()).not.toContain('Not an existing model or route yet.')
  })

  it('keeps the order of fallbacks and can move them', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    await fillBasics(wrapper)
    await button(wrapper, 'Add fallback').trigger('click')
    await button(wrapper, 'Add fallback').trigger('click')
    await wrapper.find('#rule-fallback-0').setValue('fors/chat-standard')
    await wrapper.find('#rule-fallback-1').setValue('fors/chat-advanced')
    await buttonByLabel(wrapper, 'Move fallback 2 earlier').trigger('click')
    create.mockResolvedValue(rule())
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(create).toHaveBeenCalledWith(expect.objectContaining({ fallbacks: ['fors/chat-advanced', 'fors/chat-standard'] }))
  })

  it('shows the server’s field errors where they belong', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    await fillBasics(wrapper)
    create.mockRejectedValue(new ApiError(400, 'POST', { errors: { 'Targets[0].weight': ['The value is invalid.'], condition: ['Unknown variable (character 1)'] } }))
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.text()).toContain('The value is invalid.')
    expect(wrapper.text()).toContain('Unknown variable (character 1)')
    expect(wrapper.emitted('saved')).toBeUndefined()
  })

  it('shows a conflict such as a duplicate name as a form-level message', async () => {
    const { wrapper } = mountForm()
    await flushPromises()
    await fillBasics(wrapper)
    create.mockRejectedValue(new ApiError(409, 'POST', { detail: 'There is already a rule with the same name in this scope.' }))
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(wrapper.find('[role="alert"]').text()).toContain('same name')
  })

  it('edits an existing rule and keeps its place in the order', async () => {
    const existing = rule({ name: 'Old', priority: 40, condition: 'budget_used > 90', targets: [{ model: 'fors/chat-advanced', weight: 3 }], fallbacks: ['fors/chat-standard'], chain: true })
    const { wrapper } = mountForm(existing)
    await flushPromises()
    expect((wrapper.find('#rule-name').element as HTMLInputElement).value).toBe('Old')
    expect((wrapper.find('#rule-condition-value-0').element as HTMLInputElement).value).toBe('90')
    update.mockResolvedValue({ ...existing, name: 'New' })
    await wrapper.find('#rule-name').setValue('New')
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(update).toHaveBeenCalledWith(existing.id, expect.objectContaining({ name: 'New', priority: 40, chain: true, fallbacks: ['fors/chat-standard'], targets: [{ model: 'fors/chat-advanced', weight: 3 }] }))
  })

  it('cannot enable a rule that has no owner until a new owner is chosen', async () => {
    const orphan = rule({ scope: 'Team', scopeIds: [], isOrphaned: true, isEnabled: false })
    const { wrapper } = mountForm(orphan)
    await flushPromises()
    const enabled = wrapper.find('[role="switch"]')
    expect(enabled.attributes('disabled')).toBeDefined()
    expect(wrapper.text()).toContain('Choose new owners below to enable it.')

    update.mockResolvedValue(orphan)
    await wrapper.find('form').trigger('submit')
    await flushPromises()
    expect(update).toHaveBeenLastCalledWith(orphan.id, expect.objectContaining({ isEnabled: false, scopeIds: [] }))

    await ownerBox(wrapper, 'Ny grupp').setValue(true)
    expect(enabled.attributes('disabled')).toBeUndefined()
    expect(enabled.attributes('aria-checked')).toBe('true')
  })

  it('fills a new rule from a template', async () => {
    const { wrapper, pinia } = mountForm()
    const template = rule({
      name: 'Personal data to a local model', description: 'Template.', isTemplate: true, isEnabled: false,
      condition: 'pii_detected', targets: [{ model: 'local', weight: 1 }],
    })
    useRoutingRulesStore(pinia).items = [template]
    await flushPromises()
    await wrapper.find('#rule-template').setValue(template.id)
    expect((wrapper.find('#rule-name').element as HTMLInputElement).value).toBe('Personal data to a local model')
    expect((wrapper.find('#rule-target-0').element as HTMLInputElement).value).toBe('local')
    expect((wrapper.find('#rule-condition-field-0').element as HTMLSelectElement).value).toBe('pii_detected')
  })
})
