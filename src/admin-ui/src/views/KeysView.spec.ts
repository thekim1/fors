import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createMemoryHistory, createRouter } from 'vue-router'
import type { VirtualKey } from '@/api/types'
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
  it('filters by a Status chip with the counts in its options, kept in the address with the search', async () => {
    const { wrapper, router } = await mountView()
    const status = wrapper.get('[data-test="chip-Status"] select')
    expect(status.findAll('option').map((o) => o.text())).toEqual(['All (3)', 'Active (2)', 'Grace period (0)', 'Expired (0)', 'Revoked (1)'])

    await status.setValue('Revoked')
    await flushPromises()
    expect(names(wrapper)).toEqual(['Old bot'])
    expect(router.currentRoute.value.query).toEqual({ status: 'Revoked' })

    await status.setValue('')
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
    expect(wrapper.findAll('[data-test="chip-Expires"] option').map((o) => o.text())).toEqual(['Any time', 'Within 14 days (1)', 'No expiry (1)'])

    await wrapper.get('[data-test="chip-Expires"] select').setValue('none')
    await flushPromises()
    expect(names(wrapper)).toEqual(['Never'])

    await wrapper.get('[data-test="chip-Expires"] select').setValue('')
    await wrapper.get('[data-test="chip-Used"] select').setValue('unused')
    await flushPromises()
    expect(names(wrapper)).toEqual(['Tomorrow']) // never used since it was created a year ago
    expect(router.currentRoute.value.query).toEqual({ used: 'unused' })
  })
})
