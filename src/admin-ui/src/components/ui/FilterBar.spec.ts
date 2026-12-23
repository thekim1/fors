import { flushPromises, mount } from '@vue/test-utils'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { defineComponent, h, ref } from 'vue'
import { createMemoryHistory, createRouter, RouterView } from 'vue-router'
import { useQueryFilters } from '@/composables/useQueryFilters'
import type { BarFilter } from './filterBox'
import FilterBar from './FilterBar.vue'

const filters: BarFilter[] = [
  { key: 'status', label: 'Status', any: 'All', options: [{ value: 'on', label: 'On' }] },
  { key: 'team', label: 'Team', any: 'All teams', options: [{ value: 't1', label: 'Parks' }, { value: 't2', label: 'Roads' }] },
  { key: 'who', label: 'Who', any: 'Anyone' },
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

const key = async (name: string) => {
  on('[data-test=filter-input]').dispatchEvent(new KeyboardEvent('keydown', { key: name, bubbles: true, cancelable: true }))
  await flushPromises()
}
const options = () => [...document.querySelectorAll('[role=option]')].map((o) => o.getAttribute('data-option'))
const current = () => {
  const id = on('[data-test=filter-input]').getAttribute('aria-activedescendant')
  return id ? document.getElementById(id)?.getAttribute('data-option') : null
}

describe('FilterBar', () => {
  it('shows the filters the address sets, also a value it does not have, and lists the filters in the box', async () => {
    const { wrapper } = await mountBar('/?who=anna&team=gone')
    expect(chips()).toEqual(['team', 'who'])
    expect(on('[data-filter=team]').textContent).toContain('Team: …')
    await wrapper.get('[data-test=filter-input]').trigger('click')
    expect(options()).toEqual(['filter-status', 'filter-team', 'filter-who'])
  })

  it('is a combobox: finds a choice of any filter, and is used with the keyboard alone', async () => {
    const { wrapper, query } = await mountBar()
    const input = wrapper.get<HTMLInputElement>('[data-test=filter-input]')
    expect(input.attributes('placeholder')).toBe('Filter by status, team or who')
    expect(input.attributes('aria-expanded')).toBe('false')
    input.element.focus()
    await input.setValue('ro')
    expect(input.attributes('aria-expanded')).toBe('true')
    expect(options()).toEqual(['team-t2', 'who-text'])
    expect(current()).toBe('team-t2')
    await key('ArrowDown')
    expect(current()).toBe('who-text')
    await key('ArrowDown')
    await key('Enter')
    expect(query()).toEqual({ team: 't2' })
    expect(input.element.value).toBe('')
    expect(document.activeElement).toBe(input.element)
    expect(options()).toEqual([])

    await key('ArrowDown') // opens; then into one filter, back with Esc, closed with Esc
    await key('ArrowDown')
    await key('Enter')
    expect(options()).toEqual(['team-', 'team-t1', 'team-t2'])
    await key('Escape')
    expect(options()).toEqual(['filter-status', 'filter-team', 'filter-who'])
    await key('Escape')
    expect(input.attributes('aria-expanded')).toBe('false')
    await key('Backspace')
    expect(query()).toEqual({})
  })

  it('sets a text filter from what is typed, and says when nothing is found', async () => {
    const { wrapper, query } = await mountBar('/', filters.slice(0, 2))
    const input = wrapper.get('[data-test=filter-input]')
    await input.setValue('zzz')
    expect(wrapper.get('[data-test=filter-box] ~ [role=status]').text()).toBe('Nothing is called “zzz”.')
    wrapper.unmount()
    const other = await mountBar()
    await other.wrapper.get('[data-test=filter-input]').setValue('Ann')
    await key('Enter')
    expect(other.query()).toEqual({ who: 'Ann' })
    expect(query()).toEqual({})
  })

  it('changes a filter from its name, and keeps focus in the field when one or all are taken away', async () => {
    const { wrapper, query, bar } = await mountBar('/?q=x&status=on&team=t1')
    await wrapper.get('[data-filter=team] [data-test=chip-edit]').trigger('click')
    expect(options()).toEqual(['team-', 'team-t1', 'team-t2'])
    await wrapper.get('[data-option=team-t2]').trigger('click')
    await flushPromises()
    expect(query()).toEqual({ q: 'x', status: 'on', team: 't2' })

    await wrapper.get('[data-filter=status] [data-test=chip-remove]').trigger('click')
    await flushPromises()
    expect(document.activeElement).toBe(wrapper.get('[data-test=filter-input]').element)
    bar.value!.clear()
    await flushPromises()
    expect(query()).toEqual({})
    expect(document.activeElement).toBe(wrapper.get('[data-test=filter-input]').element)
    expect(wrapper.find('[data-test=clear-filters]').exists()).toBe(false)
  })

  it('on a phone shows what is set in the page, and changes it in a sheet where focus follows', async () => {
    HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) { this.open = true }
    HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) { this.open = false }
    phone(true)
    const { wrapper, query } = await mountBar('/?team=t1&who=anna')
    expect(chips()).toEqual(['team', 'who'])
    await wrapper.get('[data-test=filters-open]').trigger('click')
    await flushPromises()
    const lines = () => [...document.querySelectorAll('[data-test=filter-sheet] [data-option]')].map((o) => o.getAttribute('data-option'))
    expect(lines()).toEqual(['filter-status', 'filter-team', 'filter-who'])
    expect(on('[data-option=filter-team]').textContent).toContain('Parks')

    on('[data-option=filter-team]').click()
    await flushPromises()
    expect(on('dialog h2').textContent).toBe('Team')
    expect(document.activeElement).toBe(on('dialog h2'))
    on('[data-option=team-t2]').click()
    await flushPromises()
    expect(query()).toEqual({ team: 't2', who: 'anna' })
    expect(lines()).toEqual(['filter-status', 'filter-team', 'filter-who']) // back at the filters, to choose another
    expect(on('[data-test=filters-close]').textContent).toContain('Show 1 of 3 things')

    on('dialog [data-test=clear-filters]').click()
    await flushPromises()
    expect(query()).toEqual({})
    expect(document.activeElement).toBe(on('dialog h2'))
    on('[data-test=filters-close]').click()
    await flushPromises()
    expect(document.querySelector('dialog')).toBeNull()
  })

  it('on a phone takes a filter away in the page, with focus on the button that opens them', async () => {
    phone(true)
    const { wrapper, query } = await mountBar('/?team=t1')
    await wrapper.get('[data-filter=team] [data-test=chip-remove]').trigger('click')
    await flushPromises()
    expect(query()).toEqual({})
    expect(document.activeElement).toBe(wrapper.get('[data-test=filters-open]').element)
  })
})
