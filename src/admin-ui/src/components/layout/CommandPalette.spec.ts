import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { routes } from '@/router'
import { api } from '@/api'
import type { Catalog, Department, Model, Provider, Role, Route, RoutingRule, Team, VirtualKey } from '@/api/types'
import { signIn } from '@/test/helpers'
import CommandPalette from './CommandPalette.vue'

const key = (n: number, over: Partial<VirtualKey> = {}) =>
  ({ id: `k${n}`, name: `Chat assistant ${n}`, prefix: `fors-sk-${n}`, teamName: 'Digital', departmentName: 'City office', integrationName: null, status: 'Active', ...over }) as VirtualKey

async function open(role: Role) {
  signIn(role)
  const router = createRouter({ history: createMemoryHistory(), routes: routes.map((r) => ('component' in r ? { ...r, component: { template: '<div />' } } : r)) as typeof routes })
  await router.push('/catalog')
  const wrapper = mount(CommandPalette, { props: { open: false }, global: { plugins: [router] }, attachTo: document.body })
  await wrapper.setProps({ open: true })
  const type = async (q: string) => {
    await wrapper.get('#palette-q').setValue(q)
    await flushPromises()
  }
  const options = () => wrapper.findAll('[role=option]').map((o) => o.get('.text-fg').text())
  return { wrapper, router, type, options }
}

