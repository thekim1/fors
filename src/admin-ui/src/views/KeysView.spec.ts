import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import { chooseFilter, filterChoices } from '@/test/helpers'
import type { VirtualKey } from '@/api/types'
import { useKeysStore } from '@/stores/keys'
import { useUiStore } from '@/stores/ui'
import KeysView from './KeysView.vue'

const list = vi.fn()
vi.mock('@/api', () => ({ api: { keys: { list: (...a: unknown[]) => list(...a) } } }))

const key = (id: string, name: string, status: VirtualKey['status'], over: Partial<VirtualKey> = {}) =>
  ({ id, name, status, prefix: `fors-sk-${id}`, teamName: 'Mottagning', departmentName: 'Socialtjänst', integrationName: null, allowedModels: [], allowedResidencies: [], lastUsedAt: null, createdAt: '2026-11-01T12:00:00Z', expiresAt: null, graceUntil: null, ...over }) as unknown as VirtualKey

const THREE = [key('a', 'Chat app', 'Active'), key('b', 'Old bot', 'Revoked'), key('c', 'Search', 'Active')]

async function mountView(address = '/keys', items = THREE) {
  setActivePinia(createPinia())
  list.mockResolvedValue(items)
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/keys', component: { render: () => null } }] })
  await router.push(address)
  const wrapper = mount(KeysView, { global: { plugins: [router], stubs: { KeyDetailDrawer: true, KeyFormDrawer: true, RotateKeyDialog: true } } })
  await flushPromises()
  return { wrapper, router }
}

const names = (wrapper: Awaited<ReturnType<typeof mountView>>['wrapper']) => wrapper.findAll('tbody tr').map((r) => r.find('th').text().replace(/fors-sk-\w+$/, ''))

describe('KeysView filters (layout rule 2)', () => {
  it('filters by Status with the counts in its choices, kept in the address with the search', async () => {
    const { wrapper, router } = await mountView()
    expect(await filterChoices(wrapper, 'status')).toEqual(['All (3)', 'Active (2)', 'Grace period (0)', 'Expired (0)', 'Revoked (1)'])

    await chooseFilter(wrapper, 'status', 'Revoked')
    await flushPromises()
    expect(names(wrapper)).toEqual(['Old bot'])
    expect(router.currentRoute.value.query).toEqual({ status: 'Revoked' })

    await chooseFilter(wrapper, 'status', '')
    await wrapper.get('#key-search').setValue('chat')
    await flushPromises()
    expect(names(wrapper)).toEqual(['Chat app'])
    expect(router.currentRoute.value.query).toEqual({ q: 'chat' })
  })

  it('opens with the filters in the address, and Clear filters empties it', async () => {
    const { wrapper, router } = await mountView('/keys?status=Active&q=search')
    expect(names(wrapper)).toEqual(['Search'])
    await wrapper.get('[data-test=clear-filters]').trigger('click')
    await flushPromises()
    expect(names(wrapper)).toHaveLength(3)
    expect(router.currentRoute.value.query).toEqual({})
  })
})

describe('KeysView for a new team', () => {
  it('opens the form with the team chosen, once', async () => {
    const { wrapper, router } = await mountView('/keys?newFor=t9')
    const form = wrapper.findComponent({ name: 'KeyFormDrawer' })
    expect(form.props()).toMatchObject({ open: true, teamId: 't9', existing: null })
    expect(router.currentRoute.value.query).toEqual({})
  })
})

describe('KeysView team filter', () => {
  const T1 = '00000000-0000-4000-8000-0000000000b1'
  const T2 = '00000000-0000-4000-8000-0000000000b2'

  it('shows only the keys of the team that Organisation links to', async () => {
    const { wrapper } = await mountView(`/keys?team=${T1}`, [key('a', 'Chat app', 'Active', { teamId: T1 }), key('b', 'Other', 'Active', { teamId: T2, teamName: 'Skola' })])
    expect(names(wrapper)).toEqual(['Chat app'])
    expect(wrapper.get('[data-test=filters]').text()).toContain('Mottagning')
    expect(await filterChoices(wrapper, 'team')).toEqual(['All teams', expect.stringContaining('Mottagning'), expect.stringContaining('Skola')])
  })

  it('shows no keys, and the filter that is set, for a team without keys', async () => {
    const { wrapper } = await mountView(`/keys?team=${T2}`, [key('a', 'Chat app', 'Active', { teamId: T1 })])
    expect(wrapper.text()).toContain('No keys match your filters.')
    expect(wrapper.get('[data-test=filters]').text()).toContain('Team without keys')
  })
})

