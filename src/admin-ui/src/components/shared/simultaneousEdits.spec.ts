import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount, type VueWrapper } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import type { Component } from 'vue'
import { ApiError } from '@/api/client'
import { impact, inlineOverlay, rule } from '@/test/fixtures'
import { button, pageRouter, signIn } from '@/test/helpers'
import BudgetsView from '@/views/BudgetsView.vue'
import DataApiKeyFormDrawer from '../dataAccess/DataApiKeyFormDrawer.vue'
import IntegrationFormDrawer from '../integrations/IntegrationFormDrawer.vue'
import KeyFormDrawer from '../keys/KeyFormDrawer.vue'
import DepartmentEmail from '../org/DepartmentEmail.vue'
import DepartmentFormDrawer from '../org/DepartmentFormDrawer.vue'
import TeamFormDrawer from '../org/TeamFormDrawer.vue'
import ModelFormDrawer from '../providers/ModelFormDrawer.vue'
import ProviderFormDrawer from '../providers/ProviderFormDrawer.vue'
import RouteFormDrawer from '../routing/RouteFormDrawer.vue'
import RuleFormDrawer from '../rules/RuleFormDrawer.vue'
import EmailSection from '../settings/EmailSection.vue'
import PersonalDataSection from '../settings/PersonalDataSection.vue'
import RetentionSection from '../settings/RetentionSection.vue'
import TrustedProxiesSection from '../settings/TrustedProxiesSection.vue'

/** What the admin API answers, by `group.method`; anything else is an empty list. */
const answers = vi.hoisted(() => new Map<string, (...args: unknown[]) => unknown>())
vi.mock('@/api', () => {
  const group = (name: string) => new Proxy({}, { get: (_, method) => async (...args: unknown[]) => answers.get(`${name}.${String(method)}`)?.(...args) ?? [] })
  return { api: new Proxy({}, { get: (_, name) => group(String(name)) }) }
})

const AT = '2026-12-24T08:00:00Z'
const changedMeanwhile = () => new ApiError(409, 'PUT', { status: 409, code: 'changed_meanwhile', changedBy: 'Anna Andersson', changedAt: AT })
const global = { stubs: { UiDrawer: inlineOverlay, UiDialog: inlineOverlay } }
const update = vi.fn()

const value = (wrapper: VueWrapper, field: string) => (wrapper.get(field).element as HTMLInputElement).value

/** A save is refused since Anna changed the item: what was typed stays, until the new values are loaded and saved again. */
async function refusedThenSaved(wrapper: VueWrapper, field: string, mine: string, hers: string, save: () => Promise<void>, sentVersion: () => unknown): Promise<void> {
  await wrapper.get(field).setValue(mine)
  update.mockRejectedValueOnce(changedMeanwhile())
  await save()
  expect(sentVersion()).toBe(1)
  expect(wrapper.text()).toMatch(/Anna Andersson changed this .*, after you opened it\. Nothing was saved\./)
  expect(value(wrapper, field)).toBe(mine)

  await wrapper.get('[data-test=load-new]').trigger('click')
  await flushPromises()
  expect(value(wrapper, field)).toBe(hers)
  expect(wrapper.text()).not.toContain('Nothing was saved')

  await wrapper.get(field).setValue(mine)
  await save()
  expect(update).toHaveBeenCalledTimes(2)
  expect(sentVersion()).toBe(2)
}

beforeEach(() => {
  answers.clear()
  update.mockReset()
  setActivePinia(createPinia())
  signIn('gateway-admin')
})