describe('CommandPalette', () => {
  beforeEach(() => {
    vi.restoreAllMocks()
    document.body.innerHTML = ''
    setActivePinia(createPinia())
    HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
    HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) { this.open = false }
    vi.spyOn(api.keys, 'list').mockResolvedValue([key(1), key(2, { status: 'Revoked' })])
    vi.spyOn(api.departments, 'list').mockResolvedValue([{ id: 'd1', name: 'City office', costCenterCode: '1100' } as Department])
    vi.spyOn(api.teams, 'list').mockResolvedValue([{ id: 't1', name: 'Digital', departmentId: 'd1', departmentName: 'City office' } as Team])
    vi.spyOn(api.providers, 'list').mockResolvedValue([{ id: 'p1', name: 'local', displayName: 'Own servers', isEnabled: true } as Provider])
    vi.spyOn(api.models, 'list').mockResolvedValue([{ id: 'm1', name: 'llama', upstreamModel: 'llama3:70b', providerName: 'local', isEnabled: true } as Model])
    vi.spyOn(api.routes, 'list').mockResolvedValue([{ id: 'r1', name: 'fors/chat', description: null, isEnabled: true } as Route])
    vi.spyOn(api.routingRules, 'list').mockResolvedValue([{ id: 'x1', name: 'Long prompts', isEnabled: false } as RoutingRule])
    vi.spyOn(api.catalog, 'get').mockResolvedValue({ routes: [{ name: 'fors/chat', description: 'Everyday chat' }], models: [] } as unknown as Catalog)
    vi.spyOn(api.handbook, 'index').mockResolvedValue({
      version: '0.18.0',
      files: [{ path: 'pages/keys.md', source: 'handbook/pages/keys.md', title: 'Keys', also: ['nyckel', 'rotera'], sha256: '' }],
    })
  })

  it('finds Help and its pages, also by their Swedish words', async () => {
    const { wrapper, router, type, options } = await open('team-admin')
    await type('handbok')
    expect(options()).toEqual(['Help'])
    await type('rotera')
    expect(options()).toEqual(['Keys'])
    expect(wrapper.text()).toContain('Pages of the console')
    await wrapper.get('[role=option]').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.path).toBe('/help/pages/keys')
  })

  it('finds a key by name, prefix or team, and opens it in the list of keys', async () => {
    const { wrapper, router, type, options } = await open('gateway-admin')
    expect(api.keys.list).not.toHaveBeenCalled() // only when something is typed
    await type('assistant 2')
    expect(options()).toEqual(['Chat assistant 2'])
    expect(wrapper.get('[role=option]').text()).toContain('fors-sk-2 · Digital · City office · Revoked')
    await wrapper.get('#palette-q').trigger('keydown', { key: 'Enter' })
    await flushPromises()
    expect(router.currentRoute.value.fullPath).toBe('/keys?key=k2')
    expect(api.keys.list).toHaveBeenCalledTimes(1)
  })

  it.each([
    ['llama3', 'llama', '/providers?tab=models&q=llama'],
    ['own servers', 'Own servers', '/providers?q=local'],
    ['fors/chat', 'fors/chat', '/routes/fors/chat'],
    ['long prompts', 'Long prompts', '/routing-rules/x1'],
    ['team digital', 'Digital', '/organisation/d1'],
  ])('"%s" opens %s', async (query, label, address) => {
    const { wrapper, router, type, options } = await open('gateway-admin')
    await type(query)
    const at = options().indexOf(label)
    await wrapper.findAll('[role=option]')[at]!.trigger('click')
    await flushPromises()
    expect(decodeURIComponent(router.currentRoute.value.fullPath)).toBe(address)
  })

  it('shows pages before items, and counts the items it leaves out', async () => {
    vi.spyOn(api.keys, 'list').mockResolvedValue(Array.from({ length: 9 }, (_, i) => key(i, { name: `Budget ${i}` })))
    const { wrapper, type, options } = await open('gateway-admin')
    await type('budget')
    expect(options()[0]).toBe('Budgets & alerts')
    expect(options().filter((o) => /^Budget \d/.test(o))).toHaveLength(6)
    expect(wrapper.text()).toContain('3 more in Keys. Type more to narrow them down.')
    expect(wrapper.text()).toContain('Pages and settings')
  })

  it('puts a page that only matches by other words after the items', async () => {
    const { wrapper, type, options } = await open('gateway-admin')
    await type('chat')
    expect(options().slice(0, 2)).toEqual(['Chat assistant 1', 'Chat assistant 2'])
    expect(options().at(-1)).toBe('Integrations')
    expect(wrapper.text()).toContain('Related pages')
  })

  it('keeps the chosen result when items come in', async () => {
    let answer: (keys: VirtualKey[]) => void = () => undefined
    vi.spyOn(api.keys, 'list').mockReturnValue(new Promise((resolve) => (answer = resolve)))
    const { wrapper, type } = await open('gateway-admin')
    const chosen = () => wrapper.get('[role=option][aria-selected=true]').text()
    await type('key')
    await wrapper.get('#palette-q').trigger('keydown', { key: 'ArrowUp' })
    const before = chosen()
    answer([key(1, { name: 'My key' })])
    await flushPromises()
    expect(wrapper.text()).toContain('My key')
    expect(chosen()).toBe(before)
  })

  it('asks only for what the role may open: a viewer finds models in the catalogue', async () => {
    const { wrapper, router, type, options } = await open('viewer')
    await type('everyday')
    expect(options()).toEqual(['fors/chat'])
    for (const list of [api.keys.list, api.teams.list, api.models.list, api.routes.list, api.routingRules.list]) expect(list).not.toHaveBeenCalled()
    expect(wrapper.get('#palette-q').attributes('placeholder')).toBe('Search pages and models')
    await wrapper.get('[role=option]').trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query.q).toBe('fors/chat')
  })

  it('says when a list could not be read, and still finds the rest', async () => {
    vi.spyOn(api.keys, 'list').mockRejectedValue(new Error('down'))
    const { wrapper, type, options } = await open('gateway-admin')
    await type('llama3')
    expect(options()).toEqual(['llama'])
    expect(wrapper.get('[role=status]').text()).toBe('Could not search keys.')
    await type('nothing like this')
    expect(wrapper.get('[role=status]').text()).toBe('Nothing matches “nothing like this”. Could not search keys.')
  })
})