describe('KeysView open key in the address', () => {
  const drawer = (wrapper: Awaited<ReturnType<typeof mountView>>['wrapper']) => wrapper.getComponent({ name: 'KeyDetailDrawer' })

  it('puts the key that is open in the address, beside the filters, and takes it out when it closes', async () => {
    const { wrapper, router } = await mountView('/keys?status=Active')
    await wrapper.findAll('tbody tr')[1]!.trigger('click')
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ status: 'Active', key: 'c' })
    expect(drawer(wrapper).props()).toMatchObject({ open: true, keyData: { name: 'Search' } })
    drawer(wrapper).vm.$emit('update:open', false)
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ status: 'Active' })
    expect(drawer(wrapper).props('open')).toBe(false)
  })

  it('opens the key of a link on its page of the list, and another one when the address changes', async () => {
    const many = Array.from({ length: 30 }, (_, i) => key(`k${i}`, `Key ${i}`, 'Active'))
    const { wrapper, router } = await mountView('/keys?key=k28', many)
    expect(list).toHaveBeenCalledTimes(1)
    expect(drawer(wrapper).props()).toMatchObject({ open: true, keyData: { name: 'Key 28' } })
    expect(names(wrapper)).toContain('Key 28')
    await router.push('/keys?key=k3')
    await flushPromises()
    expect(drawer(wrapper).props()).toMatchObject({ open: true, keyData: { name: 'Key 3' } })
    expect(names(wrapper)).toContain('Key 3')
  })

  it('says so when the key of a link is not there', async () => {
    const { wrapper, router } = await mountView('/keys?key=gone')
    expect(drawer(wrapper).props('open')).toBe(false)
    expect(router.currentRoute.value.query).toEqual({})
    expect(useUiStore().toasts.map((t) => t.message)).toEqual(['The key in the link does not exist, or you may not see it.'])
  })

  it('shows the new key after a rotation', async () => {
    const { wrapper, router } = await mountView('/keys?key=a')
    useKeysStore().items = [...THREE, key('n', 'Chat app', 'Active')]
    wrapper.getComponent({ name: 'RotateKeyDialog' }).vm.$emit('rotated', { key: { id: 'n' }, secret: 'fors-sk-once' })
    await flushPromises()
    expect(router.currentRoute.value.query).toEqual({ key: 'n' })
    expect(drawer(wrapper).props()).toMatchObject({ open: true, keyData: { id: 'n' } })
  })
})

describe('KeysView pages', () => {
  const many = Array.from({ length: 30 }, (_, i) => key(`k${i}`, `Key ${i}`, i === 0 ? 'Revoked' : 'Active'))

  it('shows 25 keys at a time, counts and filters all of them, and starts over when a filter changes', async () => {
    const { wrapper } = await mountView('/keys', many)
    expect(names(wrapper)).toHaveLength(25)
    expect(wrapper.text()).toContain('30 keys, 29 active.')
    const pages = wrapper.get('nav[aria-label="Key pages"]')
    await pages.findAll('button')[1]!.trigger('click')
    expect(names(wrapper)).toEqual(['Key 25', 'Key 26', 'Key 27', 'Key 28', 'Key 29'])
    await chooseFilter(wrapper, 'status', 'Active')
    expect(names(wrapper)[0]).toBe('Key 1')
  })

  it('turns to the page of a key that was just created', async () => {
    const { wrapper } = await mountView('/keys', many)
    wrapper.getComponent({ name: 'KeyFormDrawer' }).vm.$emit('created', { key: many[28], secret: 'fors-sk-once' })
    await flushPromises()
    expect(names(wrapper)).toContain('Key 28')
  })

  it('has no pages when all keys fit', async () => {
    const { wrapper } = await mountView()
    expect(wrapper.find('nav[aria-label="Key pages"]').exists()).toBe(false)
  })
})