describe('a drawer whose item somebody else changed', () => {
  const provider = { id: 'x', name: 'Gammalt', displayName: null, type: 'OpenAICompatible', baseUrl: 'https://llm.example.org/v1', authMode: 'Bearer', hasCredential: false, residency: 'OnPrem', capabilities: ['ChatCompletions'], isEnabled: true, timeoutSeconds: 120, deploymentCount: 0 }
  const model = { id: 'x', name: 'Gammalt', providerId: 'p', upstreamModel: 'm', kind: 'Chat', isEnabled: true, features: [], priceMode: 'Manual' }
  const route = { id: 'x', name: 'Gammalt', kind: 'Chat', isEnabled: true, targets: [{ modelId: 'm', priority: 0, weight: 1 }] }
  const team = { id: 'x', name: 'Gammalt', departmentId: 'd', isActive: true }
  const integration = { id: 'x', name: 'Gammalt', ownerTeamId: 't', isActive: true, credentialKeys: 0 }
  const dataKey = { id: 'x', name: 'Gammalt', permissions: ['usage.aggregate'], expiresAt: null }
  const key = { id: 'x', name: 'Gammalt', teamId: 't', isEnabled: true, allowedModels: [], allowedResidencies: [], allowedProviders: [], piiPolicy: 'Off', attachmentPolicy: 'Allow', clientAddresses: [], integrationScopes: [] }

  it.each<[string, Component, string, string, object, object]>([
    ['provider', ProviderFormDrawer, 'provider', '#prov-name', provider, {}],
    ['model', ModelFormDrawer, 'model', '#model-name', model, { providers: [{ ...provider, id: 'p' }] }],
    ['route', RouteFormDrawer, 'route', '#route-name', route, {}],
    ['routingRule', RuleFormDrawer, 'rule', '#rule-name', rule({ id: 'x', name: 'Gammalt' }), {}],
    ['department', DepartmentFormDrawer, 'department', '#dept-name', { id: 'x', name: 'Gammalt', costCenterCode: '1', isActive: true, memberGroups: [] }, {}],
    ['team', TeamFormDrawer, 'team', '#team-name', team, { departments: [] }],
    ['integration', IntegrationFormDrawer, 'existing', '#integration-name', integration, {}],
    ['dataApiKey', DataApiKeyFormDrawer, 'existing', '#data-key-name', dataKey, {}],
    ['key', KeyFormDrawer, 'existing', '#key-name', key, {}],
  ])('%s', async (kind, form, prop, field, item, props) => {
    const mine = { ...item, version: 1 }
    const hers = { ...item, version: 2, name: 'Annas' }
    const group = kind === 'dataApiKey' ? 'dataAccess' : `${kind}s`
    const answer = (method: string, reply: (...args: unknown[]) => unknown) => {
      for (const name of [group, 'dataApiKeys']) answers.set(`${name}.${method}`, reply)
    }
    answer('list', () => [hers])
    answer('get', () => hers)
    answer('impact', () => impact())
    answer('update', update)
    answers.set('routingRules.validate', () => ({ valid: true, errors: [], variables: [], available: [] }))
    update.mockResolvedValue({ ...hers, version: 3 })

    const wrapper = mount(form, { props: { open: true, [prop]: mine, ...props }, global })
    await flushPromises()
    // The list behind the form is read again: the form still shows, and sends, what it was opened with.
    await wrapper.setProps({ [prop]: hers })
    const save = async () => {
      await wrapper.get('form').trigger('submit')
      await flushPromises()
    }
    await refusedThenSaved(wrapper, field, 'Mitt', 'Annas', save, () => update.mock.lastCall?.[1].version)
    expect(wrapper.emitted('update:open')).toEqual([[false]])
  })
})

describe('a settings form that somebody else changed', () => {
  const retention = { usageRetentionDays: 365, auditRetentionDays: 365, nextUsageCutoff: AT, nextAuditCutoff: AT, enabled: true, nextRunAt: AT, running: false, lastRunAt: null, lastRunDeleted: null, lastRunError: null, usageRetainedFrom: null }
  const email = { enabled: false, host: 'smtp.example.org', port: 25, security: 'None', userName: null, passwordSet: false, fromAddress: 'fors@example.org', consoleUrl: null, recipients: [], updatedAt: AT }

  it.each<[string, Component, string, object, object, string, string, string, string | null]>([
    ['retention', RetentionSection, 'updateRetention', retention, { usageRetentionDays: 400 }, '#retention-usage', '180', '400', 'Save retention'],
    ['personalData', PersonalDataSection, 'updatePersonalData', { builtIn: [], filters: [], exceptions: [] }, { exceptions: ['info@umea.se'] }, '#pii-exceptions', 'it@umea.se', 'info@umea.se', null],
    ['email', EmailSection, 'updateEmail', email, { host: 'mail.example.org' }, '#email-host', 'min.example.org', 'mail.example.org', null],
  ])('%s', async (read, section, write, before, change, field, mine, hers, confirm) => {
    answers.set(`settings.${read}`, () => ({ ...before, version: 1 }))
    answers.set(`settings.${write}`, update)
    update.mockResolvedValue({ ...before, ...change, version: 3 })
    const wrapper = mount(section, { global, attachTo: document.body })
    await flushPromises()
    answers.set(`settings.${read}`, () => ({ ...before, ...change, version: 2 }))

    const save = async () => {
      await wrapper.get('form').trigger('submit')
      await flushPromises()
      if (confirm) await button(wrapper, confirm).trigger('click')
      await flushPromises()
    }
    const sent = () => update.mock.lastCall!.at(-1)
    await refusedThenSaved(wrapper, field, mine, hers, save, () => (confirm ? sent() : (sent() as { version: number }).version))
    wrapper.unmount()
  })

  // Its addresses are chips, not the field's text.
  it('network', async () => {
    const network = { version: 1, trustedProxies: [], observed: null, updatedAt: null }
    answers.set('settings.network', () => network)
    answers.set('settings.updateNetwork', update)
    update.mockRejectedValueOnce(changedMeanwhile()).mockResolvedValue({ ...network, version: 3, trustedProxies: ['10.0.0.9'] })
    const wrapper = mount(TrustedProxiesSection, { global })
    await flushPromises()
    answers.set('settings.network', () => ({ ...network, version: 2, trustedProxies: ['10.0.0.9'] }))
    const save = async () => {
      await wrapper.get('form').trigger('submit')
      await button(wrapper, 'Save proxies').trigger('click')
      await flushPromises()
    }
    await wrapper.get('#trusted-proxies').setValue('10.0.0.5,')
    await save()
    expect(update).toHaveBeenLastCalledWith(['10.0.0.5'], 1)
    expect(wrapper.text()).toContain('Nothing was saved.')
    expect(wrapper.text()).toContain('10.0.0.5')

    await wrapper.get('[data-test=load-new]').trigger('click')
    await flushPromises()
    await wrapper.get('#trusted-proxies').setValue('10.0.0.5,')
    await save()
    expect(update).toHaveBeenLastCalledWith(['10.0.0.9', '10.0.0.5'], 2)
  })

  it('sends the version the form shows, although a run in the background read the settings again', async () => {
    vi.useFakeTimers()
    try {
      answers.set('settings.retention', () => ({ ...retention, version: 1, running: true }))
      answers.set('settings.updateRetention', update)
      answers.set('settings.runRetention', () => ({ ...retention, version: 1, running: true }))
      update.mockResolvedValue({ ...retention, version: 3 })
      const wrapper = mount(RetentionSection, { global })
      await flushPromises()
      await wrapper.get('#retention-usage').setValue('180')
      answers.set('settings.retention', () => ({ ...retention, version: 2, usageRetentionDays: 400 }))
      await button(wrapper, 'Run now').trigger('click')
      await vi.advanceTimersByTimeAsync(10_000)
      await wrapper.get('form').trigger('submit')
      await button(wrapper, 'Save retention').trigger('click')
      await flushPromises()
      expect(update).toHaveBeenCalledWith(180, 365, 1)
    } finally {
      vi.useRealTimers()
    }
  })
})

