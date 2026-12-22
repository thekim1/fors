import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h, ref } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { useQueryFilters } from '@/composables/useQueryFilters'
import FilterBar, { type BarFilter } from './FilterBar.vue'

const filters: BarFilter[] = [
  { key: 'status', label: 'Status', any: 'All', options: [{ value: 'on', label: 'On' }] },
  { key: 'team', label: 'Team', any: 'All teams', options: [{ value: 't1', label: 'Parks' }, { value: 't2', label: 'Roads' }], more: true },
  { key: 'who', label: 'Who', any: 'Anyone', more: true },
]

const phone = (matches: boolean) => vi.stubGlobal('matchMedia', () => ({ matches, addEventListener: vi.fn(), removeEventListener: vi.fn() }))

async function mountBar(address = '/', list = filters) {
  const bar = ref<InstanceType<typeof FilterBar> | null>(null)
  const page = defineComponent({
    setup() {
      const query = useQueryFilters({ q: '', status: '', team: '', who: '' })
      return () => h(FilterBar, { ref: bar, label: 'Filter things', query, filters: list, search: { id: 'q', label: 'Search things' }, count: '1 of 3 things' })
    },
  })
  const router = createRouter({ history: createMemoryHistory(), routes: [{ path: '/', component: page }] })
  await router.push(address)
  const wrapper = mount(RouterView, { global: { plugins: [router] }, attachTo: document.body })
  await flushPromises()
  const query = () => router.currentRoute.value.query
  return { wrapper, bar, query }
}
const chips = () => [...document.querySelectorAll('[data-filter]')].map((c) => c.getAttribute('data-filter'))
const on = (selector: string) => document.querySelector<HTMLElement>(selector)!

afterEach(() => {
  vi.unstubAllGlobals()
  document.body.innerHTML = ''
})

describe('FilterBar', () => {
  it('shows the main filters, and any other the address sets', async () => {
    const plain = await mountBar()
    expect(chips()).toEqual(['status'])
    plain.wrapper.unmount()
    await mountBar('/?who=anna&team=gone')
    expect(chips()).toEqual(['status', 'team', 'who'])
    expect(on('[data-filter=team] [data-value]').dataset.value).toBe('…') // set to something it does not have: still seen
    expect(document.querySelector('[data-test=add-filter]')).toBeNull()
  })

  it('adds a filter from the menu, keeps it while its value changes, and gives it back with ×, focus following', async () => {
    const { wrapper, query } = await mountBar()
    await wrapper.get('[data-test=add-filter] button').trigger('click')
    await flushPromises()
    expect([...document.querySelectorAll('[role=menuitem]')].map((i) => i.textContent?.trim())).toEqual(['Team', 'Who'])
    on('[data-test=menu-team]').click()
    await flushPromises()
    const select = wrapper.get<HTMLSelectElement>('[data-filter=team] select')
    expect(document.activeElement).toBe(select.element)

    await select.setValue('t2')
    await flushPromises()
    expect(query()).toEqual({ team: 't2' })
    await select.setValue('') // back to "All teams" by hand: the chip stays under the user's fingers
    await flushPromises()
    expect(chips()).toEqual(['status', 'team'])

    await select.setValue('t1')
    await flushPromises()
    await wrapper.get('[data-filter=team] [data-test=chip-remove]').trigger('click')
    await flushPromises()
    expect(query()).toEqual({})
    expect(chips()).toEqual(['status'])
    expect(document.activeElement).toBe(wrapper.get('[data-test=add-filter] button').element)
  })

  it('keeps focus on a main filter when its × is used, and clears everything at once', async () => {
    const { wrapper, query, bar } = await mountBar('/?q=x&status=on&team=t1')
    await wrapper.get('[data-filter=status] [data-test=chip-remove]').trigger('click')
    await flushPromises()
    expect(document.activeElement).toBe(wrapper.get('[data-filter=status] select').element)

    bar.value!.clear()
    await flushPromises()
    expect(query()).toEqual({})
    expect(chips()).toEqual(['status'])
    expect(document.activeElement).toBe(wrapper.get('[data-filter=status] select').element)
    expect(wrapper.find('[data-test=clear-filters]').exists()).toBe(false)
  })

  it('on a phone has the filters in a sheet behind a button that counts them, and clears them there', async () => {
    HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
    HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) { this.open = false }
    phone(true)
    const { wrapper, query } = await mountBar('/?q=x&team=t1&who=anna')
    expect(chips()).toEqual([])
    const open = wrapper.get('[data-test=filters-open]')
    expect(open.text()).toBe('Filters (2)') // the search is in view, so it is not counted
    await open.trigger('click')
    await flushPromises()
    expect(chips()).toEqual(['status', 'team', 'who'])
    expect(on('[data-test=filters-close]').textContent).toContain('1 of 3 things')

    on('dialog [data-test=clear-filters]').click()
    await flushPromises()
    expect(query()).toEqual({})
    expect(document.activeElement).toBe(on('[data-filter=status] select'))
    expect(open.text()).toBe('Filters')
  })

  it('on a phone shows one filter as it is', async () => {
    phone(true)
    await mountBar('/', filters.slice(0, 1))
    expect(chips()).toEqual(['status'])
    expect(document.querySelector('[data-test=filters-open]')).toBeNull()
  })
})