describe('KeysView duplicate', () => {
  it('opens the form with the key to copy, and New key afterwards starts empty', async () => {
    const { wrapper } = await mountView()
    const form = wrapper.getComponent({ name: 'KeyFormDrawer' })
    await wrapper.get('tbody tr button').trigger('click')
    wrapper.getComponent({ name: 'KeyDetailDrawer' }).vm.$emit('duplicate')
    await flushPromises()
    expect(form.props()).toMatchObject({ open: true, existing: null, copyOf: { id: 'a' } })

    form.vm.$emit('update:open', false)
    await wrapper.findAll('button').find((b) => b.text().includes('New key'))!.trigger('click')
    expect(form.props()).toMatchObject({ open: true, existing: null, copyOf: null })
  })
})

describe('KeysView expiry and use', () => {
  beforeEach(() => vi.useFakeTimers({ toFake: ['Date'], now: new Date('2026-11-10T12:00:00Z') }))
  afterEach(() => vi.useRealTimers())

  const items = [
    key('a', 'Never', 'Active', { lastUsedAt: '2026-11-10T11:00:00Z' }),
    key('b', 'Next year', 'Active', { expiresAt: '2027-11-10T12:00:00Z', lastUsedAt: '2026-11-09T11:00:00Z' }),
    key('c', 'Tomorrow', 'Active', { expiresAt: '2026-11-11T12:00:00Z', createdAt: '2025-11-10T12:00:00Z' }),
    key('d', 'Rotated', 'InGracePeriod', { expiresAt: '2027-11-10T12:00:00Z', graceUntil: '2026-11-17T12:00:00Z' }),
    key('e', 'Passed', 'Expired', { expiresAt: '2026-10-01T12:00:00Z' }),
  ]
  const expires = (wrapper: Awaited<ReturnType<typeof mountView>>['wrapper']) =>
    Object.fromEntries(wrapper.findAll('tbody tr').map((r) => [r.find('th').text().replace(/fors-sk-\w+$/, ''), r.findAll('td')[2]!.text().replace(/^Expires/, '')]))

  it('shows when each key stops working and sorts by it, keys without an end last', async () => {
    const { wrapper } = await mountView('/keys', items)
    expect(expires(wrapper)).toEqual({ Never: 'Never', 'Next year': '10 Nov 2027', Tomorrow: '11 Nov 2026', Rotated: 'Stops 17 Nov 2026, 13:00', Passed: '1 Oct 2026' })

    const header = () => wrapper.findAll('thead th').find((h) => h.text().startsWith('Expires'))!
    await header().get('button').trigger('click')
    expect(names(wrapper)).toEqual(['Passed', 'Tomorrow', 'Rotated', 'Next year', 'Never'])
    expect(header().attributes('aria-sort')).toBe('ascending')
    await header().get('button').trigger('click')
    expect(names(wrapper)).toEqual(['Next year', 'Rotated', 'Tomorrow', 'Passed', 'Never'])
  })

  it('filters the keys that expire within 14 days and those not used for 90, from the address too', async () => {
    const { wrapper, router } = await mountView('/keys?expiry=soon', items)
    expect(names(wrapper)).toEqual(['Tomorrow'])
    expect(await filterChoices(wrapper, 'expiry')).toEqual(['Any time', 'Within 14 days (1)', 'No expiry (1)'])

    await chooseFilter(wrapper, 'expiry', 'none')
    await flushPromises()
    expect(names(wrapper)).toEqual(['Never'])

    await chooseFilter(wrapper, 'expiry', '')
    await chooseFilter(wrapper, 'used', 'unused')
    await flushPromises()
    expect(names(wrapper)).toEqual(['Tomorrow']) // never used since it was created a year ago
    expect(router.currentRoute.value.query).toEqual({ used: 'unused' })
  })
})