it('a budget that somebody else changed', async () => {
  const budget = { id: 'x', version: 1, scope: 'Team', scopeId: 't', scopeName: 'IT', limitUsd: 100, limitTokens: 0, spentUsd: 0, spentTokens: 0, unit: 'Usd', residency: null, period: 'Monthly', alertThresholds: [80], isActive: true, periodStart: AT, periodEnd: AT, percentUsed: 0 }
  answers.set('budgets.list', () => [budget])
  answers.set('budgets.update', update)
  update.mockResolvedValue({ ...budget, version: 3 })
  const wrapper = mount(BudgetsView, { global: { ...global, plugins: [await pageRouter('budgets')] } })
  await flushPromises()
  await wrapper.get('table tbody button').trigger('click')
  await flushPromises()
  answers.set('budgets.list', () => [{ ...budget, version: 2, limitUsd: 300 }])
  const save = async () => {
    await wrapper.get('#budget-form').trigger('submit')
    await flushPromises()
  }
  await refusedThenSaved(wrapper, '#budget-limit', '200', '300', save, () => update.mock.lastCall?.[1].version)
})

it("a department's email settings that somebody else changed", async () => {
  const email = { version: 1, enabled: true, addresses: ['it@umea.se'], serverReady: true, updatedAt: AT, lastSentAt: null, lastFailure: null, lastFailureAt: null }
  answers.set('departments.email', () => email)
  answers.set('departments.updateEmail', update)
  update.mockResolvedValue({ ...email, version: 3 })
  const wrapper = mount(DepartmentEmail, { props: { department: { id: 'd1', name: 'IT', costCenterCode: '1', isActive: true, version: 1, teamCount: 0, createdAt: AT, memberGroups: [] } }, global })
  await flushPromises()
  await button(wrapper, 'Change').trigger('click')
  answers.set('departments.email', () => ({ ...email, version: 2, addresses: ['anna@umea.se'] }))
  const save = async () => {
    await wrapper.get('form').trigger('submit')
    await flushPromises()
  }
  await refusedThenSaved(wrapper, '#dept-email-addresses', 'jag@umea.se', 'anna@umea.se', save, () => update.mock.lastCall?.[1].version)
})

it('says so when the item was deleted instead', async () => {
  const department = { id: 'x', version: 1, name: 'IT', costCenterCode: '1', isActive: true, teamCount: 0, createdAt: AT, memberGroups: [] }
  answers.set('departments.update', update)
  answers.set('departments.list', () => [])
  update.mockRejectedValue(new ApiError(409, 'PUT', { status: 409, code: 'changed_meanwhile' }))
  const wrapper = mount(DepartmentFormDrawer, { props: { open: true, department }, global })
  await wrapper.get('form').trigger('submit')
  await flushPromises()
  expect(wrapper.text()).toContain('Someone changed this, after you opened it.')
  await wrapper.get('[data-test=load-new]').trigger('click')
  await flushPromises()
  expect(wrapper.text()).toContain("That item doesn't exist any more.")
})
